using System.Text.Json;
using Thambi.Core.Ai;
using Thambi.Core.Ask;
using Thambi.Core.Speech;

namespace Thambi.Core.Tests;

/// <summary>Tests/fixtures/local-answers.json, which the Mac's tests read too (Tests/core/local.swift),
/// so both apps answer the same sentences themselves and send the same ones on.</summary>
internal static class LocalAnswers
{
    private static readonly JsonElement Table = Read();

    private static JsonElement Read()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var file = Path.Combine(folder.FullName, "Tests", "fixtures", "local-answers.json");
            if (!File.Exists(file)) continue;
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            return document.RootElement.Clone();
        }
        throw new FileNotFoundException($"Tests/fixtures/local-answers.json was not found above {AppContext.BaseDirectory}");
    }

    public static JsonElement Part(string name) => Table.GetProperty(name);

    /// <summary>A part that is missing or too short would prove nothing.</summary>
    public static IReadOnlyList<JsonElement> Rows(string part, int atLeast)
    {
        var rows = Part(part).EnumerateArray().ToList();
        Assert.True(rows.Count >= atLeast, $"{part} has {rows.Count} rows");
        return rows;
    }

    public static string Text(JsonElement row, string key) => row.GetProperty(key).GetString() ?? "";
}

public class LocalReplyTests
{
    private static LocalReply Command(JsonElement row) => LocalAnswers.Text(row, "is") switch
    {
        "stop" => new LocalReply.Stop(),
        "clearMarks" => new LocalReply.ClearMarks(),
        "open" => new LocalReply.Open(Enum.Parse<LocalPage>(LocalAnswers.Text(row, "page"), ignoreCase: true)),
        "startFocus" => new LocalReply.StartFocus(row.GetProperty("minutes").GetInt32()),
        "stopFocus" => new LocalReply.StopFocus(),
        "repeatLast" => new LocalReply.Repeat(LocalReply.RepeatKind.All),
        "repeatEnd" => new LocalReply.Repeat(LocalReply.RepeatKind.End),
        "repeatSlower" => new LocalReply.Repeat(LocalReply.RepeatKind.Slower),
        var other => throw new InvalidDataException(other),
    };

    [Fact]
    public void Preparing_DropsPoliteWordsAndPunctuation_AndNothingElse()
    {
        foreach (var row in LocalAnswers.Rows("prepared", 10))
            Assert.Equal(LocalAnswers.Text(row, "is"), LocalReply.Prepare(LocalAnswers.Text(row, "say")));
    }

    [Fact]
    public void EveryCommandInTheTable_IsKnown()
    {
        foreach (var row in LocalAnswers.Rows("commands", 60))
        {
            var said = LocalAnswers.Text(row, "say");
            var reply = LocalReply.Match(said);
            Assert.True(Command(row) == reply, $"\"{said}\" gave {reply}");
        }
        Assert.Equal(LocalReply.UsualFocusMinutes, LocalAnswers.Part("usualMinutes").GetInt32());
    }

    [Fact]
    public void EverySumInTheTable_IsWorkedOut()
    {
        foreach (var row in LocalAnswers.Rows("sums", 40))
        {
            var asked = LocalAnswers.Text(row, "ask");
            var expected = new LocalSum(LocalAnswers.Text(row, "page"), LocalAnswers.Text(row, "voice"));
            var sum = LocalSum.Parse(asked);
            Assert.True(expected == sum, $"\"{asked}\" gave {sum}");
            Assert.Equal(new LocalReply.Sum(expected), LocalReply.Match(asked));
        }
    }

    [Fact]
    public void WhatOnlyLooksLikeOne_GoesToTheAi()
    {
        foreach (var row in LocalAnswers.Rows("forTheAI", 100))
        {
            var question = row.GetString() ?? "";
            var reply = LocalReply.Match(question);
            Assert.True(reply is null, $"\"{question}\" gave {reply}");
            Assert.Null(LocalSum.Parse(question));
        }
        // Very long texts are not looked at.
        Assert.Null(LocalReply.Match(string.Concat(Enumerable.Repeat("1 + ", 60)) + "1"));
        Assert.Null(LocalReply.Match(string.Concat(Enumerable.Repeat("stop ", 60))));
    }

    [Fact]
    public void WhatIsSaidAboutTheTimer()
    {
        Assert.Equal("25 minutes, starting now.", LocalReply.Started(25));
        Assert.Equal("Stopped. 12 minutes counted.", LocalReply.Stopped(12));
        Assert.Equal("Stopped. 1 minute counted.", LocalReply.Stopped(1));
        Assert.Equal("Stopped. 0 minutes counted.", LocalReply.Stopped(0));
    }
}

public class RememberingSpeechTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static IReadOnlyList<SpeechChunk> Chunks(string words) => SpeechChunker.MakeChunks([new SpokenSegment(words)]);

    [Fact]
    public void TheLastAnswer_IsKeptForTenMinutes()
    {
        foreach (var row in LocalAnswers.Rows("spoken", 5))
        {
            var clock = new Clock();
            var memory = new SpokenAnswerMemory(clock);
            memory.Said(LocalAnswers.Text(row, "said"));
            clock.Now += TimeSpan.FromSeconds(row.GetProperty("after").GetDouble());
            Assert.Equal(row.GetProperty("whole").GetString(), memory.Whole());
            Assert.Equal(row.GetProperty("end").GetString(), memory.End());
        }
    }

    [Fact]
    public void SaidAgain_TheTenMinutesBeginAgain()
    {
        var clock = new Clock();
        var memory = new SpokenAnswerMemory(clock);
        memory.SaidAgain();
        Assert.Null(memory.Whole());
        memory.Said("One.");
        memory.Said("Two.");
        clock.Now += TimeSpan.FromSeconds(500);
        memory.SaidAgain();
        clock.Now += TimeSpan.FromSeconds(500);
        Assert.Equal("Two.", memory.Whole());
    }

    [Fact]
    public async Task TheVoice_RemembersWhatItSaid_AndIsSlowOnlyWhileItSaysItAgain()
    {
        var voice = new Fakes.FakeSpeech([]);
        var speech = new RememberingSpeech(voice);
        await speech.SpeakAsync(Chunks("It is a queue. First in, first out. Like a line at a shop."), CancellationToken.None);
        Assert.Equal("It is a queue. First in, first out. Like a line at a shop.", speech.LastSaid.Whole());
        Assert.Equal(1, speech.Pace);

        voice.Gate = new TaskCompletionSource();
        var again = speech.SpeakAgainAsync(Chunks("Like a line at a shop."), 0.8, CancellationToken.None);
        Assert.Equal(0.8, speech.Pace);
        voice.Gate.SetResult();
        await again.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, speech.Pace);
        // Only a part was said again: the whole answer is still there.
        Assert.Equal("It is a queue. First in, first out. Like a line at a shop.", speech.LastSaid.Whole());

        await speech.SpeakAsync(Chunks("Yes."), CancellationToken.None);
        Assert.Equal(1, speech.Pace);
        Assert.Equal("Yes.", speech.LastSaid.Whole());
        Assert.Equal(3, voice.Spoken.Count);
    }

    [Fact]
    public async Task Captions_ComeThroughFromTheVoice()
    {
        var speech = new RememberingSpeech(new Fakes.FakeSpeech([]));
        var captions = new List<string?>();
        void Show(string? caption) => captions.Add(caption);
        speech.CaptionChanged += Show;
        await speech.SpeakAsync(Chunks("Yes."), CancellationToken.None);
        speech.CaptionChanged -= Show;
        await speech.SpeakAsync(Chunks("No."), CancellationToken.None);
        Assert.Equal(["Yes."], captions);
    }
}

public class SayingWhatWasAnsweredHereTests
{
    [Fact]
    public async Task ItIsSaidLikeAnAnswer_AndNothingIsLookedAtOrSent()
    {
        var f = new Fakes();
        await f.Pipeline.SayHereAsync("12 times 8 is 96.", f.Speech.SpeakAsync);
        f.Pipeline.RememberHere("what is 12 times 8", "12 times 8 is 96.");

        Assert.Equal("12 times 8 is 96.", Assert.Single(Assert.Single(f.Speech.Spoken)).DisplayText);
        Assert.Contains("status:Speaking", f.Events);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
        Assert.False(f.Pipeline.IsAnswerInProgress);
        Assert.Equal(0, f.Capturer.Looks);
        Assert.Empty(f.Model.Requests);
        Assert.Equal([new ConversationTurn("what is 12 times 8", "12 times 8 is 96.")], f.Pipeline.History);
    }

    [Fact]
    public async Task Stop_EndsIt()
    {
        var f = new Fakes();
        f.Speech.Gate = new TaskCompletionSource();
        var saying = f.Pipeline.SayHereAsync("25 minutes, starting now.", f.Speech.SpeakAsync);
        Assert.True(f.Pipeline.IsAnswerInProgress);
        f.Pipeline.Stop();
        await saying.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(f.Pipeline.IsAnswerInProgress);
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
    }

    [Fact]
    public async Task ItEndsTheAnswerBeforeIt()
    {
        var f = new Fakes();
        f.Model.Gate = new TaskCompletionSource();
        var asking = f.Pipeline.AskAsync("what is this");
        await f.Pipeline.SayHereAsync("No timer is running.", f.Speech.SpeakAsync);
        Assert.Null(await asking.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(f.Speech.Spoken);
    }

    [Fact]
    public async Task AVoiceThatFails_LeavesThambiReady()
    {
        var f = new Fakes();
        await f.Pipeline.SayHereAsync("Yes.", (_, _) => throw new InvalidOperationException());
        Assert.Equal(BuddyStatus.Idle, f.Overlay.Status);
        Assert.False(f.Pipeline.IsAnswerInProgress);
    }
}
