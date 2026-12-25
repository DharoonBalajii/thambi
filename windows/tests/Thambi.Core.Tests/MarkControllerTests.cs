using Thambi.Core.Design;
using Thambi.Core.Marks;
using Thambi.Core.Pointing;
using Thambi.Core.Tags;

namespace Thambi.Core.Tests;

/// <summary>The buddy, the chip and the news marks get while the app runs. The places are checked as in
/// Tests/marks/painting.swift; how marks look and how long they stay is in <see cref="MarkTests"/>.</summary>
public class MarkControllerTests
{
    private static readonly RectD Monitor = new(0, 0, 1440, 900), Second = new(1440, 0, 1920, 1080);
    private static readonly SizeD Screen = new(1440, 900);
    private static readonly RectD WholeScreen = new(0, 0, 1440, 900);

    private static ScreenCapture Capture(RectD monitor, byte content = 1) => new([content], "screen", true, monitor, 1, 1152, 720);

    private static ScreenMark Box(double x = 300, double y = 300, string label = "loop", RectD? monitor = null) =>
        new(0, MarkKind.Box, new RectD(x, y, 200, 60), label) { Monitor = monitor ?? Monitor, ScreenSize = Screen };

    /// <summary>A label is measured by whoever paints it. Here every letter is seven units wide.</summary>
    private static RectD LabelRect(ShownMark shown) =>
        shown.Mark.Label.Length == 0 ? default : shown.Shape.LabelRect(new SizeD(shown.Mark.Label.Length * 7 + 14, 21), shown.Mark.ScreenSize);

    private static MarkController Asked(MarkKeep keep = MarkKeep.SevenSeconds, MarkPage? page = null, double time = 0)
    {
        var marks = new MarkController(LabelRect);
        marks.OptionsChanged(new MarkOptions { Keep = keep }, time);
        Assert.Null(marks.QuestionAsked([Capture(Monitor)], [], page, time));
        return marks;
    }

    private static bool Meet(RectD one, RectD other) => !one.Intersect(other).IsEmpty;
    private static RectD Head(PointD middle) => new(middle.X - MarkGuide.BuddySize / 2, middle.Y - MarkGuide.BuddySize / 2, MarkGuide.BuddySize, MarkGuide.BuddySize);
    private static bool IsInside(RectD place, RectD all) => place.Left >= all.Left && place.Top >= all.Top && place.Right <= all.Right && place.Bottom <= all.Bottom;

    // Places.

    [Fact]
    public void Flights_AreShort()
    {
        Assert.Equal(0.15, MarkGuide.FlightDuration(0), 6);
        Assert.Equal(0.5, MarkGuide.FlightDuration(800), 6);
        Assert.Equal(0.55, MarkGuide.FlightDuration(5000), 6);
    }

    [Fact]
    public void BuddyAndChip_AreBesideTheMark_WhereverItIs()
    {
        var chip = new SizeD(64, 26);
        SizeD[] sizes = [new(20, 20), new(300, 40), new(700, 500)];
        for (var x = 0; x <= 1300; x += 130)
        {
            for (var y = 0; y <= 860; y += 86)
            {
                foreach (var size in sizes)
                {
                    var region = new RectD(x, y, size.Width, size.Height).Intersect(WholeScreen);
                    var label = new RectD(x, Math.Max(0, y - 27), 90, 21);
                    var head = Head(MarkGuide.RestingSpot(new PointD(region.Center.X, region.Top), region, [region, label], Screen));
                    Assert.True(IsInside(head, WholeScreen) && !Meet(head, region) && !Meet(head, label), $"he rests on the mark at {region}, or off the screen");
                    var place = MarkGuide.ChipRect(chip, region.Union(label), [region, label, new RectD(0, region.Bottom + 4, 1440, 60)], Screen);
                    Assert.True(IsInside(place, WholeScreen) && !Meet(place, region), $"the chip is on the mark at {region}, or off the screen");
                }
            }
        }
    }

    [Fact]
    public void AMarkAroundTheWholeScreen_LeavesACorner()
    {
        var place = MarkGuide.ChipRect(new SizeD(64, 26), WholeScreen, [WholeScreen], Screen);
        Assert.Equal((1432.0, 892.0), (place.Right, place.Bottom));
    }

    [Fact]
    public void TheChip_KeepsOffAnUnderlineToo()
    {
        // The first place for it is right below the box, and there is an underline, which has no height.
        var box = new RectD(300, 300, 200, 60);
        var underline = new RectD(280, 380, 240, 0);
        var free = MarkGuide.ChipRect(new SizeD(64, 26), box, [box], Screen);
        Assert.True(free.Top < underline.Top && underline.Top < free.Bottom);
        var place = MarkGuide.ChipRect(new SizeD(64, 26), box, [box, underline], Screen);
        Assert.True(place.Bottom <= box.Top);
    }

    // The buddy draws.

    [Fact]
    public void TheBuddy_FliesToTheLineAndHoldsThePen()
    {
        var marks = Asked();
        var from = new PointD(700, 600);
        Assert.Equal(MarkOutcome.Drawn, marks.Show(Box(), null, from, reduceMotion: false, 10));
        var drawing = Assert.IsType<MarkDrawing>(marks.Drawing);
        Assert.True(drawing.StartsAt >= 10.15 && drawing.StartsAt <= 10.55);
        Assert.Equal(from, drawing.BuddyAt(10, from, 10));

        var shown = Assert.Single(marks.Marks);
        Assert.Equal(0, shown.Timeline.Frame(drawing.StartsAt - 0.01).Drawn);
        for (var part = 0.0; part < 1; part += 0.1)
        {
            // The sharp corner of his head is where the line has got to.
            var time = drawing.StartsAt + part * (drawing.EndsAt - drawing.StartsAt);
            var corner = Head(drawing.BuddyAt(time, from, 10));
            var tip = shown.Shape.PenTip(shown.Timeline.Frame(time).Drawn);
            Assert.True(Math.Abs(corner.Left - tip.X) < 0.01 && Math.Abs(corner.Top - tip.Y) < 0.01, $"he is not at the pen at {part}");
        }
        var rest = Head(drawing.BuddyAt(drawing.RestsFrom, from, 10));
        Assert.False(Meet(rest, shown.Shape.Bounds) || Meet(rest, LabelRect(shown)));
    }

    [Fact]
    public void WithoutHim_OrWithoutMotion_MarksDrawThemselves()
    {
        var marks = Asked();
        marks.Show(Box(), null, null, reduceMotion: false, 10);
        Assert.Null(marks.Drawing);
        Assert.Equal(10, marks.Marks[0].Timeline.StartsAt);
        marks.Show(Box(y: 600), null, new PointD(0, 0), reduceMotion: true, 11);
        Assert.Null(marks.Drawing);
        Assert.Equal(1, marks.Marks[1].Timeline.Frame(11).Drawn);
    }

    // When something happens.

    [Fact]
    public void NothingRuns_WhileNothingMoves()
    {
        var marks = Asked();
        Assert.Null(marks.NextChange(0));
        marks.Expects(1);
        marks.Show(Box(), null, null, reduceMotion: false, 1);
        Assert.Equal(1.2, marks.NextChange(1.2)); // drawn, or pulsing
        Assert.Null(marks.NextChange(4));         // still, and the voice goes on
        marks.AnswerEnded(5);
        Assert.Equal(12.0, marks.NextChange(5));  // seven seconds after the voice
        marks.Advance(11.9);
        Assert.True(marks.IsShowing);
        marks.Advance(12);
        Assert.False(marks.IsShowing);
        Assert.Equal(12.1, marks.NextChange(12.1)); // fading
        marks.Advance(12.3);
        Assert.Empty(marks.Marks);
        Assert.Null(marks.NextChange(12.3));
    }

    [Fact]
    public void KeptMarks_WaitForTheStudent()
    {
        var marks = Asked(MarkKeep.UntilCleared);
        marks.Show(Box(), null, null, reduceMotion: true, 1);
        Assert.Null(marks.ChipTitle); // while the voice is speaking
        marks.AnswerEnded(2);
        marks.Advance(9);
        Assert.Equal(MarkPersistence.ClearTitle, marks.ChipTitle);
        Assert.Null(marks.NextChange(9));
        var chip = Assert.IsType<RectD>(marks.ChipRect(new SizeD(60, 26)));
        Assert.False(Meet(chip, marks.Marks[0].Shape.Bounds) || Meet(chip, LabelRect(marks.Marks[0])));
        marks.Clear(20);
        marks.Advance(20);
        Assert.Empty(marks.Marks);
        Assert.Null(marks.ChipTitle);
        Assert.Null(marks.ChipRect(new SizeD(60, 26)));
    }

    [Fact]
    public void AStoppedAnswer_DrawsNothingMore()
    {
        var marks = Asked();
        marks.Expects(3);
        marks.Show(Box(), null, new PointD(0, 0), reduceMotion: false, 1);
        Assert.Equal(2, marks.MarksToCome);
        marks.AnswerStopped(1.1);
        Assert.False(marks.IsShowing);
        Assert.Null(marks.Drawing);
        // One that was on its way when Escape was pressed.
        Assert.Equal(MarkOutcome.Skipped, marks.Show(Box(y: 600), null, null, reduceMotion: false, 1.2));
        marks.Expects(3);
        Assert.Equal(0, marks.MarksToCome);
        Assert.False(marks.FollowsFrontPage);
    }

    [Fact]
    public void TalkingAgain_LeavesTheMarksForSevenSeconds()
    {
        var marks = Asked();
        marks.Show(Box(), null, new PointD(0, 0), reduceMotion: false, 1);
        marks.AnswerInterrupted(3);
        Assert.True(marks.IsShowing);
        Assert.Null(marks.Drawing);
        marks.Advance(9.9);
        Assert.True(marks.IsShowing);
        marks.Advance(10);
        Assert.False(marks.IsShowing);
    }

    [Fact]
    public void AnotherChoiceInSettings_CountsAtOnce()
    {
        var marks = Asked(MarkKeep.UntilCleared);
        marks.Show(Box(), null, null, reduceMotion: true, 1);
        marks.AnswerEnded(2);
        marks.Advance(60);
        Assert.True(marks.IsShowing);
        marks.OptionsChanged(MarkOptions.Usual, 60);
        Assert.Equal(67.0, marks.NextChange(60));
        marks.Advance(67);
        Assert.False(marks.IsShowing);
    }

    // The page underneath.

    [Fact]
    public void AnotherWindowInFront_IsAnotherPage()
    {
        var page = new MarkPage(1, new RectD(0, 0, 800, 600), [Monitor]);
        var marks = Asked(MarkKeep.UntilCleared, page);
        Assert.False(marks.FollowsFrontPage); // no marks yet, and none to come
        marks.Expects(2);
        Assert.True(marks.FollowsFrontPage && marks.FollowsPageKeys);
        marks.Show(Box(), null, null, reduceMotion: true, 1);
        marks.PageIs(page with { WindowNumber = 2 }, 2);
        Assert.Equal(MarkOutcome.Skipped, marks.Show(Box(y: 600), null, null, reduceMotion: true, 3));
        marks.AnswerEnded(4);
        Assert.Equal(MarkPersistence.LastPageTitle, marks.ChipTitle);
        marks.PageIs(page, 5);
        Assert.Equal(MarkPersistence.ClearTitle, marks.ChipTitle);
        marks.PageTurned(6);
        Assert.Equal(MarkPersistence.LastPageTitle, marks.ChipTitle);
        marks.Clear(7);
        Assert.False(marks.FollowsFrontPage || marks.FollowsPageKeys);
    }

    [Fact]
    public void TheNextQuestion_HearsOfKeptMarks()
    {
        var marks = Asked(MarkKeep.UntilCleared);
        marks.Show(Box(), null, null, reduceMotion: true, 1);
        marks.AnswerEnded(2);
        Assert.Contains("box \"loop\"", marks.QuestionAsked([Capture(Monitor)], [], null, 3));
        Assert.True(marks.IsAnswering && marks.IsShowing);
    }

    [Fact]
    public void AskedOnceMoreWithMoreMonitors_TheMarksOnThemAreNamedAfterAll()
    {
        // They leave with the question, so the second time they would be gone.
        var marks = Asked();
        marks.Show(Box(monitor: Second), null, null, reduceMotion: true, 1);
        marks.AnswerEnded(2);
        Assert.Null(marks.QuestionAsked([Capture(Monitor)], [], null, 3));
        Assert.False(marks.IsShowing);
        var note = marks.QuestionAsked([Capture(Monitor), Capture(Second)], [], null, 4, looksAgain: true);
        Assert.Contains("box \"loop\"", note);
        Assert.Contains("on screen 2", note);
        Assert.False(marks.IsShowing);
        // The next question is another one.
        Assert.Null(marks.QuestionAsked([Capture(Monitor), Capture(Second)], [], null, 5));
    }

    // Save as picture.

    [Fact]
    public void AMonitorThatIsLeftOut_KeepsItsPictureWhileMarksAreOnIt()
    {
        var marks = new MarkController(LabelRect);
        marks.OptionsChanged(new MarkOptions { Keep = MarkKeep.UntilCleared }, 0);
        marks.QuestionAsked([Capture(Monitor, 1), Capture(Second, 2)], [], null, 0);
        marks.Show(Box(monitor: Second), null, null, reduceMotion: true, 1);
        marks.AnswerEnded(2);
        marks.QuestionAsked([Capture(Monitor, 3)], [], null, 3);
        marks.Show(Box(label: "new"), null, null, reduceMotion: true, 4);
        Assert.Equal([(byte)2, (byte)3], marks.MarkedScreens().Select(screen => screen.Jpeg[0]).Order());
        marks.Clear(5);
        marks.QuestionAsked([Capture(Monitor, 4)], [], null, 6);
        marks.Show(Box(monitor: Second), null, null, reduceMotion: true, 7);
        Assert.Empty(marks.MarkedScreens()); // the older picture of the second monitor is gone
    }


    [Fact]
    public void Pictures_AreKeptOnlyWithMarksOnThem()
    {
        var marks = new MarkController(LabelRect);
        marks.QuestionAsked([Capture(Monitor, 1), Capture(Second, 2)], [], null, 0);
        Assert.False(marks.HasPicture);
        marks.Show(Box(monitor: Second), null, null, reduceMotion: true, 1);
        var saved = Assert.Single(marks.MarkedScreens());
        Assert.Equal((byte)2, Assert.Single(saved.Jpeg));
        Assert.Equal(new SizeD(1920, 1080), saved.ScreenSize);
        Assert.Single(saved.Marks);
        marks.AnswerEnded(2);
        Assert.True(marks.HasPicture);
        marks.Advance(9);
        Assert.False(marks.HasPicture);
        Assert.Empty(marks.MarkedScreens());
    }

    [Fact]
    public void Pictures_CanBeForgottenAtOnce()
    {
        // The student switched "Thambi can see my screen" off.
        var marks = Asked();
        marks.Show(Box(), null, null, reduceMotion: false, 1);
        marks.Clear(2);
        marks.ForgetPictures();
        Assert.False(marks.HasPicture);
        Assert.Empty(marks.MarkedScreens());
    }

    [Fact]
    public void AMarkOfTheLastPage_IsNotSavedOnThisOne()
    {
        var page = new MarkPage(1, new RectD(0, 0, 800, 600), [Monitor]);
        var marks = Asked(MarkKeep.UntilCleared, page);
        marks.Show(Box(), null, null, reduceMotion: true, 1);
        marks.AnswerEnded(2);
        marks.PageTurned(3);
        marks.QuestionAsked([Capture(Monitor)], [], page, 4);
        marks.Show(Box(y: 600, label: "new"), null, null, reduceMotion: true, 5);
        Assert.Equal("new", Assert.Single(Assert.Single(marks.MarkedScreens()).Marks).Mark.Label);
    }
}
