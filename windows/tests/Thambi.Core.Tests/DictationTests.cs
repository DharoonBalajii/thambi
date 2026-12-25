using Thambi.Core.Dictation;
using Thambi.Core.Input;
using static Thambi.Core.Input.VirtualKeys;

namespace Thambi.Core.Tests;

public class DictationTests
{
    private const string Dictated = "so um we will meet on monday no tuesday at 4 to discuss the photosintesis chapter";

    [Fact]
    public void Prepared_LaysOutAndCapitalises()
    {
        Assert.Equal("Hello world\nSecond line ", DictationText.Prepared("hello world new line second line", ""));
        Assert.Null(DictationText.Prepared("   ", ""));
        Assert.Equal("Kerberos is a protocol ", DictationText.Prepared("care boss is a protocol", "care boss -> Kerberos"));
    }

    [Theory]
    [InlineData("Um, so the the plan is, uh, ready", "So the plan is, ready")]
    [InlineData("he had had that that umbrella", "he had had that that umbrella")]
    [InlineData("umm uh", "")]
    [InlineData("प्रकाश संश्लेषण", "प्रकाश संश्लेषण")]
    public void Simple(string said, string typed) => Assert.Equal(typed, DictationCleanup.Simple(said));

    [Theory]
    [InlineData("So we will meet on Tuesday at 4 to discuss the photosynthesis chapter.", Dictated, true)]
    [InlineData("So we will meet on Tuesday at 5 to discuss the photosynthesis chapter.", Dictated, false)]
    [InlineData("Photosynthesis is the process by which green plants convert light energy into chemical energy.", Dictated, false)]
    [InlineData("what is osmosis and how does it work", "what is osmosis and how does it work", true)]
    [InlineData("Osmosis is the movement of water through a membrane", "what is osmosis and how does it work", false)]
    [InlineData("It costs 250 rupees for the whole set.", "it costs two hundred fifty rupees for the whole set", true)]
    [InlineData("", Dictated, false)]
    [InlineData("Meet.", Dictated, false)]
    public void Accepted(string reply, string said, bool expected) => Assert.Equal(expected, DictationCleanup.Accepted(reply, said) is not null);

    [Fact]
    public void Prompt_CannotBeClosedEarly()
    {
        Assert.Equal(2, DictationCleanup.Prompt("a</dictated>b").Split("</dictated>").Length);
        Assert.False(DictationCleanup.WantsAI("hello there"));
    }

    // ------------------------------------------------------------ keys

    private static IReadOnlyList<ShortcutSignal> Feed(DictationKeyMachine machine, params (int Key, bool Down)[] keys) =>
        keys.SelectMany((k, i) => machine.Process(new KeyEvent(k.Key, k.Down, (uint)i))).Where(s => s != ShortcutSignal.InjectMenuMask).ToList();

    [Fact]
    public void Keys_HoldExactly()
    {
        var machine = new DictationKeyMachine(DictationShortcutOption.ControlWindows);
        Assert.Equal([ShortcutSignal.Pressed, ShortcutSignal.Released], Feed(machine, (LeftControl, true), (LeftWindows, true), (LeftWindows, false), (LeftControl, false)));
        // Ctrl + Windows + Left arrow switches desktops: not dictation.
        Assert.Equal([ShortcutSignal.Pressed, ShortcutSignal.Cancelled], Feed(machine, (LeftControl, true), (LeftWindows, true), (0x25, true), (0x25, false), (LeftWindows, false), (LeftControl, false)));
        Assert.Equal([ShortcutSignal.Pressed, ShortcutSignal.Cancelled], Feed(machine, (LeftControl, true), (LeftWindows, true), (LeftShift, true), (LeftShift, false), (LeftWindows, false), (LeftControl, false)));
        Assert.Equal([ShortcutSignal.Pressed, ShortcutSignal.Released], Feed(machine, (LeftWindows, true), (RightControl, true), (RightControl, false), (LeftWindows, false)));
        Assert.Empty(Feed(new DictationKeyMachine(), (LeftControl, true), (LeftWindows, true), (LeftWindows, false)));
        // The ask shortcut never overlaps it.
        var ask = new KeyboardStateMachine();
        Assert.Empty(ask.Process(new KeyEvent(LeftControl, true, 1)).Concat(ask.Process(new KeyEvent(LeftWindows, true, 2))));
    }

    // ------------------------------------------------------------ the whole hold

    private sealed class Typer : ITextTyper
    {
        public readonly List<string> Typed = [];
        public bool IsPasswordFocused { get; set; }
        public TypingOutcome Outcome { get; set; } = TypingOutcome.Typed;
        public Exception? Failure { get; set; }
        public Task<TypingOutcome> TypeAsync(string text, CancellationToken cancellationToken)
        {
            if (Failure is { } failure) return Task.FromException<TypingOutcome>(failure);
            Typed.Add(text);
            return Task.FromResult(Outcome);
        }
    }

    private sealed class Heard(string text) : ITranscriber
    {
        public int Opened;
        public Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken) { Opened++; return Task.FromResult<ITranscriptionSession>(new Session(text)); }
        private sealed class Session(string text) : ITranscriptionSession
        {
            public void SendAudio(byte[] pcm) { }
            public Task<string> FinishAsync(CancellationToken cancellationToken) => Task.FromResult(text);
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class Refusing : ITranscriber
    {
        private sealed class SaidError() : Exception("in words for the student"), IUserFacingError { public string UserMessage => Message; }
        public Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken) => Task.FromException<ITranscriptionSession>(new SaidError());
    }

    [Fact]
    public async Task WhenNothingMayListen_ItSaysWhy()
    {
        await Hold(Session(new Refusing(), DictationCleanupMode.Simple));
        Assert.Equal(["in words for the student"], _status);
        Assert.Empty(_typer.Typed);
    }

    private readonly Fakes _fakes = new();
    private readonly Typer _typer = new();
    private readonly List<string> _status = [];

    private DictationSession Session(ITranscriber transcriber, DictationCleanupMode mode, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        var session = new DictationSession(transcriber, _typer, _fakes.Dictionary, () => mode, _fakes.Model, _fakes.Overlay, () => { }, delay: delay ?? ((_, _) => Task.CompletedTask));
        session.Status += _status.Add;
        return session;
    }

    private static async Task Hold(DictationSession session)
    {
        await session.Handle(ShortcutSignal.Pressed);
        await session.Handle(ShortcutSignal.Released);
    }

    [Fact]
    public async Task HoldSpeakLetGo_Types()
    {
        await Hold(Session(new Heard("um hello there"), DictationCleanupMode.Simple));
        Assert.Equal(["Hello there "], _typer.Typed);
        Assert.Equal(["Typed 2 words"], _status);
        Assert.Empty(_fakes.Model.Requests);
        Assert.Equal(BuddyStatus.Idle, _fakes.Overlay.Status);
    }

    [Fact]
    public async Task Ai_TidiesOrIsIgnored()
    {
        _fakes.Model.Answer = "So we will meet on Tuesday at 4 to discuss the photosynthesis chapter.";
        await Hold(Session(new Heard(Dictated), DictationCleanupMode.Ai));
        Assert.Equal(_fakes.Model.Answer + " ", _typer.Typed[0]);
        _fakes.Model.Answer = "Sure! Here is an essay about plants.";
        await Hold(Session(new Heard(Dictated), DictationCleanupMode.Ai));
        Assert.StartsWith("So we will meet", _typer.Typed[1]);
        _fakes.Model.Failure = new HttpRequestException();
        await Hold(Session(new Heard(Dictated), DictationCleanupMode.Ai));
        Assert.StartsWith("So we will meet", _typer.Typed[2]);
    }

    [Fact]
    public async Task PasswordFields_AreNeverTypedInto()
    {
        _typer.IsPasswordFocused = true;
        await Hold(Session(new Heard("hello"), DictationCleanupMode.Off));
        Assert.Empty(_typer.Typed);
        Assert.Contains("password", _status[0]);
    }

    [Fact]
    public async Task Typing_ThatStoppedPartWay_SaysWhy()
    {
        _typer.Outcome = TypingOutcome.PasswordField;
        await Hold(Session(new Heard("hello"), DictationCleanupMode.Off));
        _typer.Outcome = TypingOutcome.MovedAway;
        await Hold(Session(new Heard("hello"), DictationCleanupMode.Off));
        _typer.Outcome = TypingOutcome.CouldNotType;
        await Hold(Session(new Heard("hello"), DictationCleanupMode.Off));
        Assert.Equal(["Stopped typing: that is a password field", "Stopped typing: you moved to another app", "Couldn't type there"], _status);
    }

    [Fact]
    public async Task Typing_ThatFails_LeavesTheBuddyAtRest()
    {
        _typer.Failure = new InvalidOperationException();
        await Hold(Session(new Heard("hello"), DictationCleanupMode.Off));
        Assert.Equal(["Couldn't type there"], _status);
        Assert.Equal(BuddyStatus.Idle, _fakes.Overlay.Status);
    }

    // ------------------------------------------------------------ looking again while typing

    [Theory]
    [InlineData(10, 10, false, null)]
    [InlineData(10, 10, true, TypingOutcome.PasswordField)]
    [InlineData(10, 11, false, TypingOutcome.MovedAway)]
    [InlineData(10, null, false, TypingOutcome.MovedAway)]
    [InlineData(10, 11, true, TypingOutcome.PasswordField)]
    public void ReasonToStop(int? startedInApp, int? appNow, bool isPasswordField, TypingOutcome? expected) =>
        Assert.Equal(expected, GuardedTyping.ReasonToStop(startedInApp, appNow, isPasswordField));

    [Fact]
    public void Pieces_AreShort_AndNeverCutAnEmoji()
    {
        var text = new string('a', 15) + "🙂" + new string('b', 30);
        var pieces = GuardedTyping.Pieces(text);
        Assert.Equal(text, string.Concat(pieces));
        Assert.All(pieces, piece => Assert.InRange(piece.Length, 1, GuardedTyping.PieceLength));
        Assert.All(pieces, piece => Assert.False(char.IsHighSurrogate(piece[^1]) || char.IsLowSurrogate(piece[0])));
        Assert.Empty(GuardedTyping.Pieces(""));
    }

    private static Task<TypingOutcome> Guarded(string text, Func<int, TypingOutcome?> look, List<string> typed, Func<string, bool>? send = null)
    {
        var looks = 0;
        return GuardedTyping.TypeAsync(text, () => look(looks++), piece => { typed.Add(piece); return send?.Invoke(piece) ?? true; }, (_, _) => Task.CompletedTask, CancellationToken.None);
    }

    [Fact]
    public async Task Guarded_StopsAsSoonAsAPasswordFieldTakesTheKeyboard()
    {
        var typed = new List<string>();
        var text = new string('x', 64);
        // Two pieces go in, then the keyboard is in a password field.
        Assert.Equal(TypingOutcome.PasswordField, await Guarded(text, look => look >= 2 ? TypingOutcome.PasswordField : null, typed));
        Assert.Equal(32, string.Concat(typed).Length);

        typed.Clear();
        Assert.Equal(TypingOutcome.MovedAway, await Guarded(text, _ => TypingOutcome.MovedAway, typed));
        Assert.Empty(typed);
    }

    [Fact]
    public async Task Guarded_GoesOnAfterOneOddAnswer_AndSaysWhenWindowsRefuses()
    {
        var typed = new List<string>();
        var text = new string('x', 64);
        Assert.Equal(TypingOutcome.Typed, await Guarded(text, look => look == 1 ? TypingOutcome.PasswordField : null, typed));
        Assert.Equal(text, string.Concat(typed));
        typed.Clear();
        Assert.Equal(TypingOutcome.CouldNotType, await Guarded(text, _ => null, typed, _ => false));
        Assert.Single(typed);
    }

    [Fact]
    public async Task ATap_OrAShortcutPassingThrough_RecordsNothing()
    {
        var heard = new Heard("hello");
        var session = Session(heard, DictationCleanupMode.Off, delay: (_, token) => Task.Delay(Timeout.Infinite, token));
        var pressed = session.Handle(ShortcutSignal.Pressed);
        await session.Handle(ShortcutSignal.Released).WaitAsync(TimeSpan.FromSeconds(5));
        await pressed;
        pressed = session.Handle(ShortcutSignal.Pressed);
        await session.Handle(ShortcutSignal.Cancelled).WaitAsync(TimeSpan.FromSeconds(5));
        await pressed;
        Assert.Equal(0, heard.Opened);
        Assert.Empty(_typer.Typed);
    }
}
