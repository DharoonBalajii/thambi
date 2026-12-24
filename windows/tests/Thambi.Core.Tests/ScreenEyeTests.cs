using System.Globalization;
using Thambi.Core.Cloud;
using Thambi.Core.Privacy;
using Thambi.Core.Tray;

namespace Thambi.Core.Tests;

/// <summary>The saved switch in a few variables, never in the real Credential Manager or settings.</summary>
internal sealed class FakeEyeStorage : IScreenEyeStorage
{
    public SecretLookup Saved { get; set; } = SecretLookup.Missing;
    public bool CanSave { get; set; } = true;
    public readonly List<string> Writes = [];
    public bool IsIntroduced { get; set; }
    public string? UnsavedOff { get; set; }
    public bool IsClosedLineSaid { get; set; }

    public SecretLookup ReadText() => Saved;

    public bool WriteText(string text)
    {
        if (!CanSave) return false;
        Writes.Add(text);
        Saved = new SecretLookup.Found(text);
        return true;
    }

    /// <summary>A switch that is known on this PC and says this.</summary>
    public static FakeEyeStorage Saying(string text) => new() { Saved = new SecretLookup.Found(text), IsIntroduced = true };
}

/// <summary>A clock that moves only when told to. Its timers tick only when told to, too.</summary>
internal sealed class HandClock : TimeProvider
{
    public long Seconds { get; set; } = 1_800_000_000;
    public readonly List<HandTimer> Timers = [];

    public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new HandTimer(callback, state);
        Timers.Add(timer);
        return timer;
    }

    public int RunningTimers => Timers.Count(timer => timer.IsRunning);

    public void Tick()
    {
        foreach (var timer in Timers.Where(timer => timer.IsRunning).ToArray()) timer.Tick();
    }

    internal sealed class HandTimer(TimerCallback callback, object? state) : ITimer
    {
        public bool IsRunning { get; private set; } = true;
        public void Tick() => callback(state);
        public bool Change(TimeSpan dueTime, TimeSpan period) => IsRunning;
        public void Dispose() => IsRunning = false;
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>What the saved text means. The same table is in Tests/core/main.swift: change both together.</summary>
public class ScreenEyeRuleTests
{
    private const long Now = 1_800_000_000;

    private static EyeState StateOf(string text) => text switch
    {
        "on" => EyeState.On,
        "off" => EyeState.Off,
        _ => EyeState.OffUntil(long.Parse(text["off-until:".Length..], CultureInfo.InvariantCulture)),
    };

    [Theory]
    // As saved.
    [InlineData("on", "on", null)]
    [InlineData("off", "off", null)]
    [InlineData("off-until:1800003600", "off-until:1800003600", null)]
    [InlineData("off-until:1800000001", "off-until:1800000001", null)]
    // The hour is over: on again, and saved as on.
    [InlineData("off-until:1800000000", "on", "on")]
    [InlineData("off-until:1799999999", "on", "on")]
    [InlineData("off-until:0", "on", "on")]
    // A day ahead is the most that can be true. Further ahead, nobody knows when the hour ends.
    [InlineData("off-until:1800086400", "off-until:1800086400", null)]
    [InlineData("off-until:1800086401", "off", "off")]
    [InlineData("off-until:999999999999", "off", "off")]
    // Damaged: always off, and saved as off.
    [InlineData("off-until:99999999999999999999999999", "off", "off")]
    [InlineData("off-until:-5", "off", "off")]
    [InlineData("off-until:+1800003600", "off", "off")]
    [InlineData("off-until:01800003600", "off", "off")]
    [InlineData("off-until:1800003600.5", "off", "off")]
    [InlineData("off-until: 1800003600", "off", "off")]
    [InlineData("off-until:1800003600 ", "off", "off")]
    [InlineData("off-until:\u0967\u096E\u0966\u0966\u0966\u0966\u0969\u096C\u0966\u0966", "off", "off")]
    [InlineData("off-until:soon", "off", "off")]
    [InlineData("off-until:", "off", "off")]
    [InlineData("off-until", "off", "off")]
    [InlineData("Off-Until:1800000000", "off", "off")]
    [InlineData("", "off", "off")]
    [InlineData("On", "off", "off")]
    [InlineData("ON", "off", "off")]
    [InlineData(" on", "off", "off")]
    [InlineData("on\n", "off", "off")]
    [InlineData("on please", "off", "off")]
    [InlineData("OFF", "off", "off")]
    [InlineData("true", "off", "off")]
    [InlineData("1", "off", "off")]
    public void TheSavedText(string saved, string means, string? writes) =>
        Assert.Equal(new EyeReading(StateOf(means), writes), ScreenEye.Read(new SecretLookup.Found(saved), Now, isIntroduced: true));

    [Fact]
    public void AVeryLongText_IsOff() =>
        Assert.Equal(new EyeReading(EyeState.Off, "off"), ScreenEye.Read(new SecretLookup.Found(string.Concat(Enumerable.Repeat("on", 50_000))), Now, isIntroduced: true));

    /// <summary>First start with the switch: on. Something that is saved already still counts.</summary>
    [Theory]
    [InlineData(null, "on", "on")]
    [InlineData("on", "on", null)]
    [InlineData("off", "off", null)]
    [InlineData("gibberish", "off", "off")]
    public void TheFirstStart(string? saved, string means, string? writes)
    {
        var stored = saved is null ? SecretLookup.Missing : new SecretLookup.Found(saved);
        Assert.Equal(new EyeReading(StateOf(means), writes, Introduces: true), ScreenEye.Read(stored, Now, isIntroduced: false));
    }

    [Fact]
    public void Removed_IsOff_AndCouldNotBeAsked_IsOffForNow()
    {
        // Known here before, and gone: something removed it.
        Assert.Equal(new EyeReading(EyeState.Off, "off"), ScreenEye.Read(SecretLookup.Missing, Now, isIntroduced: true));
        // Nothing is written over what is there.
        Assert.Equal(new EyeReading(EyeState.Off, IsForNow: true), ScreenEye.Read(new SecretLookup.Unavailable(5), Now, isIntroduced: true));
        Assert.Equal(new EyeReading(EyeState.Off, IsForNow: true), ScreenEye.Read(new SecretLookup.Unavailable(5), Now, isIntroduced: false));
    }

    [Theory]
    [InlineData("on")]
    [InlineData("off")]
    [InlineData("off-until:1800003600")]
    public void SavedAndReadBack(string text)
    {
        Assert.Equal(text, ScreenEye.TextFor(StateOf(text)));
        Assert.Equal(new EyeReading(StateOf(text)), ScreenEye.Read(new SecretLookup.Found(text), Now, isIntroduced: true));
    }

    /// <summary>The clock while Thambi runs, with an hour that ends at 1,800,003,600. Null: nothing changes.</summary>
    [Theory]
    [InlineData(1_800_003_599, null)]   // a second before the end
    [InlineData(1_800_003_600, "on")]
    [InlineData(1_800_090_000, "on")]   // the end was missed, asleep for a day
    [InlineData(1_799_998_200, null)]   // clock back half an hour
    [InlineData(1_799_917_200, null)]   // clock back to a day before the end
    [InlineData(1_799_917_199, "off")]  // further back: off until turned on
    public void TheClock(long now, string? becomes)
    {
        var expected = becomes is null ? null : new EyeReading(StateOf(becomes), becomes);
        Assert.Equal(expected, ScreenEye.Refreshed(EyeState.OffUntil(1_800_003_600), now));
    }

    [Fact]
    public void OnAndOff_DontDependOnTheClock()
    {
        Assert.Null(ScreenEye.Refreshed(EyeState.On, 0));
        Assert.Null(ScreenEye.Refreshed(EyeState.Off, 4_000_000_000));
        Assert.Equal("off-until:1800003600", ScreenEye.TextFor(ScreenEye.OffForAnHour(Now)));
    }

    [Fact]
    public void TheStatus_SaysUntilWhen()
    {
        Assert.Equal("Thambi can't see your screen", ScreenEye.StatusText(null));
        Assert.Equal("Thambi can't see your screen", ScreenEye.StatusText(""));
        Assert.Equal("Thambi can't see your screen until 4:35 pm", ScreenEye.StatusText("4:35 pm"));
        // 1,800,000,000 is 08:00 UTC, 13:30 in India.
        var india = TimeZoneInfo.CreateCustomTimeZone("India", new TimeSpan(5, 30, 0), "India", "India");
        Assert.Equal("13:30", ScreenEye.EndTime(EyeState.OffUntil(Now), india, CultureInfo.InvariantCulture));
        Assert.Equal("1:30 PM", ScreenEye.EndTime(EyeState.OffUntil(Now), india, TwelveHours()));
        Assert.Null(ScreenEye.EndTime(EyeState.On, india, CultureInfo.InvariantCulture));
        Assert.Null(ScreenEye.EndTime(EyeState.Off, india, CultureInfo.InvariantCulture));
    }

    /// <summary>A culture of its own: what "en-US" writes between the time and PM depends on the PC.</summary>
    internal static CultureInfo TwelveHours()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.DateTimeFormat.ShortTimePattern = "h:mm tt";
        return culture;
    }
}

/// <summary>Answering without a picture. The same cases are in Tests/core/main.swift.</summary>
public class MissingPictureTests
{
    private const string ClosedNote = "\n\n(no screenshot this time: i switched off \"Thambi can see my screen\", so you can't see my screen at all. answer from my words alone. don't guess what is on the screen, and don't use [POINT] or [MARK] tags. if my question needs the screen, say so in one short sentence and tell me the switch \"Thambi can see my screen\" is in the tray menu. only i can turn it on.)";

    [Theory]
    [InlineData(true, 2, null, 2, null)]
    [InlineData(true, 2, 25, 2, null)]
    [InlineData(true, 2, 1, 1, null)]
    [InlineData(true, 2, 0, 0, MissingPicture.UsedUp)]
    [InlineData(true, 2, -3, 0, MissingPicture.UsedUp)]
    [InlineData(true, 1, null, 1, null)]
    [InlineData(false, 0, null, 0, MissingPicture.EyeClosed)]
    [InlineData(false, 2, 25, 0, MissingPicture.EyeClosed)]
    [InlineData(false, 2, 0, 0, MissingPicture.EyeClosed)]
    public void PicturesToSend(bool isOpen, int taken, int? left, int send, MissingPicture? missing) =>
        Assert.Equal(new PicturePlan(send, missing), MissingPictures.Plan(isOpen, taken, left));

    [Fact]
    public void WhatTheAiIsTold()
    {
        Assert.Equal(ClosedNote, MissingPicture.EyeClosed.PromptNote());
        Assert.Equal(ThambiCloud.WithoutScreenPromptNote, MissingPicture.UsedUp.PromptNote());

        Assert.Equal("", MissingPictures.NoteFor("what is TCP", null, null));
        Assert.Equal("\n\n(marks)", MissingPictures.NoteFor("what is this", null, "\n\n(marks)"));
        // No picture, no marks.
        Assert.Equal(ThambiCloud.WithoutScreenPromptNote, MissingPictures.NoteFor("what is this", MissingPicture.UsedUp, "\n\n(marks)"));
        Assert.Equal(ClosedNote, MissingPictures.NoteFor("what is this", MissingPicture.EyeClosed, "\n\n(marks)"));
        // Asked to switch it: only told where the switch is.
        Assert.Equal(ScreenEye.SwitchPromptNote, MissingPictures.NoteFor("turn off the screen eye", null, null));
        Assert.Equal(ClosedNote, MissingPictures.NoteFor("turn on the screen eye", MissingPicture.EyeClosed, null));
    }

    [Fact]
    public void WhatTheStudentHears()
    {
        Assert.Equal("I can't see your screen right now, so I'll answer from what you said. ", MissingPicture.EyeClosed.SpokenNote(isClosedLineSaid: false));
        Assert.Null(MissingPicture.EyeClosed.SpokenNote(isClosedLineSaid: true));
        // Used-up pictures are said each time.
        Assert.Equal("Today's screenshots are used up, so I can't see your screen. ", MissingPicture.UsedUp.SpokenNote(isClosedLineSaid: true));
    }

    [Theory]
    [InlineData("turn off the screen eye")]
    [InlineData("Turn the screen eye off.")]
    [InlineData("switch off your eyes")]
    [InlineData("switch my screen sharing off")]
    [InlineData("turn off screen access")]
    [InlineData("please stop looking at my screen")]
    [InlineData("don't look at my screen")]
    [InlineData("don\u2019t read my screen")]
    [InlineData("do not watch the screen")]
    [InlineData("never capture my screen")]
    [InlineData("close your eyes")]
    [InlineData("Open your eyes")]
    public void AboutTheSwitch(string words) => Assert.True(ScreenEye.AsksAboutTheSwitch(words));

    [Theory]
    [InlineData("")]
    [InlineData("look at my screen")]
    [InlineData("what is on my screen")]
    [InlineData("can you see this")]
    [InlineData("turn off the stove")]
    [InlineData("how do i turn on dark mode")]
    [InlineData("turn screenshots into notes")]
    [InlineData("explain eye anatomy")]
    [InlineData("stop explaining")]
    [InlineData("what does the screen reader do")]
    [InlineData("read my screen to me")]
    public void NotAboutTheSwitch(string words) => Assert.False(ScreenEye.AsksAboutTheSwitch(words));

    [Theory]
    [InlineData(ScreenEye.Title)]
    [InlineData(ScreenEye.ClosedStatus)]
    [InlineData(ScreenEye.OffForAnHourTitle)]
    [InlineData(ScreenEye.OffUntilTurnedOnTitle)]
    [InlineData(ScreenEye.CannotOperateLine)]
    [InlineData(ScreenEye.SwitchPromptNote)]
    [InlineData(ScreenEyeTrayLines.TurnOffForAnHour)]
    [InlineData(ScreenEyeTrayLines.TurnOffUntilTurnedOn)]
    [InlineData(ScreenEyeTrayLines.TurnOn)]
    [InlineData(ClosedNote)]
    public void PlainWords(string text)
    {
        Assert.DoesNotContain("\u2014", text);
        Assert.DoesNotContain("!", text);
    }
}

/// <summary>The switch while Thambi runs, over restarts, with a Credential Manager that says no.</summary>
public class ScreenEyeControlTests
{
    private readonly HandClock _clock = new();
    private FakeEyeStorage _storage = new();

    private ScreenEyeControl Start() => new(_storage, _clock);

    private static void AssertRefused(ScreenEyeControl eye)
    {
        Assert.False(eye.IsOpenNow());
        Assert.True(eye.IsClosed);
        Assert.Throws<ScreenEyeClosedException>(eye.RequireOpen);
    }

    private static void AssertOpen(ScreenEyeControl eye)
    {
        Assert.True(eye.IsOpenNow());
        Assert.False(eye.IsClosed);
        eye.RequireOpen();
    }

    [Fact]
    public void FirstStart_IsOn_ThenItStaysWhereTheStudentPutIt()
    {
        var eye = Start();
        AssertOpen(eye);
        Assert.Equal(["on"], _storage.Writes);
        Assert.True(_storage.IsIntroduced);

        eye.StudentTurnedOff(forAnHour: false);
        AssertRefused(eye);
        Assert.Equal("off", _storage.Writes[^1]);

        _clock.Seconds += 10 * 86_400;
        eye = Start();
        AssertRefused(eye);
        eye.StudentTurnedOn();
        AssertOpen(eye);
        Assert.Equal("on", _storage.Writes[^1]);
        AssertOpen(Start());
    }

    [Fact]
    public void AnHourOff_EndsByItself()
    {
        var eye = Start();
        eye.StudentTurnedOff(forAnHour: true);
        var end = _clock.Seconds + 3_600;
        Assert.Equal(EyeState.OffUntil(end), eye.State);
        Assert.Equal($"off-until:{end}", _storage.Writes[^1]);

        _clock.Seconds = end - 1;
        eye = Start();   // the hour goes on after a restart
        Assert.Equal(EyeState.OffUntil(end), eye.State);
        AssertRefused(eye);

        _clock.Seconds = end;
        AssertOpen(eye);
        Assert.Equal("on", _storage.Writes[^1]);

        _clock.Seconds = end - 1_800;   // setting the clock back doesn't close it again
        AssertOpen(eye);
        AssertOpen(Start());
    }

    [Fact]
    public void TheTimer_OpensTheEyesWithoutAQuestion_AndStops()
    {
        var eye = Start();
        Assert.Equal(0, _clock.RunningTimers);
        var changes = 0;
        eye.Changed += () => changes++;

        eye.StudentTurnedOff(forAnHour: true);
        Assert.Equal(1, _clock.RunningTimers);
        _clock.Seconds += 3_599;
        _clock.Tick();
        Assert.False(eye.State.IsOn);
        Assert.Equal(1, changes);
        _clock.Seconds += 1;
        _clock.Tick();
        Assert.True(eye.State.IsOn);
        Assert.Equal(2, changes);
        Assert.Equal(0, _clock.RunningTimers);
    }

    [Fact]
    public void AClockSetBackByDays_MeansOffUntilTurnedOn()
    {
        var eye = Start();
        eye.StudentTurnedOff(forAnHour: true);
        _clock.Seconds -= 3 * 86_400;
        _clock.Tick();
        Assert.Equal(EyeState.Off, eye.State);
        Assert.Equal("off", _storage.Writes[^1]);
        Assert.Equal(0, _clock.RunningTimers);
    }

    [Fact]
    public void TheLine_IsSaidOnceForEachSwitchOff()
    {
        var eye = Start();
        eye.ClosedLineWasSaid();
        Assert.False(eye.IsClosedLineSaid);   // nothing to say while it is on

        eye.StudentTurnedOff(forAnHour: true);
        Assert.False(eye.IsClosedLineSaid);
        eye.ClosedLineWasSaid();
        Assert.True(eye.IsClosedLineSaid);
        Assert.True(Start().IsClosedLineSaid);   // also after a restart

        eye.StudentTurnedOff(forAnHour: false);
        Assert.True(eye.IsClosedLineSaid);   // another kind of off is not a new switch-off
        eye.StudentTurnedOn();
        eye.StudentTurnedOff(forAnHour: false);
        Assert.False(eye.IsClosedLineSaid);
    }

    [Fact]
    public void RemovedOrDamagedBehindTheStudentsBack_IsOff()
    {
        _storage = new FakeEyeStorage { IsIntroduced = true };
        AssertRefused(Start());
        Assert.Equal(["off"], _storage.Writes);

        _storage = FakeEyeStorage.Saying("ON");
        AssertRefused(Start());
        Assert.Equal(["off"], _storage.Writes);
    }

    [Fact]
    public void CannotBeRead_IsOffForNow_AndAskedAgain()
    {
        _storage = new FakeEyeStorage { Saved = new SecretLookup.Unavailable(5), IsIntroduced = true };
        var eye = Start();
        AssertRefused(eye);
        Assert.Empty(_storage.Writes);

        _storage.Saved = new SecretLookup.Found("on");
        AssertRefused(eye);   // asking for a picture doesn't ask Credential Manager
        _clock.Tick();
        AssertOpen(eye);
        Assert.Empty(_storage.Writes);
        Assert.Equal(0, _clock.RunningTimers);
    }

    [Fact]
    public void CannotBeRead_IsNotAskedForEver_AndTheStudentCanStillTurnItOn()
    {
        _storage = new FakeEyeStorage { Saved = new SecretLookup.Unavailable(5), IsIntroduced = true };
        var eye = Start();
        for (var i = 0; i < 50; i++) _clock.Tick();
        Assert.Equal(0, _clock.RunningTimers);
        AssertRefused(eye);
        eye.StudentTurnedOn();
        AssertOpen(eye);
        Assert.Equal(["on"], _storage.Writes);
    }

    [Fact]
    public void AnOffThatCannotBeSaved_StillCountsAfterARestart()
    {
        _storage = FakeEyeStorage.Saying("on");
        _storage.CanSave = false;
        var eye = Start();
        eye.StudentTurnedOff(forAnHour: false);
        AssertRefused(eye);
        Assert.Equal(new SecretLookup.Found("on"), _storage.Saved);
        Assert.Equal("off", _storage.UnsavedOff);

        eye = Start();
        AssertRefused(eye);
        _storage.CanSave = true;
        _clock.Tick();
        Assert.Equal(new SecretLookup.Found("off"), _storage.Saved);
        Assert.Null(_storage.UnsavedOff);
    }

    [Theory]
    [InlineData("on")]
    [InlineData("off-until:1799999999")]
    public void ASetting_CannotOpenTheEye(string text)
    {
        _storage = FakeEyeStorage.Saying("off");
        _storage.UnsavedOff = text;
        AssertRefused(Start());
        Assert.Null(_storage.UnsavedOff);
    }

    [Fact]
    public void AStrangeSetting_ClosesTheEye()
    {
        _storage = FakeEyeStorage.Saying("on");
        _storage.UnsavedOff = "nonsense";
        AssertRefused(Start());
    }

    [Fact]
    public void AnOnThatCannotBeSaved_IsOffAtTheNextStart()
    {
        _storage = FakeEyeStorage.Saying("off");
        _storage.UnsavedOff = "off";
        _storage.CanSave = false;
        var eye = Start();
        eye.StudentTurnedOn();
        AssertOpen(eye);
        Assert.Null(_storage.UnsavedOff);
        AssertRefused(Start());
    }

    [Fact]
    public void AFirstStartThatCannotSave_IsStillAFirstStartNextTime()
    {
        _storage.CanSave = false;
        AssertOpen(Start());
        Assert.False(_storage.IsIntroduced);
    }

    [Fact]
    public void AfterEraseEverything_NothingIsWrittenAnyMore()
    {
        _storage = FakeEyeStorage.Saying("on");
        var eye = Start();
        eye.StudentTurnedOff(forAnHour: true);
        eye.Forget();
        _storage.Writes.Clear();
        Assert.Equal(0, _clock.RunningTimers);

        _clock.Seconds += 7_200;
        eye.StudentTurnedOn();
        eye.ClosedLineWasSaid();
        AssertRefused(eye);
        Assert.Empty(_storage.Writes);
        Assert.False(_storage.IsClosedLineSaid);
    }

    [Fact]
    public void WhoeverListens_MayAskBack_AndHearsOnlyRealChanges()
    {
        var eye = Start();
        var heard = new List<bool>();
        eye.Changed += () => heard.Add(eye.IsOpenNow());
        eye.StudentTurnedOff(forAnHour: false);
        eye.StudentTurnedOff(forAnHour: false);
        eye.StudentTurnedOn();
        Assert.Equal([false, true], heard);
    }
}

public class TrayMenuTests
{
    private readonly HandClock _clock = new();

    private static readonly TimeZoneInfo India = TimeZoneInfo.CreateCustomTimeZone("India", new TimeSpan(5, 30, 0), "India", "India");

    private static IReadOnlyList<TrayMenuItem> Lines(ScreenEyeControl eye) => ScreenEyeTrayLines.For(eye, India, ScreenEyeRuleTests.TwelveHours());

    private static void Click(ScreenEyeControl eye, string text)
    {
        var line = Assert.Single(Lines(eye), shown => shown.Text == text);
        Assert.True(line.IsEnabled);
        Assert.NotNull(line.Action);
        line.Action();
    }

    [Fact]
    public void TheScreenSwitch_WhileOn()
    {
        var eye = new ScreenEyeControl(FakeEyeStorage.Saying("on"), _clock);
        var lines = Lines(eye);
        Assert.Equal(["Thambi can see my screen", "Turn off for 1 hour", "Turn off until I turn it on"], lines.Select(line => line.Text));
        Assert.Equal([true, false, false], lines.Select(line => line.IsTicked));

        Click(eye, "Turn off for 1 hour");
        Assert.Equal(EyeState.OffUntil(_clock.Seconds + 3_600), eye.State);
        eye.StudentTurnedOn();
        Click(eye, "Turn off until I turn it on");
        Assert.Equal(EyeState.Off, eye.State);
        eye.StudentTurnedOn();
        Click(eye, "Thambi can see my screen");   // a click on a ticked line takes the tick away
        Assert.Equal(EyeState.Off, eye.State);
    }

    [Fact]
    public void TheScreenSwitch_WhileOff()
    {
        var eye = new ScreenEyeControl(FakeEyeStorage.Saying("off"), _clock);
        var lines = Lines(eye);
        Assert.Equal(["Thambi can see my screen", "Turn on"], lines.Select(line => line.Text));
        Assert.DoesNotContain(lines, line => line.IsTicked);
        Click(eye, "Turn on");
        Assert.Equal(EyeState.On, eye.State);
        eye.StudentTurnedOff(forAnHour: false);
        Click(eye, "Thambi can see my screen");
        Assert.Equal(EyeState.On, eye.State);
    }

    [Fact]
    public void TheScreenSwitch_ForAnHour_SaysUntilWhen()
    {
        // 14:30 in India, an hour after the clock's 13:30.
        var eye = new ScreenEyeControl(FakeEyeStorage.Saying("off-until:1800003600"), _clock);
        var lines = Lines(eye);
        Assert.Equal(["Thambi can see my screen", "Thambi can't see your screen until 2:30 PM", "Turn on"], lines.Select(line => line.Text));
        Assert.False(lines[1].IsEnabled);
        Assert.Null(lines[1].Action);

        _clock.Seconds += 3_600;   // over, though no timer has ticked yet
        Assert.True(Lines(eye)[0].IsTicked);
    }

    [Fact]
    public void Separators_StandOnlyBetweenLines()
    {
        TrayMenuItem a = new("a"), b = new("b"), line = TrayMenuItem.Separator;
        Assert.Equal([a, line, b], TrayMenu.Tidied([line, line, a, line, line, b, line]));
        Assert.Equal([a, line, b], TrayMenu.Tidied([a, line, new TrayMenuItem(""), line, b]));
        Assert.Empty(TrayMenu.Tidied([line, line]));
        Assert.Empty(TrayMenu.Tidied([]));
    }

    [Fact]
    public void AnAmpersand_IsShown()
    {
        Assert.Equal("Notes && cards", TrayMenu.MenuText("Notes & cards"));
        Assert.Equal("a b", TrayMenu.MenuText("a\tb"));
    }
}

/// <summary>Today's allowance. The same cases are in Tests/core/main.swift.</summary>
public class DailyAllowanceTests
{
    [Theory]
    [InlineData("12", 12)]
    [InlineData(" 0 ", 0)]
    [InlineData(null, null)]
    [InlineData("-1", null)]
    [InlineData("lots", null)]
    [InlineData("9999999", null)]
    [InlineData("99999999999999999999", null)]
    [InlineData("1.5", null)]
    public void HeaderCounts(string? text, int? expected) => Assert.Equal(expected, ThambiCloud.HeaderCount(text));

    [Fact]
    public void TheDay_TurnsAtMidnightInIndia()
    {
        Assert.Equal("2026-12-01", ThambiCloud.ServerDay(new DateTimeOffset(2026, 12, 1, 18, 29, 59, TimeSpan.Zero)));
        Assert.Equal("2026-12-02", ThambiCloud.ServerDay(new DateTimeOffset(2026, 12, 1, 18, 30, 1, TimeSpan.Zero)));
    }

    [Fact]
    public void WhatIsLeft_IsKeptForTheDay()
    {
        var clock = new HandClock();
        var allowance = new DailyAllowance(clock);
        Assert.Null(allowance.UploadsLeft);
        allowance.Record(49, 23);
        Assert.Equal(49, allowance.QuestionsLeft);
        Assert.Equal(23, allowance.UploadsLeft);
        allowance.Record(null, 0);   // a missing number keeps the last one
        Assert.Equal(49, allowance.QuestionsLeft);
        Assert.Equal(0, allowance.UploadsLeft);
        allowance.Record(null, null);
        Assert.Equal(0, allowance.UploadsLeft);

        clock.Seconds += 86_400;     // a new day starts fresh
        Assert.Null(allowance.UploadsLeft);
        allowance.Record(48, null);  // and yesterday's number doesn't come back with it
        Assert.Equal(48, allowance.QuestionsLeft);
        Assert.Null(allowance.UploadsLeft);

        allowance.Forget();
        Assert.Null(allowance.QuestionsLeft);
    }

    [Fact]
    public void OnlyThePictures_AreToldApartFromTheQuestions()
    {
        Assert.True(ThambiCloud.IsUploadAllowanceError(429, """{"type":"error","error":{"type":"upload_allowance_error","message":"That is all 25 pictures for today."}}"""));
        Assert.False(ThambiCloud.IsUploadAllowanceError(429, """{"type":"error","error":{"type":"allowance_error","message":"That is all 50 questions for today."}}"""));
        Assert.False(ThambiCloud.IsUploadAllowanceError(503, "upload_allowance_error"));
        Assert.False(ThambiCloud.IsUploadAllowanceError(429, null));
    }
}
