using System.Globalization;
using Thambi.Core.Design;
using Thambi.Core.Pointing;
using Thambi.Core.Tags;

namespace Thambi.Core.Marks;

/// <summary>
/// Port of MarkPersistence.swift, tested with the same cases. How long marks stay on the screen, how
/// numbers are counted, which mark is shown clearly while the others go faint, when marks belong to a
/// page that is no longer there, and what the next question is told about them.
/// <see cref="MarkBoard"/> holds the marks and is changed by what happens; the overlay only draws what
/// it holds. Nothing here looks at the screen or at the clock.
/// </summary>
public static class MarkPersistence
{
    /// <summary>Kept marks never pile up beyond this. The oldest go first.</summary>
    public const int MostMarks = 20;
    /// <summary>How long marks stay after the voice stops when nothing else was chosen.</summary>
    public static readonly TimeSpan StayAfterSpeech = TimeSpan.FromSeconds(7);

    public const string ClearTitle = "Clear";
    public const string LastPageTitle = "Marks are from the last page. Clear";

    /// <summary>
    /// Two fingerprints of one place show different pages when the steps from each cell to the next one
    /// in its row changed by more than this on average (out of 255), or when the whole place became this
    /// much lighter or darker. Measured on rendered pages: compression, a blinking caret and a row
    /// lighting up under the pointer stay at 2 or below, other words and a scrolled page are nearly
    /// always above 2.5.
    /// </summary>
    public const double ChangedPattern = 2.5;
    public const double ChangedBrightness = 40;

    /// <summary>Compares two <see cref="ScreenBrightness.Fingerprint"/>s. When one is missing nothing is claimed.</summary>
    public static bool LooksDifferent(IReadOnlyList<byte> before, IReadOnlyList<byte> after)
    {
        if (before.Count == 0 || before.Count != after.Count) return false;
        double steps = 0, count = 0, overall = 0;
        for (var index = 0; index < before.Count; index++)
        {
            var change = after[index] - before[index];
            overall += change;
            if (index % ScreenBrightness.FingerprintColumns == 0) continue;
            steps += Math.Abs(change - (after[index - 1] - before[index - 1]));
            count++;
        }
        return steps > ChangedPattern * count || Math.Abs(overall / before.Count) > ChangedBrightness;
    }

    /// <summary>Keys that turn the page of a slideshow: space, page up, page down and the arrows (Windows
    /// virtual key codes 0x20, 0x21, 0x22 and 0x25 to 0x28).</summary>
    public static bool TurnsThePage(int virtualKey) => virtualKey is 0x20 or 0x21 or 0x22 or (>= 0x25 and <= 0x28);
}

/// <summary>What can be told about the page without taking a picture: which window is in front, where it
/// is, and the monitors, all in physical pixels. Thambi's own windows never count as the one in front.</summary>
/// <param name="WindowNumber">The window handle.</param>
public sealed record MarkPage(long WindowNumber, RectD WindowFrame, IReadOnlyList<RectD> Displays)
{
    public bool IsSame(MarkPage other) =>
        WindowNumber == other.WindowNumber && IsClose(WindowFrame, other.WindowFrame)
        && Displays.Count == other.Displays.Count && Displays.All(display => other.Displays.Contains(display));

    /// <summary>The window in front covers a whole monitor, as a slideshow does. Only then do the keys of
    /// <see cref="MarkPersistence.TurnsThePage"/> turn a page; anywhere else they are ordinary typing.</summary>
    public bool FillsAScreen => Displays.Any(display =>
        WindowFrame.Left <= display.Left + 2 && WindowFrame.Top <= display.Top + 2 && WindowFrame.Right >= display.Right - 2 && WindowFrame.Bottom >= display.Bottom - 2);

    private static bool IsClose(RectD one, RectD two) =>
        Math.Abs(one.Left - two.Left) <= 2 && Math.Abs(one.Top - two.Top) <= 2 && Math.Abs(one.Right - two.Right) <= 2 && Math.Abs(one.Bottom - two.Bottom) <= 2;
}

/// <summary>One mark on the screen, with everything needed to draw it at any moment. Never altered: a
/// change puts a new one on the board, so the overlay can go on drawing the one it has.</summary>
public sealed record ShownMark
{
    public required ScreenMark Mark { get; init; }
    /// <summary>Counted by the app for a number mark. Null for every other kind.</summary>
    public int? Number { get; init; }
    public required MarkShape Shape { get; init; }
    public required MarkTimeline Timeline { get; init; }
    /// <summary>The page it was drawn on is no longer there.</summary>
    public bool IsFromLastPage { get; init; }
    /// <summary>What was in front when its question was asked.</summary>
    internal MarkPage? Page { get; init; }
    internal bool PageWasTurned { get; init; }

    public bool IsLeaving => Timeline.LeavesAt is not null;
}

public enum MarkOutcome
{
    /// <summary>A new mark, now the last in <see cref="MarkBoard.Marks"/>.</summary>
    Drawn,
    /// <summary>The mark was there already. It pulses again instead.</summary>
    Pulsed,
    /// <summary>The page has changed since the question's picture, so its place would be wrong.</summary>
    Skipped,
}

/// <summary>
/// The marks on the screen. For each question, in this order: <see cref="PictureTaken"/> (is it still
/// the same page?), <see cref="Note"/> (for the question), <see cref="QuestionAsked"/>. Then
/// <see cref="Show"/> for each mark as the voice reaches it, <see cref="AnswerEnded"/> or
/// <see cref="AnswerStopped"/> however the answer ends, and <see cref="StayIsOver"/> 7 seconds after
/// the voice. Not safe to change from two threads: it belongs to whoever draws.
/// </summary>
public sealed class MarkBoard
{
    private readonly List<ShownMark> _marks = [];
    /// <summary>The mark the voice is talking about. The others are fainter until the answer ends.</summary>
    private Guid? _current;
    /// <summary>The page of the question being answered, and whether it is still there.</summary>
    private MarkPage? _page;
    private bool _pageIsThere = true;
    private bool _pageWasTurned;

    /// <summary>The board as it is now. What happens to one of the two changes nothing on the other.</summary>
    internal MarkBoard Copy()
    {
        var copy = new MarkBoard { _current = _current, _page = _page, _pageIsThere = _pageIsThere, _pageWasTurned = _pageWasTurned, NextNumber = NextNumber, IsAnswering = IsAnswering };
        copy._marks.AddRange(_marks);
        return copy;
    }

    /// <summary>Oldest first. A mark that is leaving stays in the list until it has gone.</summary>
    public IReadOnlyList<ShownMark> Marks => _marks;
    /// <summary>The number the next number mark gets.</summary>
    public int NextNumber { get; private set; } = 1;
    /// <summary>From the question until the voice stops.</summary>
    public bool IsAnswering { get; private set; }

    /// <summary>True while there is something to clear.</summary>
    public bool IsShowing => _marks.Any(mark => !mark.IsLeaving);
    /// <summary>The newest mark that is staying: the "Clear" chip goes beside it.</summary>
    public ShownMark? Newest => _marks.LastOrDefault(mark => !mark.IsLeaving);

    // An answer.

    /// <summary>A new question. Marks of earlier answers go, unless they stay until they are cleared; a
    /// spotlight always goes. Numbers start again at 1 when nothing stays. <paramref name="page"/> is what
    /// was in front for the question's picture.</summary>
    public void QuestionAsked(MarkPage? page, MarkKeep keep, double time)
    {
        Leave(time, mark => keep != MarkKeep.UntilCleared || mark.Mark.Kind == MarkKind.Spotlight);
        if (!IsShowing) NextNumber = 1;
        IsAnswering = true;
        _current = null;
        _page = page;
        _pageIsThere = true;
        _pageWasTurned = false;
        Refresh(time);
    }

    /// <summary>The voice has reached a mark. <paramref name="startingAt"/> may be a little later than
    /// <paramref name="time"/>, when the buddy first flies to where the line begins.</summary>
    public MarkOutcome Show(ScreenMark mark, MarkOptions options, bool reduceMotion, double time, double? startingAt = null)
    {
        if (!_pageIsThere || _pageWasTurned) return MarkOutcome.Skipped;
        // One pen: a line still waiting for the buddy starts now, and he goes straight on to this one.
        for (var i = 0; i < _marks.Count; i++) _marks[i] = _marks[i] with { Timeline = _marks[i].Timeline.StartingNow(time) };

        var known = _marks.FindLastIndex(shown => !shown.IsLeaving && shown.Mark.IsSamePlace(mark));
        if (known >= 0)
        {
            if (!_marks[known].IsFromLastPage)
            {
                _marks[known] = _marks[known] with { Timeline = _marks[known].Timeline.Revisited(time) };
                _current = _marks[known].Mark.Id;
                Refresh(time);
                return MarkOutcome.Pulsed;
            }
            // The same spot, but on a page that has gone: the old mark makes room for the new one.
            _marks[known] = _marks[known] with { Timeline = _marks[known].Timeline.Leaving(time) };
        }
        // Two dimmed screens on top of each other would hide everything.
        if (mark.Kind == MarkKind.Spotlight) Leave(time, shown => shown.Mark.Kind == MarkKind.Spotlight);

        var shape = new MarkShape(mark, options.Style);
        _marks.Add(new ShownMark
        {
            Mark = mark,
            Number = mark.Kind == MarkKind.Number ? NextNumber : null,
            Shape = shape,
            Timeline = new MarkTimeline(Math.Max(time, startingAt ?? time), shape.Length, options.Blinks, reduceMotion),
            Page = _page,
        });
        if (mark.Kind == MarkKind.Number) NextNumber++;
        _current = mark.Id;
        for (var tooMany = _marks.Count(shown => !shown.IsLeaving) - MarkPersistence.MostMarks; tooMany > 0; tooMany--)
        {
            var oldest = _marks.FindIndex(shown => !shown.IsLeaving);
            _marks[oldest] = _marks[oldest] with { Timeline = _marks[oldest].Timeline.Leaving(time) };
        }
        Refresh(time);
        return MarkOutcome.Drawn;
    }

    /// <summary>The voice has said everything: all marks are shown clearly again.</summary>
    public void AnswerEnded(double time)
    {
        IsAnswering = false;
        _current = null;
        Refresh(time);
    }

    /// <summary>The student stopped the answer (Escape). Marks that only stay for a few seconds go at once.
    /// The others stay, so that a second Escape can clear them.</summary>
    public void AnswerStopped(MarkKeep keep, double time)
    {
        AnswerEnded(time);
        if (keep == MarkKeep.SevenSeconds) Clear(time);
    }

    /// <summary>Seven seconds after the voice. A spotlight always goes now: the screen never stays dim.</summary>
    public void StayIsOver(MarkKeep keep, double time)
    {
        if (IsAnswering) return;
        Leave(time, mark => keep == MarkKeep.SevenSeconds || mark.Mark.Kind == MarkKind.Spotlight);
    }

    /// <summary>The student cleared the marks.</summary>
    public void Clear(double time) => Leave(time, _ => true);

    // The page underneath.

    /// <summary>What is in front now, told whenever the window in front or the monitors may have changed.
    /// Marks of another page go, or turn faint when they stay until cleared. When their own page is in
    /// front again they are clear again.</summary>
    public void PageIs(MarkPage now, MarkKeep keep, double time)
    {
        if (_page is { } page) _pageIsThere = now.IsSame(page);
        for (var i = 0; i < _marks.Count; i++)
            if (_marks[i].Page is { } own) _marks[i] = _marks[i] with { IsFromLastPage = _marks[i].PageWasTurned || !now.IsSame(own) };
        PageMayHaveChanged(keep, time);
    }

    /// <summary>A slideshow took a key that turns its page.</summary>
    public void PageTurned(MarkKeep keep, double time)
    {
        _pageWasTurned = true;
        for (var i = 0; i < _marks.Count; i++) _marks[i] = _marks[i] with { PageWasTurned = true, IsFromLastPage = true };
        PageMayHaveChanged(keep, time);
    }

    /// <summary>The next question's picture: the only time Thambi looks at the screen again. Each mark's
    /// place is compared with what was under it before, which also finds a slide turned back.
    /// <paramref name="maps"/> belong to <paramref name="captures"/>, in the same order.</summary>
    public void PictureTaken(IReadOnlyList<ScreenCapture> captures, IReadOnlyList<ScreenBusynessMap?> maps, MarkPage? page, MarkKeep keep, double time)
    {
        for (var i = 0; i < _marks.Count; i++)
        {
            var shown = _marks[i];
            var screen = ScreenOf(shown.Mark.Monitor, captures);
            if (screen < 0 || screen >= maps.Count || maps[screen]?.Brightness is not { } brightness) continue;
            var now = brightness.Fingerprint(MarkPlacing.LookedAt(shown.Mark));
            if (now.Count == 0 || now.Count != shown.Mark.Fingerprint.Count) continue;
            _marks[i] = MarkPersistence.LooksDifferent(shown.Mark.Fingerprint, now)
                ? shown with { IsFromLastPage = true }
                : shown with { IsFromLastPage = false, PageWasTurned = false, Page = page ?? shown.Page };
        }
        PageMayHaveChanged(keep, time);
    }

    private void PageMayHaveChanged(MarkKeep keep, double time)
    {
        if (keep != MarkKeep.UntilCleared) Leave(time, mark => mark.IsFromLastPage);
        Refresh(time);
    }

    // For the overlay.

    /// <summary>Forgets marks that have finished leaving.</summary>
    public void RemoveGone(double time) => _marks.RemoveAll(mark => mark.Timeline.IsGone(time));

    /// <summary>True when nothing on the board changes any more, so the drawing can stop.</summary>
    public bool IsSettled(double time) => _marks.All(mark => mark.Timeline.IsSettled(time));

    /// <summary>The words on the small chip that clears the marks, or null when it is not shown: while an
    /// answer is being spoken, and when marks go by themselves.</summary>
    public string? ChipTitle(MarkKeep keep)
    {
        if (keep == MarkKeep.SevenSeconds || IsAnswering || !IsShowing) return null;
        return _marks.All(mark => mark.IsLeaving || mark.IsFromLastPage) ? MarkPersistence.LastPageTitle : MarkPersistence.ClearTitle;
    }

    // For the next question.

    /// <summary>One line for the user's message about the marks that were showing when the question was
    /// asked, so "what about number 2?" works although they are not in the picture. Null when there are
    /// none. <paramref name="captures"/> are in the order they are sent.</summary>
    public string? Note(IReadOnlyList<ScreenCapture> captures, MarkKeep keep)
    {
        var places = new List<string>();
        foreach (var shown in _marks)
        {
            var index = ScreenOf(shown.Mark.Monitor, captures);
            if (shown.IsLeaving || index < 0) continue;
            var label = Cleaned(shown.Mark.Label);
            var name = shown.Mark.Kind.Word() + (shown.Number is { } number ? " " + number.ToString(CultureInfo.InvariantCulture) : "") + (label.Length == 0 ? "" : $" \"{label}\"");
            places.Add(shown.IsFromLastPage
                ? name + " on an earlier page"
                : name + " " + Place(shown.Mark, captures[index]) + (captures.Count > 1 ? string.Create(CultureInfo.InvariantCulture, $" on screen {index + 1}") : ""));
        }
        if (places.Count == 0) return null;
        var after = keep != MarkKeep.UntilCleared ? "they go away now, so mark a place again if you talk about it."
            : NextNumber > 1 ? string.Create(CultureInfo.InvariantCulture, $"they stay there. the next number mark will be {NextNumber}.")
            : "they stay there.";
        return $"\n\n(marks from earlier answers, on the screen when the user asked but left out of the picture: {string.Join("; ", places)}. {after})";
    }

    /// <summary>Where a mark is, in the pixels of the new picture.</summary>
    private static string Place(ScreenMark mark, ScreenCapture capture)
    {
        var size = capture.LogicalSize;
        string Pixel(double x, double y)
        {
            if (!(size.Width > 0 && size.Height > 0)) return "(0,0)";
            var column = (int)Math.Clamp(Math.Round(x / size.Width * capture.ScreenshotWidth, MidpointRounding.AwayFromZero), 0, capture.ScreenshotWidth);
            var row = (int)Math.Clamp(Math.Round(y / size.Height * capture.ScreenshotHeight, MidpointRounding.AwayFromZero), 0, capture.ScreenshotHeight);
            return string.Create(CultureInfo.InvariantCulture, $"({column},{row})");
        }
        var rect = mark.LocalRect;
        switch (mark.Kind)
        {
            case MarkKind.Number or MarkKind.Tick or MarkKind.Cross or MarkKind.Circle:
                return "at " + Pixel(rect.Center.X, rect.Center.Y);
            case MarkKind.Arrow when mark.Arrow is { } arrow:
                return "from " + Pixel(arrow.From.X, arrow.From.Y) + " to " + Pixel(arrow.To.X, arrow.To.Y);
            default:
                return "from " + Pixel(rect.Left, rect.Top) + " to " + Pixel(rect.Right, rect.Bottom);
        }
    }

    /// <summary>A label as it can stand in quotes on one line.</summary>
    private static string Cleaned(string label) =>
        TimedTags.Shortened(string.Join(' ', label.Replace("\"", "", StringComparison.Ordinal).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));

    // Small helpers.

    private static int ScreenOf(RectD monitor, IReadOnlyList<ScreenCapture> captures)
    {
        for (var i = 0; i < captures.Count; i++) if (captures[i].MonitorBounds == monitor) return i;
        return -1;
    }

    private void Leave(double time, Func<ShownMark, bool> isLeaving)
    {
        for (var i = 0; i < _marks.Count; i++)
            if (isLeaving(_marks[i])) _marks[i] = _marks[i] with { Timeline = _marks[i].Timeline.Leaving(time) };
    }

    /// <summary>How strongly each mark is shown now.</summary>
    private void Refresh(double time)
    {
        for (var i = 0; i < _marks.Count; i++)
        {
            var mark = _marks[i];
            if (mark.IsLeaving) continue;
            var level = mark.IsFromLastPage ? MarkMotion.LastPageOpacity
                : _current is null || _current == mark.Mark.Id ? 1 : MarkMotion.QuietOpacity;
            _marks[i] = mark with { Timeline = mark.Timeline.Emphasised(level, time) };
        }
    }
}
