using Thambi.Core.Ai;
using Thambi.Core.Cloud;
using Thambi.Core.Marks;
using Thambi.Core.Pointing;
using Thambi.Core.Privacy;
using Thambi.Core.Sketch;

namespace Thambi.Core.Ask;

/// <summary>
/// What one question sees of the screen (CompanionManager+Screens.swift): which monitors are taken
/// (<see cref="ScreenChoice"/>), how many of today's pictures that may use, and what is said about them.
/// Pictures are only ever taken by the <see cref="IScreenCapturer"/>, which asks "Thambi can see my
/// screen" itself.
///
/// The last words of a spoken question arrive a moment after the keys are let go. The pictures are taken
/// in that moment (<see cref="LookAhead"/>), so nothing waits for them afterwards.
/// </summary>
public sealed partial class AskPipeline
{
    private EarlyLook? _early;

    /// <summary>The monitors at one moment, and what is known about each without looking at it.</summary>
    /// <param name="Facts">In the order of <paramref name="Monitors"/>.</param>
    /// <param name="Page">What is in front, for the marks: they belong to the page the question is about.</param>
    private sealed record ScreensNow(IReadOnlyList<RectD> Monitors, IReadOnlyList<ScreenChoice.Screen> Facts, MarkPage? Page)
    {
        public bool SomethingWasDrawn => Facts.Any(screen => screen.HasStudentMark);
        public RectD[] Chosen(IEnumerable<int> indexes) => indexes.Select(i => Monitors[i]).ToArray();
        public bool HasPointer(RectD monitor) => Monitors.Where((_, i) => Facts[i].HasPointer).Contains(monitor);
    }

    /// <summary>What goes along with one question.</summary>
    private sealed record ScreenLook(MarkPage? Page, int ScreenCount)
    {
        /// <summary>In the order they are sent. Pointing, marks and the student's strokes count screens in
        /// this list and in no other.</summary>
        public IReadOnlyList<ScreenCapture> Captures { get; init; } = [];
        /// <summary>Why there are none. Null also when the question has nothing to do with the screen: then
        /// nothing is missing.</summary>
        public MissingPicture? Missing { get; init; }
        /// <summary>Screens were left out, and there are pictures left today to look at them after all.</summary>
        public bool MayAskForOthers { get; init; }

        public bool LeavesScreensOut => Captures.Count > 0 && Captures.Count < ScreenCount;
        /// <summary>The pictures the answer may point and draw on: none when the AI saw none.</summary>
        public IReadOnlyList<ScreenCapture> CapturesToDrawOn => Missing is null ? Captures : [];

        /// <summary>The pictures stay on this PC after all.</summary>
        public ScreenLook Without(MissingPicture reason) => this with { Captures = [], Missing = reason, MayAskForOthers = false };
    }

    /// <summary>Pictures taken as the talk keys were let go. They are used by the answer that follows within
    /// three seconds, or dropped unread.</summary>
    private sealed class EarlyLook
    {
        private readonly CancellationTokenSource _dropped = new();
        private readonly IReadOnlyList<RectD> _monitors;
        private readonly Task<IReadOnlyList<ScreenCapture>?> _work;

        /// <param name="take">Gives null when they could not be taken: then they are taken anew when they are
        /// needed, and what went wrong shows there.</param>
        public EarlyLook(ScreensNow now, IReadOnlyList<RectD> monitors, DateTimeOffset startedAt, Func<IReadOnlyList<RectD>, CancellationToken, Task<IReadOnlyList<ScreenCapture>?>> take)
        {
            Now = now;
            StartedAt = startedAt;
            _monitors = monitors;
            // Not on the caller's thread: that is the one the keys arrive on.
            _work = Task.Run(() => take(monitors, _dropped.Token));
        }

        /// <summary>The screens as they were then: the student has just stopped pointing at something.</summary>
        public ScreensNow Now { get; }
        public DateTimeOffset StartedAt { get; }
        public CancellationToken Dropped => _dropped.Token;
        public void Drop() => _dropped.Cancel();

        /// <summary>The pictures of these monitors, in this order. Null when they have to be taken anew: one is
        /// missing, or the screen was switched off since, even for a moment.</summary>
        public async Task<IReadOnlyList<ScreenCapture>?> PicturesOfAsync(IReadOnlyList<RectD> wanted)
        {
            if (Dropped.IsCancellationRequested || wanted.Except(_monitors).Any()) return null;
            var taken = await _work.ConfigureAwait(false);
            if (taken is null || Dropped.IsCancellationRequested) return null;
            var pictures = wanted.Select(monitor => taken.FirstOrDefault(capture => capture.MonitorBounds == monitor)).OfType<ScreenCapture>().ToArray();
            return pictures.Length == wanted.Count ? pictures : null;
        }
    }

    // ---------------------------------------------------------------- ahead of the words

    /// <summary>The student let go of the talk keys. When something was heard, the pictures are taken now.</summary>
    /// <param name="heard">The words heard so far. The last ones may still be missing.</param>
    public void LookAhead(string heard)
    {
        DropEarlyLook();
        if (string.IsNullOrWhiteSpace(heard) || !MaySeeTheScreen) return;
        var now = ScreensAreNow();
        if (ScreenChoice.IsPlainlyNotAboutTheScreen(heard, now.SomethingWasDrawn)) return;
        var chosen = ScreenChoice.Choose(heard, now.Facts).Indexes;
        var monitors = now.Chosen(chosen.Take(ThambiCloud.PicturesToSend(chosen.Count, _allowance?.UploadsLeft)));
        if (monitors.Length == 0) return;
        var look = new EarlyLook(now, monitors, _clock.GetUtcNow(), TakeAheadAsync);
        lock (_gate) _early = look;
        _ = DropWhenOldAsync(look);
    }

    private async Task<IReadOnlyList<ScreenCapture>?> TakeAheadAsync(IReadOnlyList<RectD> monitors, CancellationToken dropped)
    {
        try { return await _capturer.CaptureAsync(monitors, QuestionScreenshotMaxDimension, dropped).ConfigureAwait(false); }
        catch (Exception) { return null; }
    }

    private async Task DropWhenOldAsync(EarlyLook look)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(AheadOfTime.PicturesLastSeconds), _clock, look.Dropped).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        DropEarlyLook(look);
    }

    /// <summary>The pictures taken ahead are of no use any more: nothing was said, or the screen was switched off.</summary>
    public void DropEarlyLook()
    {
        EarlyLook? look;
        lock (_gate) (look, _early) = (_early, null);
        look?.Drop();
    }

    private void DropEarlyLook(EarlyLook look)
    {
        lock (_gate)
        {
            if (_early == look) _early = null;
        }
        look.Drop();
    }

    // ---------------------------------------------------------------- for the answer

    /// <summary>False from the moment the student switches the screen off, also halfway through an answer.
    /// The capturer has the switch too and refuses on its own.</summary>
    private bool MaySeeTheScreen => _eye?.IsOpenNow() != false;

    private ScreensNow ScreensAreNow()
    {
        var (monitors, pointer) = _capturer.Places();
        var page = _overlay.PageInFront();
        var front = page is null ? null : ScreenChoice.Holding(page.WindowFrame, monitors);
        var sketches = _sketches?.Snapshot() ?? [];
        return new ScreensNow(monitors,
            monitors.Select((monitor, i) => new ScreenChoice.Screen(i == pointer, i == front, ScreenSketchRules.On(sketches, monitor, DateTimeOffset.Now).Count > 0)).ToArray(), page);
    }

    /// <summary>Takes the pictures a question needs: only of the monitors that matter, only as many as are left
    /// today, and none for a question that has nothing to do with the screen.</summary>
    private async Task<ScreenLook> LookAsync(string question, CancellationToken token)
    {
        // It stays where a switched-off screen finds and drops it until its pictures are here.
        EarlyLook? taken;
        lock (_gate) taken = _early;
        try
        {
            var early = taken is not null && AheadOfTime.ArePicturesFresh((_clock.GetUtcNow() - taken.StartedAt).TotalSeconds) ? taken : null;
            var now = early?.Now ?? ScreensAreNow();
            var look = new ScreenLook(now.Page, now.Monitors.Count);
            if (ScreenChoice.IsPlainlyNotAboutTheScreen(question, now.SomethingWasDrawn))
            {
                _log.Info("The question is not about the screen: no picture");
                return look;
            }
            var choice = ScreenChoice.Choose(question, now.Facts);
            var uploadsLeft = _allowance?.UploadsLeft;
            var plan = MissingPictures.Plan(MaySeeTheScreen, choice.Indexes.Count, uploadsLeft);
            if (plan.Missing is { } missing) return Without(look, missing);
            // Near the end of today's pictures as many are taken as are left, the monitor with the pointer first.
            look = await TakeAsync(look, now, choice.Indexes.Take(plan.PicturesToSend), early, token).ConfigureAwait(false);
            return look with { MayAskForOthers = look.Captures.Count > 0 && choice.LeavesSomeOut && (uploadsLeft is not { } left || left > plan.PicturesToSend) };
        }
        finally
        {
            if (taken is not null) DropEarlyLook(taken);
        }
    }

    /// <summary>The AI said that what the student means is on a monitor it was not shown: all of them, or as
    /// many as are left today, taken anew.</summary>
    private async Task<ScreenLook> LookAtOtherScreensAsync(ScreenLook first, CancellationToken token)
    {
        var now = ScreensAreNow();
        var look = new ScreenLook(now.Page, now.Monitors.Count);
        var shown = Enumerable.Range(0, now.Monitors.Count).Where(i => first.Captures.Any(capture => capture.MonitorBounds == now.Monitors[i])).ToHashSet();
        var plan = MissingPictures.Plan(MaySeeTheScreen, now.Monitors.Count, _allowance?.UploadsLeft);
        if (plan.Missing is { } missing) return Without(look, missing);
        return await TakeAsync(look, now, ScreenChoice.ForSecondLook(now.Facts, shown, plan.PicturesToSend), null, token).ConfigureAwait(false);
    }

    private async Task<ScreenLook> TakeAsync(ScreenLook look, ScreensNow now, IEnumerable<int> indexes, EarlyLook? early, CancellationToken token)
    {
        var monitors = now.Chosen(indexes);
        var captures = early is null ? null : await early.PicturesOfAsync(monitors).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!MaySeeTheScreen) return Without(look, MissingPicture.EyeClosed);
        if (captures is not null) _log.Info("The pictures were taken as the keys were let go");
        else
        {
            try { captures = await _capturer.CaptureAsync(monitors, QuestionScreenshotMaxDimension, token).ConfigureAwait(false); }
            catch (ScreenEyeClosedException) { return Without(look, MissingPicture.EyeClosed); } // switched off while they were being taken
        }
        token.ThrowIfCancellationRequested();
        _log.Info($"Looking at {captures.Count} of {now.Monitors.Count} screen(s)");
        // The AI is told about each by its place among those that are sent.
        return look with
        {
            Captures = captures.Select((capture, position) =>
            {
                var hasPointer = now.HasPointer(capture.MonitorBounds);
                return capture with { IsCursorScreen = hasPointer, Label = ScreenChoice.Label(position, captures.Count, hasPointer) };
            }).ToArray(),
        };
    }

    private ScreenLook Without(ScreenLook look, MissingPicture reason)
    {
        _log.Info(reason == MissingPicture.EyeClosed ? "The screen is switched off: answering from the words alone" : "Today's pictures are used up: answering from the words alone");
        return look.Without(reason);
    }

    /// <summary>The pictures as they are sent, each with what the AI is told about it. The student's strokes are
    /// drawn into their monitor's picture.</summary>
    private LabeledImage[] LabelledPictures(IReadOnlyList<ScreenCapture> captures, IReadOnlyList<StudentSketch> sketches, DateTimeOffset now) =>
        captures.Select(capture =>
        {
            var strokes = ScreenSketchRules.On(sketches, capture.MonitorBounds, now);
            var drawn = strokes.Count == 0 ? null : _stamper?.Stamp(strokes, capture.ImageData, capture.MonitorBounds);
            return new LabeledImage(drawn ?? capture.ImageData, capture.LabelForModel);
        }).ToArray();

    /// <summary>
    /// Where the busy (text-heavy) parts of a question's pictures are, so the pointing arrow and its label
    /// can sit where they hide the least. Worked out only once something is to be placed there: most
    /// answers name no place. Pointing and marks work without the maps too.
    /// </summary>
    private sealed class BusyPlaces(IReadOnlyList<ScreenCapture> captures, Func<ScreenCapture, ScreenBusynessMap?> build, CancellationToken token)
    {
        private readonly Lazy<Task<ScreenBusynessMap?[]>> _maps = new(() => Task.Run(() => captures.Select(capture =>
        {
            token.ThrowIfCancellationRequested();
            return build(capture);
        }).ToArray(), token));

        /// <summary>Begins ahead of <see cref="MapsAsync"/>, while the answer is still arriving.</summary>
        public void Prepare() => _ = _maps.Value;

        /// <summary>One for each picture, in the same order.</summary>
        public Task<ScreenBusynessMap?[]> MapsAsync() => _maps.Value;

        /// <summary>The maps when they are there already, otherwise nothing.</summary>
        public IReadOnlyList<ScreenBusynessMap?> Ready => _maps.IsValueCreated && _maps.Value is { IsCompletedSuccessfully: true } done ? done.Result : [];
    }
}
