using System.Text.RegularExpressions;
using Thambi.Core.Design;
using Thambi.Core.Marks;
using Thambi.Core.Pointing;
using Thambi.Core.Tags;
using Xunit;

namespace Thambi.Core.Tests;

/// <summary>
/// Marks over the screen, checked by hand: the same checks as Tests/marks/main.swift, next to the
/// shared table (<see cref="MarkTableTests"/>).
/// </summary>
public class MarkTests
{
    private static readonly SizeD Screen = new(1440, 900);

    private static ScreenMark Mark(MarkKind kind, double x, double y, double width = 0, double height = 0, string label = "") =>
        new(0, kind, new RectD(x, y, width, height), label) { Monitor = new RectD(0, 0, 1440, 900), ScreenSize = Screen };

    // The instructions, the same bytes on both platforms.

    /// <summary>The words between a constant's triple quotes in SpeechTimedTags.swift, without its indentation.</summary>
    private static string? SwiftText(string name, string source)
    {
        var match = Regex.Match(source, $"static let {name} = \"\"\"\n(.*?)\n( *)\"\"\"", RegexOptions.Singleline);
        if (!match.Success) return null;
        var indent = match.Groups[2].Length;
        return string.Join('\n', match.Groups[1].Value.Split('\n').Select(line => line.Length <= indent ? "" : line[indent..]));
    }

    [Fact]
    public void Instructions_AreTheSameBytesAsOnTheMac()
    {
        // One different character would make two caches of the long instructions.
        if (MarkRepository.Text("leanring-buddy", "SpeechTimedTags.swift") is not { } source) return;
        Assert.Equal(SwiftText("markPromptSection", source), TimedTags.MarkPromptSection);
        Assert.Equal(SwiftText("markRequestSection", source), TimedTags.MarkRequestSection);
        Assert.Equal(SwiftText("preferMarksNote", source), TimedTags.PreferMarksNote);
    }

    [Fact]
    public void Instructions_AreShortAndNameEveryKind()
    {
        var all = TimedTags.MarkPromptSection + "\n\n" + TimedTags.MarkRequestSection;
        Assert.DoesNotContain('\r', all);
        Assert.InRange(all.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length, 100, 259);
        foreach (var kind in Enum.GetValues<MarkKind>()) Assert.Contains($"[MARK:{kind.Word()}:", TimedTags.MarkPromptSection);
        Assert.StartsWith("\n\nmarking the screen:", TimedTags.MarkPromptSection);
        Assert.StartsWith("\n\n(when you show something", TimedTags.PreferMarksNote);
    }

    [Fact]
    public void Labels_AreCutBetweenCharacters()
    {
        Assert.Equal("loop body", TimedTags.Shortened("loop body"));
        Assert.Equal(new string('a', 40), TimedTags.Shortened(new string('a', 60)));
        var faces = string.Concat(Enumerable.Repeat("\U0001F600", 50));
        Assert.Equal(string.Concat(Enumerable.Repeat("\U0001F600", 40)), TimedTags.Shortened(faces));
    }

    // Colours.

    [Fact]
    public void Yellow_IsTheHighlightColour()
    {
        Assert.Equal(new MarkColorPair("#F5B800", "#FFD60A"), MarkPalette.Yellow);
        Assert.Equal("#1A1400", MarkPalette.Edge);
        Assert.Equal("#F26B1D", DesignTokens.PenOrange);
        Assert.Equal(MarkColor.Yellow, MarkOptions.Usual.Color);
        Assert.Equal(21, MarkPalette.Contrast("#000000", "#FFFFFF"), 4);
        Assert.Equal(4.4781, MarkPalette.Contrast("#777777", "#FFFFFF"), 3);
    }

    public static TheoryData<string, string, string> Pairs()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var color in Enum.GetValues<MarkColor>()) data.Add(color.Title(), MarkPalette.Pair(color).OnLight, MarkPalette.Pair(color).OnDark);
        data.Add("tick", MarkPalette.Tick.OnLight, MarkPalette.Tick.OnDark);
        data.Add("cross", MarkPalette.Cross.OnLight, MarkPalette.Cross.OnDark);
        return data;
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Colours_ShowOnEveryPage(string name, string onLight, string onDark)
    {
        var pair = new MarkColorPair(onLight, onDark);
        Assert.True(MarkPalette.Contrast(MarkPalette.Edge, onLight) >= 4.5 && MarkPalette.Contrast(MarkPalette.Edge, onDark) >= 4.5, $"words on {name}");
        Assert.True(MarkPalette.Luminance(onDark) > MarkPalette.Luminance(onLight), $"{name} is brighter on dark places");
        for (var grey = 0; grey <= 255; grey++)
        {
            // A line shows when it, or the edge beside it, stands out from the page, or the two from each other.
            var page = MarkPalette.Hex(grey, grey, grey);
            var line = pair.Value(MarkPalette.IsLight(grey / 255.0));
            var edge = MarkPalette.Mixed(page, MarkPalette.Edge, MarkPalette.EdgeOpacity);
            var best = Math.Max(MarkPalette.Contrast(line, page), Math.Max(MarkPalette.Contrast(edge, page), MarkPalette.Contrast(line, edge)));
            Assert.True(best >= 3, $"{name} on {page}: {best}");
        }
    }

    [Fact]
    public void Words_UnderABandCanStillBeRead()
    {
        foreach (var color in Enum.GetValues<MarkColor>())
        {
            var options = new MarkOptions { Color = color };
            MarkInk light = MarkPalette.Ink(MarkKind.Highlight, options, isOnLight: true), dark = MarkPalette.Ink(MarkKind.Highlight, options, isOnLight: false);
            Assert.True(MarkPalette.Contrast(MarkPalette.Mixed("#000000", light.Color, light.FillOpacity), MarkPalette.Mixed("#FFFFFF", light.Color, light.FillOpacity)) >= 4.5, $"{color} on light");
            Assert.True(MarkPalette.Contrast(MarkPalette.Mixed("#FFFFFF", dark.Color, dark.FillOpacity), MarkPalette.Mixed("#000000", dark.Color, dark.FillOpacity)) >= 4.5, $"{color} on dark");
        }
    }

    [Fact]
    public void Ink_FollowsTheChoicesAndHighContrast()
    {
        Assert.True(MarkPalette.IsLight(null) && MarkPalette.IsLight(0.95) && !MarkPalette.IsLight(0.5));
        var plain = MarkPalette.Ink(MarkKind.Box, MarkOptions.Usual, isOnLight: true);
        var strong = MarkPalette.Ink(MarkKind.Box, MarkOptions.Usual, isOnLight: true, increaseContrast: true);
        Assert.Equal((4.0, 7.0, 0.65), (plain.LineWidth, plain.EdgeWidth, plain.EdgeOpacity));
        Assert.Equal((6.0, 10.5, 1.0), (strong.LineWidth, strong.EdgeWidth, strong.EdgeOpacity));
        Assert.Equal(MarkPalette.Tick.OnLight, MarkPalette.Ink(MarkKind.Tick, new MarkOptions { Color = MarkColor.Pink }, isOnLight: true).Color);
        Assert.Equal((0.0, 0.0, 0.0), MarkPalette.Rgb("not a colour"));
    }

    [Fact]
    public void Choices_AreSavedAsWords()
    {
        Assert.Equal("untilNextQuestion", MarkChoices.Word(MarkKeep.UntilNextQuestion));
        Assert.Equal(MarkStyle.HandDrawn, MarkChoices.Read("handDrawn", MarkStyle.Clean));
        Assert.Equal(MarkLine.Normal, MarkChoices.Read("from a newer version", MarkLine.Normal));
        Assert.Equal(MarkColor.Yellow, MarkChoices.Read(null, MarkColor.Yellow));
        Assert.Equal(new MarkOptions { Line = MarkLine.Normal, Blinks = true }, MarkOptions.Usual);
    }

    // Movement and shapes.

    [Fact]
    public void ReduceMotion_ShowsTheFinishedShapeAtOnce()
    {
        var calm = new MarkTimeline(10, 700, reduceMotion: true);
        Assert.Equal(new MarkFrame { LineScale = 1.25 }, calm.Frame(10));
        Assert.True(calm.IsSettled(10));
        Assert.Equal(calm, calm.Revisited(12));
        Assert.True(calm.Leaving(12).IsGone(12));
        Assert.Equal(MarkFrame.Still, new MarkTimeline(10, 700).Frame(11.7));
    }

    [Fact]
    public void Pulses_NeverJumpAndNeverFlashFast()
    {
        Assert.True(MarkMotion.PulseDuration >= 1.0 / 3);
        var again = new MarkTimeline(10, 700).Revisited(11);
        for (var i = 0; i < 400; i++)
            Assert.True(Math.Abs(again.Frame(10 + (i + 1) / 100.0).LineScale - again.Frame(10 + i / 100.0).LineScale) < 0.05, $"the line jumps at {i}");
    }

    [Fact]
    public void Shapes_ByHandStayCloseToTheExactOnes()
    {
        ScreenMark[] marks =
        [
            Mark(MarkKind.Box, 100, 100, 300, 80), Mark(MarkKind.Underline, 100, 200, 240), Mark(MarkKind.Circle, 200, 200, 60, 60), Mark(MarkKind.Highlight, 100, 300, 260, 22),
            Mark(MarkKind.Arrow, 100, 100, 300, 200) with { Arrow = new MarkArrow(new PointD(100, 100), new PointD(400, 300), 0.1) },
            Mark(MarkKind.Number, 400, 300), Mark(MarkKind.Bracket, 100, 200, 300, 90), Mark(MarkKind.Spotlight, 500, 300, 300, 200), Mark(MarkKind.Tick, 700, 500), Mark(MarkKind.Cross, 700, 500),
        ];
        Assert.Equal(Enum.GetValues<MarkKind>(), marks.Select(mark => mark.Kind).Order());
        foreach (var mark in marks)
        {
            MarkShape exact = new(mark), byHand = new(mark, MarkStyle.HandDrawn), again = new(mark, MarkStyle.HandDrawn);
            Assert.Equal(byHand.Strokes.SelectMany(stroke => stroke), again.Strokes.SelectMany(stroke => stroke));
            Assert.All(byHand.Strokes.SelectMany(stroke => stroke), point => Assert.True(Away(point, exact.Strokes) <= 1.55, $"{mark.Kind} strays at {point}"));
            var half = exact.Drawn(0.5).Sum(stroke => MarkShape.LengthOf(stroke));
            Assert.Equal(exact.Length / 2, half, 6);
        }
    }

    /// <summary>How far a point is from the nearest part of some lines.</summary>
    private static double Away(PointD point, IReadOnlyList<IReadOnlyList<PointD>> lines)
    {
        var nearest = double.PositiveInfinity;
        foreach (var line in lines)
        {
            for (var i = 1; i < line.Count; i++)
            {
                PointD a = line[i - 1], way = line[i] - a, there = point - a;
                var squared = way.X * way.X + way.Y * way.Y;
                var part = squared > 0 ? Math.Clamp((there.X * way.X + there.Y * way.Y) / squared, 0, 1) : 0;
                nearest = Math.Min(nearest, point.DistanceTo(a + way * part));
            }
        }
        return nearest;
    }

    [Fact]
    public void Labels_AreBesideTheMarkAndOnTheScreen()
    {
        var size = new SizeD(96, 21);
        foreach (var kind in Enum.GetValues<MarkKind>().Where(kind => kind != MarkKind.Arrow))
        {
            var isSpot = kind is MarkKind.Number or MarkKind.Tick or MarkKind.Cross;
            for (var x = 0; x <= 1400; x += 100)
            {
                for (var y = 0; y <= 880; y += 80)
                {
                    for (var place = 0; place < 4; place++)
                    {
                        var shape = new MarkShape(Mark(kind, x, y, isSpot ? 0 : 120, isSpot || kind == MarkKind.Underline ? 0 : 40) with { LabelPlace = place });
                        var label = shape.LabelRect(size, Screen);
                        Assert.True(label.Left >= 3 && label.Top >= 3 && label.Right <= 1437 && label.Bottom <= 897, $"{kind} at {x},{y}: the label leaves the screen");
                        Assert.True(label.Intersect(shape.Bounds.Inflate(-1)).IsEmpty, $"{kind} at {x},{y}: the label covers the mark");
                    }
                }
            }
        }
    }

    // How long marks stay.

    [Fact]
    public void Board_KeepsAtMostTwentyAndCountsOn()
    {
        var board = new MarkBoard();
        board.QuestionAsked(null, MarkKeep.UntilCleared, 0);
        for (var i = 0; i < 25; i++) board.Show(Mark(MarkKind.Number, 100, 20 + i * 30), MarkOptions.Usual, reduceMotion: true, i);
        Assert.Equal(20, board.Marks.Count(mark => !mark.IsLeaving));
        Assert.Equal(6, board.Marks.First(mark => !mark.IsLeaving).Number);
        Assert.Equal(25, board.Newest!.Number);
        board.Clear(31);
        Assert.False(board.IsShowing);
        board.QuestionAsked(null, MarkKeep.UntilCleared, 32);
        board.Show(Mark(MarkKind.Number, 100, 50), MarkOptions.Usual, reduceMotion: true, 33);
        Assert.Equal(1, board.Newest!.Number);
    }

    [Fact]
    public void Slides_AreTurnedOnlyInASlideshow()
    {
        foreach (var key in new[] { 0x20, 0x21, 0x22, 0x25, 0x26, 0x27, 0x28 }) Assert.True(MarkPersistence.TurnsThePage(key));
        foreach (var key in new[] { 0x1B, 0x23, 0x24, 0x29, 0x41 }) Assert.False(MarkPersistence.TurnsThePage(key));
        var monitor = new RectD(0, 0, 2560, 1440);
        Assert.True(new MarkPage(1, monitor, [monitor]).FillsAScreen);
        Assert.False(new MarkPage(1, new RectD(0, 40, 2560, 1400), [monitor]).FillsAScreen);
    }

    [Fact]
    public void Tints_AreTheSamePage_OtherWordsAreNot()
    {
        var flat = Enumerable.Repeat((byte)200, 128).ToArray();
        Assert.False(MarkPersistence.LooksDifferent(flat, flat.Select(cell => (byte)(cell + 30)).ToArray()));
        Assert.True(MarkPersistence.LooksDifferent(flat, flat.Select((cell, i) => (byte)(i % 2 == 0 ? cell : 190)).ToArray()));
        Assert.True(MarkPersistence.LooksDifferent(flat, flat.Select(cell => (byte)(cell - 60)).ToArray()));
        Assert.False(MarkPersistence.LooksDifferent([], flat));
        Assert.Null(ScreenBrightness.FromCells([1, 2, 3], 2, 2, Screen));
    }
}
