using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Cloud;
using Thambi.Core.Routing;
using Thambi.Services.Ai;
using Thambi.Services.Cloud;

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
