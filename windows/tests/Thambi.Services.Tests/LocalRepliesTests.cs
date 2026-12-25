using Thambi.Core.Ask;
using Thambi.Core.Library;
using Thambi.Core.Privacy;
using Thambi.Core.Speech;
using Thambi.Core.Study;
using Thambi.Services.Ask;
using Thambi.Services.Practice;

namespace Thambi.Services.Tests;

/// <summary>What is done for a sentence that needs no AI. Which sentences those are is tested in LocalReplyTests.</summary>
public sealed class LocalRepliesTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new Still();

        /// <summary>As while the PC sleeps: it never rings by itself.</summary>
        private sealed class Still : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private readonly StudyFiles _files = new();
    private readonly Clock _clock = new();
    private readonly List<string> _done = [];
    /// <summary>How often the problem of the question before was over.</summary>
    private int _over;
    private readonly SpokenAnswerMemory _lastSaid;
    private readonly FocusTimer _focus;
    private readonly StudyProgressStore _progress;
    private readonly LocalReplies _replies;

    public LocalRepliesTests()
    {
        _lastSaid = new SpokenAnswerMemory(_clock);
        _progress = new StudyProgressStore(_files.Folder("Practice"), () => StudyFiles.Today);
        _focus = new FocusTimer(_progress, _clock);
        _replies = new LocalReplies(_files.Settings, _focus, _lastSaid, new LocalReplies.Hands
        {
            Stop = () => _done.Add("stop"),
            ClearMarks = () => _done.Add("clear"),
            OpenPage = page => _done.Add("open " + page),
            Say = words => Done("say " + words),
            SayAgain = (words, pace) => Done(FormattableString.Invariant($"again {pace} {words}")),
            Remember = (question, answer) => _done.Add($"remember {question} | {answer}"),
            Done = () => _over++,
        }, _clock);
        Agree();
    }

    public void Dispose()
    {
        _focus.Dispose();
        _files.Dispose();
    }

    private Task Done(string what)
    {
        _done.Add(what);
        return Task.CompletedTask;
    }

    private void Agree() => _files.Settings.Update(s => s with { AcceptedLegalVersion = ThambiPrivacy.CurrentVersion });

    /// <summary>What was done, or null when the words go to the AI.</summary>
    private async Task<string?> After(string words)
    {
        _done.Clear();
        return await _replies.TryAsync(words) ? string.Join(", ", _done) : null;
    }

    [Fact]
    public async Task ACommand_IsDoneWithoutAWord()
    {
        Assert.Equal("stop", await After("Stop."));
        Assert.Equal("stop, clear", await After("clear the marks"));
        Assert.Equal("stop, open notes", await After("open my notes"));
        // Every page there is a name for.
        foreach (var page in Enum.GetValues<LocalPage>())
        {
            var tag = page.ToString().ToLowerInvariant();
            Assert.Equal($"stop, open {tag}", await After($"open {tag}"));
        }
    }

    [Fact]
    public async Task EverythingElse_GoesToTheAi_AndNothingHasHappened()
    {
        Assert.Null(await After("how do I stop a chemical reaction"));
        Assert.Empty(_done);
    }

    [Fact]
    public async Task WhatIsDoneHere_EndsTheProblemOfTheQuestionBefore()
    {
        await After("how do I stop a chemical reaction");
        await After("say that again"); // nothing was said yet, so this goes to the AI as well
        Assert.Equal(0, _over);
        await After("what is 12 times 8?");
        await After("stop");
        Assert.Equal(2, _over);
    }

    [Fact]
    public void KnowingTheWords_DoesNothingYet()
    {
        Assert.True(_replies.Knows("stop"));
        Assert.True(_replies.Knows("12 times 8"));
        Assert.False(_replies.Knows("how do I stop a chemical reaction"));
        Assert.Empty(_done);
    }

    [Fact]
    public async Task BeforeTheAgreement_NothingIsDoneHere()
    {
        _files.Settings.Update(s => s with { AcceptedLegalVersion = 0 });
        Assert.False(_replies.Knows("stop"));
        Assert.Null(await After("start a 25 minute timer"));
        Assert.Null(await After("12 times 8"));
        Assert.Empty(_done);
        Assert.False(_focus.IsRunning);
    }

    [Fact]
    public async Task TheFocusTimer_StartsAndStops_AndCountsItsMinutes()
    {
        Assert.Equal("say No timer is running.", await After("stop the timer"));
        Assert.Equal("say 25 minutes, starting now.", await After("start a focus timer"));
        Assert.Equal(25, _focus.Minutes);
        _clock.Now += TimeSpan.FromMinutes(12.5);
        Assert.Equal("say Stopped. 12 minutes counted.", await After("stop the timer"));
        Assert.False(_focus.IsRunning);
        Assert.Equal(12, _progress.MinutesToday);
    }

    [Fact]
    public async Task ANewSession_CountsTheMinutesOfTheOneBefore()
    {
        await After("focus for 40 minutes");
        _clock.Now += TimeSpan.FromMinutes(10);
        Assert.Equal("say 30 minutes, starting now.", await After("focus for 30 minutes"));
        Assert.Equal(10, _progress.MinutesToday);
        Assert.Equal(30, _focus.Minutes);
        Assert.Equal(_clock.Now, _focus.StartedAt);
    }

    [Fact]
    public async Task ASessionThatEndedWhileThePcSlept_CountsNoMoreThanItsLength()
    {
        await After("start a focus timer");
        _clock.Now += TimeSpan.FromHours(3);
        Assert.Equal("say No timer is running.", await After("stop the timer"));
        Assert.Equal(25, _progress.MinutesToday);
    }

    [Fact]
    public async Task SayThatAgain_OnlyWhileItIsRemembered()
    {
        Assert.Null(await After("say that again"));
        _lastSaid.Said("It is a queue. First in, first out. Like a line at a shop.");
        Assert.Equal("again 1 It is a queue. First in, first out. Like a line at a shop.", await After("say that again"));
        Assert.Equal("again 1 First in, first out. Like a line at a shop.", await After("repeat the last part"));
        Assert.Equal("again 0.8 It is a queue. First in, first out. Like a line at a shop.", await After("say that slower"));
        _clock.Now += TimeSpan.FromMinutes(10);
        foreach (var words in new[] { "say that again", "repeat the last part", "say that slower" }) Assert.Null(await After(words));
    }

    [Fact]
    public async Task ASum_IsSaidInEnglish_AndNeverInRestricted()
    {
        const string answer = "remember what is 12 times 8? | 12 times 8 is 96., say 12 times 8 is 96.";
        Assert.Equal(answer, await After("what is 12 times 8?"));
        _files.Settings.Update(s => s with { AnswerLanguage = StudyLanguage.English });
        Assert.Equal(answer, await After("what is 12 times 8?"));
        _files.Settings.Update(s => s with { AnswerLanguage = StudyLanguage.Tamil });
        Assert.Null(await After("what is 12 times 8?"));
        // Commands are for every language and every study mode.
        Assert.Equal("stop", await After("stop"));
        _files.Settings.Update(s => s with { AnswerLanguage = StudyLanguage.SameAsQuestion, StudyMode = StudyMode.Restricted });
        Assert.Null(await After("what is 12 times 8?"));
        Assert.Empty(_done);
        Assert.Equal("stop", await After("stop"));
    }
}
