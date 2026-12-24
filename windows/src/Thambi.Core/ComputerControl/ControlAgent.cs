using System.Text.Json;
using Thambi.Core.Pointing;
using Thambi.Core.Privacy;

namespace Thambi.Core.ComputerControl;

/// <summary>
/// Runs one task: look at the screen, ask the model for ONE action, show it, wait for Enter, do it,
/// look again (ComputerControlAgent.swift). It obeys <see cref="ControlRules"/>.
/// Enter approves the step on the card, Escape stops the whole task at any moment.
/// While the student has switched off "Thambi can see my screen" no task starts.
/// </summary>
public sealed class ControlAgent
{
    private readonly IControlDevice _device;
    private readonly IThambiLog _log;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly IScreenEye? _eye;
    private readonly object _gate = new();
    private CancellationTokenSource? _running;
    private TaskCompletionSource<bool>? _approval;
    private ControlPhase _phase = new ControlPhase.Idle();

    private readonly List<string> _history = [];
    private readonly HashSet<string> _approvedHosts = [];
    private readonly List<string> _stepLog = [];
    private bool _hasApprovedThisTask;
    private string? _lastSignature;
    private int _repeatCount;
    private double _spentRupees;

    public ControlAgent(IControlDevice device, IThambiLog? log = null, Func<TimeSpan, CancellationToken, Task>? delay = null, IScreenEye? eye = null)
    {
        _eye = eye;
        _device = device;
        _log = log ?? NullLog.Instance;
        _delay = delay ?? Task.Delay;
    }

    public event Action<ControlPhase>? PhaseChanged;
    /// <summary>The spot a click or scroll would land on, before anything is checked or done, so the card can move out of the way.</summary>
    public event Action<PointD>? TargetChosen;
    /// <summary>A click is about to happen here: the buddy flies over.</summary>
    public event Action<PointD, string, ScreenCapture>? Aiming;

    public ControlPhase Phase { get { lock (_gate) return _phase; } }
    public bool IsRunning { get { lock (_gate) return _running is not null; } }
    public string TaskText { get; private set; } = "";
    public int MaximumSteps { get; private set; } = ControlRules.MaximumSteps;
    /// <summary>What happened, kinds of action only, never what was typed.</summary>
    public IReadOnlyList<string> StepLog => _stepLog;

    /// <summary>Enter, or the Allow button. True when it approved a step (so the key is kept from the app in front).</summary>
    public bool Approve() => Resolve(true);

    /// <summary>Escape, or Stop. True when a task was running.</summary>
    public bool Stop()
    {
        CancellationTokenSource? running;
        lock (_gate) running = _running;
        if (running is null) return false;
        try { running.Cancel(); } catch (ObjectDisposedException) { return false; }
        Resolve(false);
        return true;
    }

    private bool Resolve(bool isApproved)
    {
        lock (_gate)
        {
            if (_approval is not { } approval) return false;
            _approval = null;
            return approval.TrySetResult(isApproved);
        }
    }

    public async Task<ControlOutcome> RunAsync(string task, ControlApprovalMode mode, bool isLongTask, ControlDecider decide, CancellationToken cancellationToken = default)
    {
        CancellationTokenSource cancellation;
        lock (_gate)
        {
            if (_running is not null) return new ControlOutcome.CouldNot("i'm still busy with the last thing.");
            _running = cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        }
        TaskText = task;
        _history.Clear();
        _approvedHosts.Clear();
        _stepLog.Clear();
        _hasApprovedThisTask = false;
        _lastSignature = null;
        _repeatCount = 0;
        _spentRupees = 0;

        ControlOutcome outcome;
        try
        {
            outcome = await StepsAsync(task, mode, isLongTask, decide, cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            outcome = new ControlOutcome.Stopped();
        }
        catch (Exception error)
        {
            _log.Warn($"Control failed: {error.GetType().Name}");
            outcome = new ControlOutcome.CouldNot("something went wrong, so i stopped.");
        }
        finally
        {
            lock (_gate) { _running = null; _approval = null; }
            cancellation.Dispose();
        }
        Show(outcome switch
        {
            ControlOutcome.Finished done => new ControlPhase.Finished(done.Say.Length == 0 ? "Done." : done.Say, true),
            ControlOutcome.CouldNot could => new ControlPhase.Finished(could.Say.Length == 0 ? "Couldn't finish that." : could.Say, false),
            ControlOutcome.Stopped => new ControlPhase.Finished("Stopped.", false),
            _ => new ControlPhase.Idle(),
        });
        _log.Info($"Control: task ended ({_stepLog.Count} step(s))");
        return outcome;
    }

    private void Show(ControlPhase phase)
    {
        lock (_gate) _phase = phase;
        PhaseChanged?.Invoke(phase);
    }

    private async Task<ControlOutcome> StepsAsync(string task, ControlApprovalMode mode, bool isLongTask, ControlDecider decide, CancellationToken token)
    {
        var maximumSteps = MaximumSteps = isLongTask ? ControlRules.MaximumLongSteps : ControlRules.MaximumSteps;
        var maximumRupees = isLongTask ? ControlRules.MaximumLongTaskRupees : ControlRules.MaximumTaskRupees;
        // Every step starts with a look at the screen, so nothing starts while it is switched off.
        if (_eye?.IsOpenNow() == false) return new ControlOutcome.CouldNot(ScreenEye.CannotOperateLine);
        Show(new ControlPhase.Looking(1));
        await _device.HandKeyboardBackAsync(token).ConfigureAwait(false);

        RectD? monitor = null;
        var unreadable = 0;
        var lastNote = "";
        for (var step = 1; step <= maximumSteps; step++)
        {
            token.ThrowIfCancellationRequested();
            if (_spentRupees >= maximumRupees) return new ControlOutcome.CouldNot("that reached its cost limit, so i stopped. have a look and tell me what's left.");
            Show(new ControlPhase.Looking(step));

            // 1. Look. The whole task stays on the monitor it started on.
            IReadOnlyList<ScreenCapture> captures;
            try { captures = await _device.CaptureAsync(token).ConfigureAwait(false); }
            catch (ScreenEyeClosedException) { return new ControlOutcome.CouldNot(ScreenEye.CannotOperateLine); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _log.Warn($"Control could not see the screen: {error.GetType().Name}");
                return new ControlOutcome.CouldNot("i couldn't see the screen.");
            }
            var capture = captures.FirstOrDefault(c => c.MonitorBounds == monitor) ?? captures.FirstOrDefault(c => c.IsCursorScreen) ?? captures.FirstOrDefault();
            if (capture is null) return new ControlOutcome.CouldNot("i couldn't see the screen.");
            monitor = capture.MonitorBounds;

            // 2. Ask for one action.
            var front = _device.FrontApp;
            string reply;
            if (step == 1 && ControlRules.AppNameToOpenDirectly(task) is { } name && _device.FindApp(name) is { } direct)
            {
                // "open calculator" needs no AI: the words already say everything.
                reply = JsonSerializer.Serialize(new { action = "open_app", app = direct.Name, why = "you asked for it", finish = $"{direct.Name.ToLowerInvariant()} is open." });
                _log.Info("Control: opened directly, no AI call");
            }
            else
            {
                var page = front is not null && ControlRules.IsBrowser(front.Process) ? ControlRules.Host(_device.WebAddress(front)) : null;
                var prompt = ControlRules.UserPrompt(task, _history, front?.Name, step, lastNote, ControlRules.ControlsLine(NamedControls(front, capture)), page, maximumSteps);
                try
                {
                    var answer = await decide(capture, prompt, front, token).ConfigureAwait(false);
                    reply = answer.Text;
                    _spentRupees += answer.Rupees;
                }
                catch (Exception error) when (error is not OperationCanceledException || !token.IsCancellationRequested)
                {
                    _log.Warn($"Control request failed: {error.GetType().Name}");
                    return new ControlOutcome.CouldNot("i couldn't reach the ai just now, try again in a moment.");
                }
            }
            token.ThrowIfCancellationRequested();

            if (ControlReply.Parse(reply) is not { } decision)
            {
                if (++unreadable >= 2) return new ControlOutcome.CouldNot("i got confused working that out, sorry.");
                _history.Add($"step {step}: your reply was not one valid json action -> nothing was done");
                continue;
            }
            if (decision.Note.Length > 0) lastNote = decision.Note;

            // 3. Finished, or not a task at all?
            switch (decision.Action)
            {
                case ControlAction.Done done:
                    _stepLog.Add("done");
                    return new ControlOutcome.Finished(done.Say);
                case ControlAction.Cannot cannot:
                    _stepLog.Add("cannot");
                    return new ControlOutcome.CouldNot(cannot.Say);
                case ControlAction.NotATask:
                    // Only believable before anything has been done.
                    return _history.Count == 0 ? new ControlOutcome.NotATask() : new ControlOutcome.Finished("");
            }

            // 4. Check it, ask if needed, do it. Then any certain follow-ups, without looking again.
            List<ControlAction> actions = [decision.Action, .. ControlReply.FollowUps(reply)];
            var everyActionWorked = true;
            var historyBefore = _history.Count;
            for (var i = 0; i < actions.Count; i++)
            {
                var (result, end) = await CarryOutAsync(actions[i], i == 0 ? decision.Why : "", step, capture, i == 0 ? front : _device.FrontApp, mode, isFollowUp: i > 0, token).ConfigureAwait(false);
                if (end is not null) return end;
                if (result == StepResult.LookAgain) { everyActionWorked = false; break; }
            }
            // The model writes its note before its actions run, so say plainly what ran since:
            // otherwise it reads "left: click 7" next time and presses 7 again.
            var carriedOut = _history.Skip(historyBefore).Select(line => line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..]).ToList();
            if (carriedOut.Count > 0) lastNote += " || since you wrote that note, these have ALREADY been carried out, do not repeat them: " + string.Join("; ", carriedOut);

            // Sure-thing tasks end here, without paying for a second look at the screen.
            if (everyActionWorked && decision.Finish.Length > 0 && !ControlRules.TaskNeedsResultRead(task) && !actions.Any(a => a.NeedsALookAfter))
            {
                _stepLog.Add("done (no second look)");
                return new ControlOutcome.Finished(decision.Finish);
            }
        }
        return new ControlOutcome.CouldNot("i ran out of steps before finishing, have a look and tell me what's left.");
    }

    private enum StepResult { CarryOn, LookAgain }

    private sealed class Resolved
    {
        public ControlTarget Target { get; set; } = new();
        public PointD? Point { get; set; }
        public InstalledApp? App { get; set; }
        public ControlApp? Owner { get; set; }
    }

    /// <summary>One action: where it lands, whether it is allowed, the student's go-ahead if needed, then the act itself.</summary>
    private async Task<(StepResult, ControlOutcome?)> CarryOutAsync(
        ControlAction action, string why, int step, ScreenCapture capture, ControlApp? front, ControlApprovalMode mode, bool isFollowUp, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var resolved = Resolve(action, capture, front);
        if (action is ControlAction.Click aimed) SnapToNamedControl(resolved, aimed.Target);
        if (resolved.Point is { } spot)
        {
            TargetChosen?.Invoke(spot);
            // The screenshot leaves Thambi's own windows out, so the model can aim at something that
            // is really underneath one of them. Never click through to it blindly.
            if (_device.IsCoveredByOwnWindow(spot)) resolved.Target = resolved.Target with { IsOwnApp = true };
        }
        // A click made without a fresh look must land on exactly the control that was named.
        if (isFollowUp && action is ControlAction.Click follow && !string.Equals(resolved.Target.ElementLabel, ControlReply.ControlName(follow.Target), StringComparison.OrdinalIgnoreCase))
            return (StepResult.LookAgain, null);

        if (ControlRules.BlockReason(action, resolved.Target) is { } reason)
        {
            _stepLog.Add("blocked: " + ControlRules.LogName(action));
            _log.Info($"Control step {step}: blocked ({ControlRules.LogName(action)})");
            return (StepResult.LookAgain, new ControlOutcome.CouldNot(reason));
        }

        // Web pages: some are never touched, and each site needs one yes.
        var isOnWebPage = action is not ControlAction.OpenApp && !action.IsFinal && ControlRules.IsBrowser(resolved.Target.Process);
        string? host = null;
        if (isOnWebPage)
        {
            var address = (resolved.Owner ?? front) is { } browser ? _device.WebAddress(browser) : null;
            host = ControlRules.Host(address);
            if (ControlRules.BlockedPageReason(address) is { } pageReason)
            {
                _stepLog.Add("blocked page");
                _log.Info($"Control step {step}: blocked web page");
                return (StepResult.LookAgain, new ControlOutcome.CouldNot(pageReason));
            }
        }
        if (action is ControlAction.Click && resolved.Point is null)
        {
            _history.Add($"step {step}: the coordinates were outside the screenshot -> nothing was done");
            return (StepResult.LookAgain, null);
        }

        // The same action three times in a row means it is not working.
        var description = ControlRules.Describe(action, resolved.Target);
        var signature = description + (resolved.Point is { } at ? $" @{(int)(at.X / 8)},{(int)(at.Y / 8)}" : "");
        _repeatCount = signature == _lastSignature ? _repeatCount + 1 : 0;
        _lastSignature = signature;
        if (_repeatCount >= 2) return (StepResult.LookAgain, new ControlOutcome.CouldNot("i kept trying the same thing and it isn't working, have a look."));

        if (action is ControlAction.Click && resolved.Point is { } point) Aiming?.Invoke(point, resolved.Target.ElementLabel ?? "", capture);

        // Ask first.
        if (ControlRules.NeedsApproval(mode, _hasApprovedThisTask, action, resolved.Target)
            || (isOnWebPage && ControlRules.NeedsWebApproval(mode, host, _approvedHosts, action)))
        {
            if (!await WaitForApprovalAsync(new ControlPhase.WaitingForApproval(step, description, why, ControlRules.IsRisky(action, resolved.Target)), token).ConfigureAwait(false))
                return (StepResult.LookAgain, new ControlOutcome.Stopped());
            token.ThrowIfCancellationRequested();
            _hasApprovedThisTask = true;
            if (host is not null) _approvedHosts.Add(host);
        }

        // What was approved must still be what is there: a window may have appeared meanwhile.
        if (!IsStillTheSame(action, resolved, capture))
        {
            _history.Add($"step {step}: the window changed before that step -> nothing was done");
            return (StepResult.LookAgain, null);
        }

        Show(new ControlPhase.Acting(step, description));
        var (result, worked) = await PerformAsync(action, resolved, token).ConfigureAwait(false);
        _stepLog.Add($"{ControlRules.LogName(action)}: {(worked ? "ok" : "failed")}");
        _log.Info($"Control step {step}: {ControlRules.LogName(action)} {(worked ? "ok" : "failed")}");
        _history.Add(ControlRules.HistoryLine(step, action, resolved.Target, result));
        return (worked ? StepResult.CarryOn : StepResult.LookAgain, null);
    }

    private bool IsStillTheSame(ControlAction action, Resolved resolved, ScreenCapture capture)
    {
        switch (action)
        {
            case ControlAction.Type or ControlAction.Key:
                var now = Resolve(action, capture, _device.FrontApp).Target;
                return now.Process == resolved.Target.Process && now.AppName == resolved.Target.AppName && !now.IsSecureField && !now.IsOwnApp;
            case ControlAction.Click or ControlAction.Scroll when resolved.Point is { } point:
                return _device.AppAt(point)?.Process == resolved.Target.Process && !_device.IsCoveredByOwnWindow(point);
            default:
                return true;
        }
    }

    private async Task<bool> WaitForApprovalAsync(ControlPhase phase, CancellationToken token)
    {
        var approval = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate) _approval = approval;
        Show(phase);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        var expired = _delay(ControlRules.ApprovalTimeout, timeout.Token);
        var first = await Task.WhenAny(approval.Task, expired).ConfigureAwait(false);
        lock (_gate) if (_approval == approval) _approval = null;
        if (first != approval.Task && !approval.Task.IsCompletedSuccessfully)
        {
            token.ThrowIfCancellationRequested();
            return false;
        }
        await timeout.CancelAsync().ConfigureAwait(false);
        return await approval.Task.ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- where it lands

    private Resolved Resolve(ControlAction action, ScreenCapture capture, ControlApp? front)
    {
        var resolved = new Resolved();
        void Use(ControlApp? app)
        {
            resolved.Owner = app;
            resolved.Target = resolved.Target with { AppName = app?.Name, Process = app?.Process, IsOwnApp = app?.IsOwn ?? false, IsElevated = app?.IsElevated ?? false };
        }
        void UsePoint(int x, int y)
        {
            if (ScreenPoint(x, y, capture) is not { } point) return;
            resolved.Point = point;
            if (_device.AppAt(point) is { } owner)
            {
                Use(owner);
                var element = _device.ElementAt(point);
                resolved.Target = resolved.Target with { ElementRole = element.Role, ElementLabel = element.Label, IsSecureField = element.IsSecure };
            }
            else Use(front);
        }
        switch (action)
        {
            case ControlAction.Click click:
                UsePoint(click.X, click.Y);
                break;
            case ControlAction.Scroll scroll:
                if (scroll.X >= 0 && scroll.Y >= 0) UsePoint(scroll.X, scroll.Y);
                if (resolved.Point is null) UsePoint(capture.ScreenshotWidth / 2, capture.ScreenshotHeight / 2);
                break;
            case ControlAction.Type or ControlAction.Key:
                Use(front);
                resolved.Target = resolved.Target with { IsSecureField = _device.IsPasswordFocused };
                break;
            case ControlAction.OpenApp open:
                resolved.App = _device.FindApp(open.Name);
                resolved.Target = resolved.Target with { AppName = resolved.App?.Name ?? open.Name, Process = resolved.App?.Process };
                break;
        }
        return resolved;
    }

    /// <summary>Screenshot pixels to screen pixels. Null when the spot is outside the picture.</summary>
    public static PointD? ScreenPoint(int x, int y, ScreenCapture capture)
    {
        if (x < 0 || y < 0 || capture.ScreenshotWidth <= 0 || capture.ScreenshotHeight <= 0 || x > capture.ScreenshotWidth || y > capture.ScreenshotHeight) return null;
        // The very last pixel of a monitor belongs to it; one more would be the next monitor.
        return new PointD(
            capture.MonitorBounds.X + Math.Min((double)x / capture.ScreenshotWidth * capture.MonitorBounds.Width, capture.MonitorBounds.Width - 1),
            capture.MonitorBounds.Y + Math.Min((double)y / capture.ScreenshotHeight * capture.MonitorBounds.Height, capture.MonitorBounds.Height - 1));
    }

    private List<NamedControl> NamedControls(ControlApp? app, ScreenCapture capture)
    {
        if (app is null || app.IsOwn || app.IsElevated || ControlRules.IsBlockedApp(app.Process, app.Name)) return [];
        var bounds = capture.MonitorBounds;
        return _device.Controls(app, ControlRules.IsBrowser(app.Process) ? 140 : 80).Where(c => bounds.Contains(c.Center)).Select(c => new NamedControl(c.Name,
            (int)Math.Round((c.Center.X - bounds.X) / bounds.Width * capture.ScreenshotWidth), (int)Math.Round((c.Center.Y - bounds.Y) / bounds.Height * capture.ScreenshotHeight), c.Role)).ToList();
    }

    /// <summary>
    /// The model names what it clicks. When accessibility says something else is at that spot, and
    /// exactly one control in the same app carries that name, aim at that one. Done on this PC, and
    /// only ever moves a click onto the thing that was named.
    /// </summary>
    private void SnapToNamedControl(Resolved resolved, string modelLabel)
    {
        var wanted = ControlReply.ControlName(modelLabel);
        if (wanted.Length is 0 or > 40 || resolved.Point is null || resolved.Target.IsOwnApp || resolved.Owner is not { } owner
            || string.Equals(resolved.Target.ElementLabel, wanted, StringComparison.OrdinalIgnoreCase)) return;
        var matches = _device.Controls(owner, 400).Where(c => string.Equals(c.Name, wanted, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        if (matches.Count != 1) return;
        // The named control must really be reachable there, in the same app.
        if (_device.AppAt(matches[0].Center)?.Id != owner.Id) return;
        resolved.Point = matches[0].Center;
        resolved.Target = resolved.Target with { ElementRole = matches[0].Role, ElementLabel = matches[0].Name };
        _log.Info("Control: aim corrected onto the named control");
    }

    // ---------------------------------------------------------------- doing it

    private async Task<(string Result, bool Worked)> PerformAsync(ControlAction action, Resolved resolved, CancellationToken token)
    {
        Task Pause(double seconds) => _delay(TimeSpan.FromSeconds(seconds), token);
        switch (action)
        {
            case ControlAction.Click click:
                await _device.ClickAsync(resolved.Point!.Value, click.IsDouble, token).ConfigureAwait(false);
                await Pause(0.4).ConfigureAwait(false);
                var landedOn = string.Join(' ', new[] { resolved.Target.ElementRole, resolved.Target.ElementLabel is { } label ? $"\"{label}\"" : null }.Where(p => p is not null));
                return (landedOn.Length == 0 ? "clicked" : $"clicked (what is at that spot: {landedOn})", true);
            case ControlAction.Type type:
                // A text box takes text in one go. Anything else, like Calculator, wants one key at a time.
                var didType = await _device.TypeAsync(type.Text, oneKeyAtATime: !_device.IsTextBoxFocused, token).ConfigureAwait(false);
                await Pause(0.2).ConfigureAwait(false);
                return didType ? ("typed", true) : ("could not type (no text field accepted it)", false);
            case ControlAction.Key key:
                if (ControlKeyCombo.Parse(key.Combo) is not { } combo) return ("unknown key", false);
                await _device.PressAsync(combo, token).ConfigureAwait(false);
                await Pause(0.4).ConfigureAwait(false);
                return ("pressed", true);
            case ControlAction.Scroll scroll:
                if (resolved.Point is not { } point) return ("could not find that spot", false);
                await _device.ScrollAsync(point, scroll.Direction, scroll.Amount, token).ConfigureAwait(false);
                await Pause(0.45).ConfigureAwait(false);
                return ("scrolled", true);
            case ControlAction.OpenApp open:
                if (resolved.App is not { } app) return ($"no app called {open.Name} is installed", false);
                return await _device.OpenAsync(app, token).ConfigureAwait(false) switch
                {
                    OpenResult.InFront => ($"opened, {app.Name} is now in front", true),
                    OpenResult.NotInFront => ($"opened {app.Name}, but it did not come to the front", false),
                    _ => ($"could not open {app.Name}", false),
                };
            case ControlAction.Wait:
                await Pause(0.9).ConfigureAwait(false);
                return ("waited", true);
            default:
                return ("nothing to do", true);
        }
    }
}
