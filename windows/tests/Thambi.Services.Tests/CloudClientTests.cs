using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Cloud;
using Thambi.Core.Privacy;
using Thambi.Core.Routing;
using Thambi.Services.Ai;
using Thambi.Services.Cloud;
using Thambi.Services.Net;

namespace Thambi.Services.Tests;

public class CloudClientTests
{
    private static readonly string Token = "thb_" + new string('t', 43);

    private static HttpResponseMessage Sse(string model, params string[] lines)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(string.Join("\n", lines) + "\n", Encoding.UTF8, "text/event-stream") };
        response.Headers.Add(ThambiCloud.AnsweredModelHeader, model);
        return response;
    }

    [Fact]
    public async Task Answers_GoToTheServerWithTheToken_AndTheServersModel()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, Token);
        var handler = new FakeHandler(_ => Sse(ThambiCloud.DeepSeekModelId,
            """data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"Hi."}}""",
            """data: {"type":"message_stop"}"""));
        using var model = new CloudAnswerModel(secrets, () => "thambi.example.com", handler);
        Assert.True(model.IsReady);

        var result = await model.StreamAsync(new AnswerRequest { Model = ModelRouter.SonnetModelId, SystemPrompt = "s", UserPrompt = "q" }, null, CancellationToken.None);

        Assert.Equal("Hi.", result.Text);
        Assert.Equal(ThambiCloud.DeepSeekModelId, result.Usage.Model);
        var (request, body) = handler.Requests.Single();
        Assert.Equal("https://thambi.example.com/v1/messages", request.RequestUri!.ToString());
        Assert.Equal("Bearer " + Token, request.Headers.Authorization!.ToString());
        Assert.Equal(ThambiCloud.HaikuModelId, JsonNode.Parse(body!)!["model"]!.GetValue<string>());   // the server chooses
        Assert.False(request.Headers.Contains("X-Title"));
    }

    [Theory]
    [InlineData("max_tokens", true)]
    [InlineData("end_turn", false)]
    public async Task AnAnswerThatReachedItsLongestLength_SaysSo(string reason, bool wasCutOff)
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, Token);
        using var model = new CloudAnswerModel(secrets, () => "thambi.example.com", new FakeHandler(_ => Sse(ThambiCloud.HaikuModelId,
            """data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"Hi."}}""",
            $$$"""data: {"type":"message_delta","delta":{"stop_reason":"{{{reason}}}"},"usage":{"output_tokens":5}}""",
            """data: {"type":"message_stop"}""")));
        var result = await model.StreamAsync(new AnswerRequest { Model = "m", SystemPrompt = "s", UserPrompt = "q" }, null, CancellationToken.None);
        Assert.Equal(wasCutOff, result.WasCutOff);
    }

    [Fact]
    public async Task AnErrorBeforeTheFirstWord_IsAFailure_NotAnEmptyAnswer()
    {
        const string error = """data: {"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}""";
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, Token);
        var request = new AnswerRequest { Model = "m", SystemPrompt = "s", UserPrompt = "q" };
        using var silent = new CloudAnswerModel(secrets, () => "thambi.example.com", new FakeHandler(_ => Sse(ThambiCloud.HaikuModelId, error)));
        var thrown = await Assert.ThrowsAsync<CloudAnswerException>(() => silent.StreamAsync(request, null, CancellationToken.None));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, thrown.Status);
        Assert.NotEmpty(thrown.UserMessage);
        // What came before it is still an answer.
        using var begun = new CloudAnswerModel(secrets, () => "thambi.example.com", new FakeHandler(_ => Sse(ThambiCloud.HaikuModelId,
            """data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"Hi."}}""", error)));
        Assert.Equal("Hi.", (await begun.StreamAsync(request, null, CancellationToken.None)).Text);
    }

    /// <summary>A clock that is set by hand and only goes forward.</summary>
    private sealed class Stopwatch : TimeProvider
    {
        public long Seconds { get; set; } = 1;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    [Fact]
    public async Task TheConnection_IsOpenedAhead_AtMostOnceAMinute_AndSaysNothingAboutTheStudent()
    {
        var secrets = new MemorySecrets();
        var clock = new Stopwatch();
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") });
        using var model = new CloudAnswerModel(secrets, () => "thambi.example.com", handler, time: clock);
        await model.WarmUpAsync();
        Assert.Empty(handler.Requests); // not signed in

        secrets.Write(SecretKind.ThambiCloud, Token);
        await model.WarmUpAsync();
        clock.Seconds += 60;
        await model.WarmUpAsync();
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal("https://thambi.example.com/healthz", request.RequestUri!.ToString());
        Assert.Null(request.Headers.Authorization);
        Assert.Null(body);
        clock.Seconds++;
        await model.WarmUpAsync();
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task AQuestion_KeepsTheConnectionOpenToo()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, Token);
        var handler = new FakeHandler(_ => Sse(ThambiCloud.HaikuModelId, """data: {"type":"message_stop"}"""));
        using var model = new CloudAnswerModel(secrets, () => "thambi.example.com", handler, time: new Stopwatch());
        await model.StreamAsync(new AnswerRequest { Model = "m", SystemPrompt = "s", UserPrompt = "q" }, null, CancellationToken.None);
        await model.WarmUpAsync();
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task BeforeTheAgreement_NoConnectionIsOpened()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, Token);
        var hasAgreed = false;
        var places = new NetworkDoor.Places([NetworkDoor.Address.Https("thambi.example.com")]);
        var gate = new NetworkGate(() => new NetworkDoor.Switches(), () => places, hasAgreed: () => hasAgreed);
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") });
        using var model = new CloudAnswerModel(secrets, () => "thambi.example.com", handler, gate: gate);
        await model.WarmUpAsync();
        Assert.Empty(handler.Requests);
        hasAgreed = true;
        await model.WarmUpAsync();
        Assert.Single(handler.Requests);
    }

    /// <summary>An answer that comes a line at a time, with a wait before each. Null at the end: it never ends.</summary>
    private sealed class SlowStream(TimeSpan wait, params string?[] lines) : Stream
    {
        private int _next;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_next == lines.Length) return 0;
            if (lines[_next] is not { } line)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return 0;
            }
            _next++;
            await Task.Delay(wait, cancellationToken);
            return Encoding.UTF8.GetBytes(line + "\n", buffer.Span);
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static async Task<string> Slowly(TimeSpan idle, TimeSpan wait, params string?[] lines)
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, Token);
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new SlowStream(wait, lines)) });
        using var model = new CloudAnswerModel(secrets, () => "thambi.example.com", handler) { IdleTimeout = idle };
        return (await model.StreamAsync(new AnswerRequest { Model = "m", SystemPrompt = "s", UserPrompt = "q" }, null, CancellationToken.None)).Text;
    }

    [Fact]
    public async Task OnlySilenceEndsAnAnswer_NotItsLength()
    {
        const string word = """data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"a"}}""";
        // Longer in all than the longest silence, but never quiet for that long.
        var lines = Enumerable.Repeat(word, 12).Append("""data: {"type":"message_stop"}""").ToArray();
        Assert.Equal(new string('a', 12), await Slowly(TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(100), lines));
        await Assert.ThrowsAsync<TimeoutException>(() => Slowly(TimeSpan.FromMilliseconds(300), TimeSpan.Zero, word, null));
    }

    [Fact]
    public async Task NoToken_NothingIsSent_AndTheStudentIsToldWhy()
    {
        var handler = new FakeHandler(_ => throw new InvalidOperationException("must not be called"));
        using var model = new CloudAnswerModel(new MemorySecrets(), () => "thambi.example.com", handler);
        var error = await Assert.ThrowsAsync<CloudAnswerException>(() => model.StreamAsync(new AnswerRequest { Model = "m", SystemPrompt = "s", UserPrompt = "q" }, null, CancellationToken.None));
        Assert.Contains("access token", error.UserMessage);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ServerLimits_AreSaidInTheServersWords_AndTheTokenNeverAppears()
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, Token);
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent($$"""{"type":"error","error":{"type":"rate_limit_error","message":"That is all 50 questions for today."},"echo":"{{Token}}"}"""),
        });
        using var model = new CloudAnswerModel(secrets, () => "thambi.example.com", handler);
        var error = await Assert.ThrowsAsync<CloudAnswerException>(() => model.StreamAsync(new AnswerRequest { Model = "m", SystemPrompt = "s", UserPrompt = "q" }, null, CancellationToken.None));
        Assert.Equal("That is all 50 questions for today.", error.UserMessage);
        Assert.DoesNotContain(Token, error.Message);
    }

    private static async Task<(CloudAnswerException? Error, DailyAllowance Allowance)> Ask(HttpResponseMessage response)
    {
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, Token);
        var allowance = new DailyAllowance();
        using var model = new CloudAnswerModel(secrets, () => "thambi.example.com", new FakeHandler(_ => response), allowance);
        try
        {
            await model.StreamAsync(new AnswerRequest { Model = "m", SystemPrompt = "s", UserPrompt = "q" }, null, CancellationToken.None);
            return (null, allowance);
        }
        catch (CloudAnswerException error) { return (error, allowance); }
    }

    [Fact]
    public async Task WhatIsLeftToday_IsHeardWithEveryAnswer()
    {
        var response = Sse(ThambiCloud.HaikuModelId, """data: {"type":"message_stop"}""");
        response.Headers.Add(ThambiCloud.QuestionsLeftHeader, "49");
        response.Headers.Add(ThambiCloud.UploadsLeftHeader, "23");
        var (error, allowance) = await Ask(response);
        Assert.Null(error);
        Assert.Equal(49, allowance.QuestionsLeft);
        Assert.Equal(23, allowance.UploadsLeft);
    }

    [Theory]
    [InlineData("upload_allowance_error", true)]
    [InlineData("allowance_error", false)]
    public async Task ARefusal_SaysWhetherItIsOnlyThePictures(string type, bool isOnlyThePictures)
    {
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent($$$"""{"type":"error","error":{"type":"{{{type}}}","message":"That is all for today."}}"""),
        };
        response.Headers.Add(ThambiCloud.UploadsLeftHeader, "0");
        var (error, allowance) = await Ask(response);
        Assert.Equal(isOnlyThePictures, error!.IsOnlyThePictures);
        Assert.Equal("That is all for today.", error.UserMessage);
        Assert.Equal(0, allowance.UploadsLeft);   // heard with a refusal too
        Assert.Null(allowance.QuestionsLeft);
    }

    [Fact]
    public async Task SignUp_SavesTheTokenTheServerMade()
    {
        var secrets = new MemorySecrets();
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{"name":"asha","token":"{{Token}}"}""") });
        Assert.Null(await CloudSignup.SignUpAsync("thambi.example.com", "inv abcd efgh jklm", "Asha", secrets, handler));
        Assert.Equal(Token, secrets.Read(SecretKind.ThambiCloud));
        var body = JsonNode.Parse(handler.Requests.Single().Body!)!;
        Assert.Equal("INV-ABCD-EFGH-JKLM", body["invite"]!.GetValue<string>());
        Assert.Equal("asha", body["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task SignUp_RefusalsAreExplained_AndNothingIsSaved()
    {
        var secrets = new MemorySecrets();
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("""{"type":"error","error":{"type":"invalid_invite","message":"That invite code is not valid or is used up."}}""") });
        Assert.Equal("That invite code is not valid or is used up.", await CloudSignup.SignUpAsync("thambi.example.com", "INV-ABCD-EFGH-JKLM", "asha", secrets, handler));
        Assert.Equal("An invite code looks like INV-ABCD-EFGH-JKLM.", await CloudSignup.SignUpAsync("thambi.example.com", "nope", "asha", secrets, handler));
        Assert.Null(secrets.Read(SecretKind.ThambiCloud));
    }
}
