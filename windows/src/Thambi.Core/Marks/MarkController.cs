using Thambi.Core.Design;
using Thambi.Core.Pointing;

namespace Thambi.Core.Marks;

/// <summary>A question's picture of one monitor with the marks that were drawn on it, for "Save as picture".</summary>
public sealed record MarkedScreen(byte[] Jpeg, SizeD ScreenSize, IReadOnlyList<ShownMark> Marks);

/// <summary>
/// Thambi's marks while the app runs (MarkController.swift). The rules (<see cref="MarkBoard"/>,
/// <see cref="MarkTimeline"/>) say what is on the screen and how it looks at any moment; this gives
/// them the settings and the news: a question was asked, the voice reached a mark, the window in front
/// changed, the student cleared. It also says when something has to happen next, so nothing runs
/// while nothing moves (<see cref="NextChange"/>).
///
/// Every call is told the time, in seconds on a clock that only goes forward. Not safe to use from two
/// threads: it belongs to the overlay's. The screen is never looked at from here: the only pictures
/// are the ones a question took anyway.
/// </summary>
/// <param name="labelRect">Where a mark's label stands, or an empty rectangle. Whoever paints the words measures them.</param>
public sealed class MarkController(Func<ShownMark, RectD> labelRect)
{
    private readonly MarkBoard _board = new();
    /// <summary>The marks as they were when the question was asked, for when it is asked once more with more
    /// monitors: by then some of them have been sent away.</summary>
    private MarkBoard? _boardWhenAsked;
    private readonly List<(RectD Monitor, SizeD ScreenSize, byte[] Jpeg)> _pictures = [];
    /// <summary>Marks that belong to what is in <see cref="_pictures"/>.</summary>
    private readonly HashSet<Guid> _pictured = [];
    private double? _stayIsOverAt;

    public MarkOptions Options { get; private set; } = MarkOptions.Usual;
    public IReadOnlyList<ShownMark> Marks => _board.Marks;
    public ShownMark? Newest => _board.Newest;
    /// <summary>True while there is something to clear.</summary>
    public bool IsShowing => _board.IsShowing;
    public bool IsAnswering => _board.IsAnswering;
    /// <summary>What the buddy is busy with, until he is home again.</summary>
    public MarkDrawing? Drawing { get; private set; }
    /// <summary>Marks of this answer the voice has not reached yet.</summary>
    public int MarksToCome { get; private set; }

    /// <summary>The keys that turn a slideshow's page matter: from a question until its marks have gone.</summary>
    public bool FollowsPageKeys => IsAnswering || IsShowing;
    /// <summary>The window in front matters: their places are only right on the page the question was about.</summary>
    public bool FollowsFrontPage => IsShowing || (IsAnswering && MarksToCome > 0);
    /// <summary>The words on the chip that clears the marks, or null when it is not shown.</summary>
    public string? ChipTitle => _board.ChipTitle(Options.Keep);

    // A question and its answer.

    /// <summary>A question with its pictures, before it is sent. Decides what happens to the marks that are
    /// showing, and returns the line about them for the user's message, or null.
    /// <paramref name="captures"/> are the pictures in the order they are sent. <paramref name="maps"/> belong
    /// to them, and may be empty when no marks are showing.</summary>
    /// <param name="looksAgain">The same question goes once more, with more monitors.</param>
    public string? QuestionAsked(IReadOnlyList<ScreenCapture> captures, IReadOnlyList<ScreenBusynessMap?> maps, MarkPage? page, double time, bool looksAgain = false)
    {
        _stayIsOverAt = null;
        _boardWhenAsked = looksAgain && _boardWhenAsked is not null ? _boardWhenAsked : _board.Copy();
        var asked = _boardWhenAsked.Copy();
        asked.PictureTaken(captures, maps, page, Options.Keep, time);
        var note = asked.Note(captures, Options.Keep);
        _board.PictureTaken(captures, maps, page, Options.Keep, time);
        _board.QuestionAsked(page, Options.Keep, time);
        // A monitor that was left out this time keeps its older picture while marks are on it.
        var staying = _board.Marks.Where(mark => !mark.IsLeaving).ToArray();
        bool IsTaken(RectD monitor) => captures.Any(capture => capture.MonitorBounds == monitor);
        var pictured = staying.Where(mark => IsTaken(mark.Mark.Monitor) ? !mark.IsFromLastPage : _pictured.Contains(mark.Mark.Id)).Select(mark => mark.Mark.Id).ToHashSet();
        _pictured.Clear();
        _pictured.UnionWith(pictured);
        _pictures.RemoveAll(old => IsTaken(old.Monitor) || !staying.Any(mark => mark.Mark.Monitor == old.Monitor && _pictured.Contains(mark.Mark.Id)));
        _pictures.AddRange(captures.Select(capture => (capture.MonitorBounds, capture.LogicalSize, capture.ImageData)));
        Drawing = null;
        MarksToCome = 0;
        return note;
    }

    /// <summary>The answer has this many marks.</summary>
    public void Expects(int count)
    {
        if (IsAnswering) MarksToCome = Math.Max(0, count);
    }

    /// <summary>The voice has reached a mark. <paramref name="buddy"/> is where the middle of the buddy's
    /// head is on the mark's monitor: he flies over and draws it. Null when he has something else to do;
    /// then it draws itself.</summary>
    public MarkOutcome Show(ScreenMark mark, ScreenBusynessMap? layoutMap, PointD? buddy, bool reduceMotion, double time)
    {
        // The answer was stopped while this was on its way.
        if (!IsAnswering) return MarkOutcome.Skipped;
        MarksToCome = Math.Max(0, MarksToCome - 1);
        var startsAt = time;
        if (buddy is { } spot && !reduceMotion)
            startsAt += MarkGuide.FlightDuration(MarkGuide.HoldingPen(new MarkShape(mark, Options.Style).Start).DistanceTo(spot));
        var outcome = _board.Show(mark, Options, reduceMotion, time, startsAt);
        if (outcome != MarkOutcome.Drawn) return outcome;
        _pictured.Add(mark.Id);
        if (startsAt > time)
        {
            var shape = _board.Marks[^1].Shape;
            Drawing = new MarkDrawing(mark.Id, mark.Monitor, shape, startsAt, startsAt + MarkMotion.DrawDuration(shape.Length),
                MarkGuide.RestingSpot(shape.PenTip(1), shape.Bounds, Taken(mark.Monitor), mark.ScreenSize, layoutMap));
        }
        return outcome;
    }

    /// <summary>The voice has said everything. Marks stay a little, or as long as was chosen.</summary>
    public void AnswerEnded(double time)
    {
        if (!IsAnswering) return;
        MarksToCome = 0;
        _board.AnswerEnded(time);
        LetThemStay(time);
    }

    /// <summary>Escape, or Stop.</summary>
    public void AnswerStopped(double time)
    {
        if (!IsAnswering) return;
        MarksToCome = 0;
        Drawing = null;
        _board.AnswerStopped(Options.Keep, time);
        LetThemStay(time);
    }

    /// <summary>The student began to talk, or asked something else: this answer says nothing more. Its marks
    /// stay as they would have after its last word.</summary>
    public void AnswerInterrupted(double time)
    {
        Drawing = null;
        AnswerEnded(time);
    }

    /// <summary>The student cleared the marks. An answer that goes on may still draw new ones.</summary>
    public void Clear(double time)
    {
        _stayIsOverAt = null;
        Drawing = null;
        _board.Clear(time);
    }

    /// <summary>The pictures of the question are only kept for "Save as picture".</summary>
    public void ForgetPictures()
    {
        _pictures.Clear();
        _pictured.Clear();
    }

    /// <summary>He is with the pointer again, or has something else to do.</summary>
    public void BuddyIsDone() => Drawing = null;

    // The page underneath, and the settings.

    /// <summary>What is in front now, told whenever that may have changed.</summary>
    public void PageIs(MarkPage page, double time) => _board.PageIs(page, Options.Keep, time);

    /// <summary>A slideshow took a key that turns its page.</summary>
    public void PageTurned(double time) => _board.PageTurned(Options.Keep, time);

    public void OptionsChanged(MarkOptions options, double time)
    {
        if (options == Options) return;
        Options = options;
        LetThemStay(time);
    }

    // The clock.

    /// <summary>Does what is due by now: seven seconds after the voice <see cref="MarkBoard"/> decides what
    /// goes, marks that have left are forgotten, and with the last of them the pictures.</summary>
    public void Advance(double time)
    {
        if (_stayIsOverAt <= time)
        {
            _stayIsOverAt = null;
            _board.StayIsOver(Options.Keep, time);
        }
        _board.RemoveGone(time);
        if (!IsShowing && !IsAnswering) ForgetPictures();
    }

    /// <summary>When something changes by itself: the time given while a mark is being drawn, pulses or
    /// fades, a later time while marks only stay, null when nothing will happen without news.</summary>
    public double? NextChange(double time) => !_board.IsSettled(time) ? time : _stayIsOverAt;

    private void LetThemStay(double time) =>
        _stayIsOverAt = !IsAnswering && IsShowing ? time + MarkPersistence.StayAfterSpeech.TotalSeconds : null;

    // Places.

    /// <summary>Everything the marks on a monitor take up, their labels included.</summary>
    private List<RectD> Taken(RectD monitor)
    {
        var taken = new List<RectD>();
        foreach (var shown in _board.Marks)
        {
            if (shown.IsLeaving || shown.Mark.Monitor != monitor) continue;
            taken.Add(shown.Shape.Bounds);
            if (labelRect(shown) is { IsEmpty: false } label) taken.Add(label);
        }
        return taken;
    }

    /// <summary>Where the chip goes on the newest mark's monitor. Null when nothing is showing.</summary>
    public RectD? ChipRect(SizeD size)
    {
        if (Newest is not { } newest) return null;
        var label = labelRect(newest);
        var reach = label.IsEmpty ? newest.Shape.Bounds : newest.Shape.Bounds.Union(label);
        return MarkGuide.ChipRect(size, reach, Taken(newest.Mark.Monitor), newest.Mark.ScreenSize);
    }

    // Save as picture.

    /// <summary>There are marks that belong to a picture still in memory.</summary>
    public bool HasPicture => _pictures.Count > 0 && _board.Marks.Any(IsSavable);

    /// <summary>The question's pictures with the marks on them, one for each monitor that has any.</summary>
    public IReadOnlyList<MarkedScreen> MarkedScreens() => _pictures
        .Select(picture => new MarkedScreen(picture.Jpeg, picture.ScreenSize, _board.Marks.Where(mark => IsSavable(mark) && mark.Mark.Monitor == picture.Monitor).ToArray()))
        .Where(screen => screen.Marks.Count > 0)
        .ToArray();

    private bool IsSavable(ShownMark mark) => !mark.IsLeaving && _pictured.Contains(mark.Mark.Id);
}
