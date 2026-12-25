using System.Net;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Usage;
using Thambi.Services.Ai;
using Thambi.Services.Storage;
using Thambi.Services.Usage;

namespace Thambi.Services.Tests;

public class UsageLogTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 20, 0, 0, TimeSpan.Zero);

    private static UsageEvent Answer(int daysAgo = 0, int input = 100) =>
        new() { At = Now.AddDays(-daysAgo), Kind = UsageKind.Typed, Input = input, Output = 20, Rupees = 0.03, Seconds = 1.5 };

    private static UsageLog Open(TempFolder folder) => new(folder.File("Thambi/usage.jsonl"), now: () => Now);

    [Fact]
    public async Task Answers_AreKeptInOrderOnePerLine()
    {
        using var folder = new TempFolder();
        using var log = Open(folder);
        Assert.Empty(await log.LoadAsync());
        for (var i = 0; i < 20; i++) log.Record(Answer(input: i));
        await log.FlushAsync();
        Assert.Equal(20, File.ReadAllLines(folder.File("Thambi/usage.jsonl")).Length);

        using var reopened = Open(folder);
        Assert.Equal(Enumerable.Range(0, 20), (await reopened.LoadAsync()).Select(e => e.Input));
    }

    [Fact]
    public async Task OldAnswers_AreNotShownAndGoWhenTheFileGetsBig()
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(folder.File("Thambi"));
        var file = folder.File("Thambi/usage.jsonl");
        var line = ThambiUsage.Line(Answer(daysAgo: 100)) + "\n";
        File.WriteAllText(file, string.Concat(Enumerable.Repeat(line, 1_000_000 / line.Length + 1)));
        using var log = Open(folder);
        Assert.Empty(await log.LoadAsync());
        log.Record(Answer(daysAgo: 1));
        Assert.Equal(Answer(daysAgo: 1), Assert.Single(await log.LoadAsync()));
        Assert.Single(File.ReadAllLines(file));
    }

    [Fact]
    public async Task Clear_DeletesTheFile()
    {
        using var folder = new TempFolder();
        using var log = Open(folder);
        Assert.True(await log.ClearAsync()); // nothing there yet
        log.Record(Answer());
        Assert.True(await log.ClearAsync());
        Assert.False(File.Exists(folder.File("Thambi/usage.jsonl")));
        log.Record(Answer());
        Assert.Single(await log.LoadAsync());
    }

    [Fact]
    public async Task AFileThatCanNotBeWritten_CostsOnlyTheCount()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("Thambi"), "a file where the folder should be");
        using var log = Open(folder);
        log.Record(Answer());
        Assert.Empty(await log.LoadAsync());
        File.Delete(folder.File("Thambi"));
        log.Record(Answer());
        Assert.Single(await log.LoadAsync());
    }

    [Fact]
    public async Task AfterDispose_NothingIsWritten()
    {
        using var folder = new TempFolder();
        var log = Open(folder);
        log.Record(Answer());
        log.Dispose();
        Assert.True(File.Exists(folder.File("Thambi/usage.jsonl")));
        Directory.Delete(folder.File("Thambi"), recursive: true);
        log.Record(Answer());
        await log.FlushAsync();
        Assert.False(Directory.Exists(folder.File("Thambi")));
    }
}

public class MeteredAnswerModelTests
{
    /// <summary>A clock that stands still until it is moved.</summary>
    private sealed class StillClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 25, 20, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now.UtcTicks;
    }

    private sealed class ScriptedModel(StillClock clock, Func<AnswerResult> answer) : IAnswerModel
    {
        public Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? onTextChunk, CancellationToken cancellationToken)
        {
            clock.Now = clock.Now.AddSeconds(2.5);
            onTextChunk?.Invoke("Hel");
            return Task.FromResult(answer());
        }
    }

    private static readonly AnswerRequest Request = new() { Model = "claude-haiku-4-5", SystemPrompt = "secret words", UserPrompt = "a private question" };

    [Fact]
    public async Task AnAnswer_IsPassedOnAndCounted()
    {
        using var folder = new TempFolder();
        var clock = new StillClock();
        var start = clock.Now;
        using var log = new UsageLog(folder.File("usage.jsonl"), now: () => clock.Now);
        var usage = new TokenUsage(1_000, 200, 50, 300);
        var expected = new AnswerResult("Hello.", usage);
        var chunks = new List<string>();
        var model = new MeteredAnswerModel(new ScriptedModel(clock, () => expected), UsageKind.Practice, log, clock, () => true);

        Assert.Same(expected, await model.StreamAsync(Request, chunks.Add, CancellationToken.None));

        Assert.Equal(["Hel"], chunks);
        var counted = Assert.Single(await log.LoadAsync());
        Assert.Equal(new UsageEvent
        {
            At = start, Kind = UsageKind.Practice, Input = usage.InputTokens, Cached = usage.CachedInputTokens,
            CacheWrite = usage.CacheWriteTokens, Output = usage.OutputTokens, Rupees = usage.Rupees, Seconds = 2.5,
        }, counted);
        var written = File.ReadAllText(folder.File("usage.jsonl"));
        Assert.DoesNotContain("private", written);
        Assert.DoesNotContain("Hello", written);
        Assert.DoesNotContain("secret", written);
    }

    [Fact]
    public async Task AFailure_IsCountedByItsKindAndStillThrown()
    {
        using var folder = new TempFolder();
        var clock = new StillClock();
        using var log = new UsageLog(folder.File("usage.jsonl"), now: () => clock.Now);
        var model = new MeteredAnswerModel(new ScriptedModel(clock, () => throw new CloudAnswerException(HttpStatusCode.TooManyRequests, "your question about paging")),
            UsageKind.Typed, log, clock, () => true);
        await Assert.ThrowsAsync<CloudAnswerException>(() => model.StreamAsync(Request, null, CancellationToken.None));
        var counted = Assert.Single(await log.LoadAsync());
        Assert.Equal((ThambiUsage.RateLimited, 0L, 2.5), (counted.Error, counted.TotalTokens, counted.Seconds));
        Assert.DoesNotContain("paging", File.ReadAllText(folder.File("usage.jsonl")));
    }

    [Fact]
    public async Task AStoppedAnswer_IsNoError()
    {
        using var folder = new TempFolder();
        var clock = new StillClock();
        using var log = new UsageLog(folder.File("usage.jsonl"), now: () => clock.Now);
        using var stop = new CancellationTokenSource();
        var model = new MeteredAnswerModel(new ScriptedModel(clock, () =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        }), UsageKind.Spoken, log, clock, () => true);
        await Assert.ThrowsAsync<OperationCanceledException>(() => model.StreamAsync(Request, null, stop.Token));
        Assert.Empty(await log.LoadAsync());
    }

    [Fact]
    public void Failures_GetTheMacsLabels()
    {
        static string Label(Exception error, bool isOnline = true) => MeteredAnswerModel.ErrorLabel(error, () => isOnline);
        Assert.Equal("Key refused", Label(new CloudAnswerException(HttpStatusCode.Unauthorized, "x")));
        Assert.Equal("Service error", Label(new CloudAnswerException(HttpStatusCode.ServiceUnavailable, "x")));
        Assert.Equal("Timed out", Label(new TimeoutException()));
        Assert.Equal("Timed out", Label(new TaskCanceledException()));
        Assert.Equal("Can't reach the service", Label(new HttpRequestException(HttpRequestError.NameResolutionError)));
        Assert.Equal("Offline", Label(new HttpRequestException(HttpRequestError.ConnectionError), isOnline: false));
        Assert.Equal("Secure connection failed", Label(new HttpRequestException(HttpRequestError.SecureConnectionError)));
        Assert.Equal("Offline", Label(new HttpRequestException(HttpRequestError.ResponseEnded)));
        Assert.Equal("Offline", Label(new HttpIOException(HttpRequestError.ResponseEnded)));
        Assert.Equal("Network error", Label(new HttpRequestException("a private address")));
        Assert.Equal("Other error", Label(new InvalidOperationException("x")));
    }
}

public class StorageSizesTests
{
    [Fact]
    public void EachPart_IsCountedOnce()
    {
        using var folder = new TempFolder();
        var paths = new AppPaths(folder.Path);
        paths.EnsureCreated();
        var speech = folder.File("Models");
        Directory.CreateDirectory(Path.Combine(speech, "voice"));
        Directory.CreateDirectory(folder.File("Library2")); // begins like the library, and is not in it
        void Write(string file, int bytes) => File.WriteAllBytes(file, new byte[bytes]);
        Write(Path.Combine(paths.LibraryDirectory, "a.json"), 100);
        Write(Path.Combine(paths.NotesDirectory, "a.md"), 20);
        Write(Path.Combine(speech, "voice", "model.onnx"), 3_000);
        Write(paths.UsageFile, 4);
        Write(paths.TimingsFile, 3);
        Write(paths.SettingsFile, 5);
        Write(Path.Combine(folder.File("Library2"), "b"), 1);

        var sizes = StorageSizes.Measure(paths, speech);
        Assert.Equal(new StorageSizes(Library: 100, Notes: 20, Speech: 3_000, Usage: 7, Other: 6), sizes);
        Assert.Equal(3_133, sizes.Total);
    }

    [Fact]
    public void AFolderThatIsNotThere_TakesNothing()
    {
        using var folder = new TempFolder();
        Assert.Equal(0, StorageSizes.Measure(new AppPaths(folder.File("gone")), folder.File("Models")).Total);
    }
}
