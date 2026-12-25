using Thambi.Core;
using Thambi.Core.Sync;
using Thambi.Services.Library;
using Thambi.Services.Net;
using Thambi.Services.Practice;
using Thambi.Services.Storage;

namespace Thambi.Services.Cloud;

/// <summary>How "Send to my phone" stands, for the page. Times in milliseconds.</summary>
public sealed record PhoneSyncStatus
{
    public bool IsOn { get; init; }

    /// <summary>The three switches.</summary>
    public required IReadOnlySet<SyncGroup> Kinds { get; init; }

    /// <summary>It is connected just now.</summary>
    public bool IsRunning { get; init; }
    public bool IsDeleting { get; init; }
    public long? LastDone { get; init; }
    public PhoneSyncProblem? Problem { get; init; }
    public required IReadOnlyDictionary<SyncRefusal, int> NotSent { get; init; }

    /// <summary>Kinds that are switched off and still being deleted from Thambi Cloud.</summary>
    public required IReadOnlySet<SyncGroup> Leaving { get; init; }
    public (int Used, int Limit)? Space { get; init; }
    public bool HasUnreadableScan { get; init; }

    /// <summary>Something of this student is on Thambi Cloud, as far as this PC knows.</summary>
    public bool HasSent { get; init; }
}

/// <summary>What came of "Delete my account". Problem is null when it is deleted.</summary>
public sealed record PhoneSyncAccountDeletion(PhoneSyncProblem? Problem, bool IsSignInKept = false);

/// <summary>
/// "Send to my phone" (PhoneSync.swift on the Mac): keeps notes, flashcards and exam plans on this PC and on
/// the phone the same, through Thambi Cloud. Off until the student turns it on and has read what is sent.
///
/// It decides nothing about single items: what is sent and what is done with what comes back is
/// SyncPlanner.cs, when it runs and every word is PhoneSyncRules.cs, this PC's stores are PhoneSyncStores.cs
/// and the connection is PhoneSyncCloud.cs.
///
///  - One run at a time: send, fetch until nothing is left, send what had to wait for the fetch.
///  - It runs when it is turned on, at launch, when the study window comes to the front, five seconds after a
///    change here and on "Sync now". Nothing asks the server in between.
///  - What came back is carried out right after this PC's stores were read. A store or a note that was changed
///    in that moment is not written over: the run ends and looks again.
///  - The state (Sync\state.json) is saved before every push and after every answer, and only when all that
///    belongs to it is on the disk. Otherwise the same answer has to come again.
///
/// The main switch is the setting PhoneSyncEnabled, which only private mode's control changes (ThambiHost.cs),
/// so that every switch in Thambi shows the same. This class listens to the settings.
/// </summary>
public sealed class PhoneSync : IDisposable
{
    /// <summary>A stop for a server that says "more" for ever. A full account is about 40 pages.</summary>
    private const int MostPages = 500;

    /// <summary>How often a run that found something changed under its hands tries again by itself.</summary>
    private const int MostRetries = 3;

    private readonly SettingsStore _settings;
    private readonly PhoneSyncStores _stores;
    private readonly PhoneSyncCloud _cloud;
    private readonly PhoneSyncFile _file;
    private readonly Action<bool> _switchTo;
    private readonly IThambiLog _log;
    private readonly TimeProvider _time;

    /// <summary>Held by whoever works with the state: a run, the start, or a deletion. Never two of them.</summary>
    private readonly SemaphoreSlim _work = new(1, 1);
    // Only while _work is held.
    private SyncState? _state;
    private SyncState State => _state ?? throw new InvalidOperationException("The state was not opened");
    /// <summary>The access token whose account was checked.</summary>
    private string? _checkedToken;
    private bool _hasLookedForLostFiles;

    /// <summary>For everything below. Held for a moment only, and never while something else is waited for or told.</summary>
    private readonly object _gate = new();
    private bool _isStarted, _isClosed, _isOn, _isRunning, _isDeleting, _hasUnreadableScan, _hasUnsavedScan, _hasSent;
    private PhoneSyncProblem? _problem;
    private (int Used, int Limit)? _space;
    private IReadOnlyDictionary<SyncRefusal, int> _notSent = new Dictionary<SyncRefusal, int>();
    private IReadOnlySet<SyncGroup> _leaving = new HashSet<SyncGroup>();
    /// <summary>When the last run began.</summary>
    private long? _lastStart;
    private int _retries;
    /// <summary>Goes up when a switch changes: a run that began before stops at the next answer.</summary>
    private int _revision;
    private CancellationTokenSource _cancel = new();
    private Task? _starting, _run, _scanTask;
    private PhoneSyncReason? _next;
    private ITimer? _changeTimer;
    /// <summary>Changes to the state from outside a run. They wait for the next one.</summary>
    private readonly List<Request> _requests = [];
    private readonly Queue<SyncScan> _scans = new();
    /// <summary>From when a scan is handed over until its pages are given back.</summary>
    private readonly HashSet<string> _scansInHand = [];
    private readonly CancellationTokenSource _closing = new();

    private abstract record Request
    {
        public sealed record Withdraw(SyncGroup Kind) : Request;
        public sealed record TryAgain : Request;
        public sealed record ScanDone(string Id, bool Remove) : Request;
    }

    /// <summary>One run, or one deletion. It keeps the switches it began with.</summary>
    private sealed class Run(int revision, IReadOnlySet<SyncGroup> kinds, CancellationToken cancelled)
    {
        public int Revision { get; } = revision;
        public IReadOnlySet<SyncGroup> Kinds { get; } = kinds;
        public CancellationToken Cancelled { get; } = cancelled;
        public string Token { get; set; } = "";

        /// <summary>The kinds that could be read at its beginning.</summary>
        public IReadOnlyList<SyncGroup>? Parts { get; set; }
    }

    /// <param name="server">The address of Thambi Cloud, asked each time.</param>
    /// <param name="switchTo">Turns the main switch, the way the student would (private mode's control).</param>
    /// <param name="delete">Moves a file to the Recycle Bin.</param>
    /// <param name="handler">Tests answer here instead of Thambi Cloud. The app passes null.</param>
    public PhoneSync(AppPaths paths, ISecretStore secrets, Func<string> server, SettingsStore settings, PracticeStore practice, PlanStore plans,
        StudyProgressStore progress, StudyLibraryStore library, Action<bool> switchTo, Action<string> delete,
        IThambiLog? log = null, NetworkGate? gate = null, HttpMessageHandler? handler = null, TimeProvider? time = null)
    {
        _settings = settings;
        _switchTo = switchTo;
        _log = log ?? NullLog.Instance;
        _time = time ?? TimeProvider.System;
        _stores = new PhoneSyncStores(paths, practice, plans, progress, library, delete, _log);
        _cloud = new PhoneSyncCloud(secrets, server, gate, handler);
        _file = new PhoneSyncFile(paths.SyncStateFile, _log);
        _isOn = IsOnIn(settings.Current);
        _problem = PhoneSyncRules.StoppedBy(settings.Current.PhoneSyncStoppedBy);
        _settings.Changed += SettingsChanged;
        _stores.Changed += SomethingChanged;
    }

    /// <summary>Something in <see cref="Status"/> changed. Comes on any thread.</summary>
    public event Action? Changed;

    /// <summary>The switch was turned off without the student. Says why, wherever the student is just now.</summary>
    public event Action<PhoneSyncProblem>? Stopped;

    /// <summary>
    /// Whether the note in this file (its whole path) is open with edits that are not saved yet. Such a note
    /// is never replaced or deleted. Asked on any thread.
    /// </summary>
    public Func<string, bool>? IsNoteBeingEdited
    {
        get => _stores.IsNoteBeingEdited;
        set => _stores.IsNoteBeingEdited = value;
    }

    public PhoneSyncStatus Status
    {
        get
        {
            var settings = _settings.Current;
            lock (_gate)
            {
                return new PhoneSyncStatus
                {
                    IsOn = _isOn,
                    Kinds = KindsIn(settings),
                    IsRunning = _isRunning,
                    IsDeleting = _isDeleting,
                    LastDone = settings.PhoneSyncLastDone,
                    Problem = _problem ?? (_hasUnsavedScan ? PhoneSyncProblem.NotSaved : (PhoneSyncProblem?)null),
                    NotSent = _notSent,
                    Leaving = _leaving,
                    Space = _space,
                    HasUnreadableScan = _hasUnreadableScan,
                    HasSent = _hasSent,
                };
            }
        }
    }

    private long Now => _time.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>Never without the sheet, whoever turned the switch.</summary>
    private static bool IsOnIn(ThambiSettings settings) => settings.PhoneSyncEnabled && settings.PhoneSyncExplained;

    private static IReadOnlySet<SyncGroup> KindsIn(ThambiSettings settings)
    {
        var kinds = new HashSet<SyncGroup>();
        if (settings.PhoneSyncNotes) kinds.Add(SyncGroup.Notes);
        if (settings.PhoneSyncCards) kinds.Add(SyncGroup.Cards);
        if (settings.PhoneSyncPlans) kinds.Add(SyncGroup.Plans);
        return kinds;
    }

    // ---------------------------------------------------------------- switches

    /// <summary>The student has read the sheet, for the account that is signed in now.</summary>
    public bool WasExplained => _settings.Current.PhoneSyncExplained;

    /// <summary>
    /// The student read the sheet and pressed "Turn on". The switch itself is turned after this. False when
    /// that can't be saved; then the switch stays off.
    /// </summary>
    public bool Explained() => Remember(s => s with { PhoneSyncExplained = true });

    /// <summary>
    /// One of the three. With <paramref name="deleting"/> what was sent of it goes from Thambi Cloud, so from
    /// the phone and from other computers too. False when that can't be saved.
    /// </summary>
    public bool SetKind(SyncGroup kind, bool on, bool deleting = false)
    {
        if (!Remember(s => kind switch
            {
                SyncGroup.Notes => s with { PhoneSyncNotes = on },
                SyncGroup.Cards => s with { PhoneSyncCards = on },
                _ => s with { PhoneSyncPlans = on },
            })) return false;
        lock (_gate)
        {
            _revision++;
            _requests.RemoveAll(request => request == new Request.Withdraw(kind));
            var leaving = _leaving.Where(other => other != kind).ToHashSet();
            if (deleting && !on)
            {
                _requests.Add(new Request.Withdraw(kind));
                leaving.Add(kind);
            }
            _leaving = leaving;
        }
        // This run writes it down before it connects.
        Sync(PhoneSyncReason.TurnedOn);
        Changed?.Invoke();
        return true;
    }

    /// <summary>The main switch was turned, here, by private mode or in a settings file that was put back.</summary>
    private void SettingsChanged(ThambiSettings updated)
    {
        // Not the ones handed in: two changes at once can arrive in the wrong order.
        var settings = _settings.Current;
        var isOn = IsOnIn(settings);
        CancellationTokenSource? cancel = null;
        lock (_gate)
        {
            if (_isClosed) return;
            if (isOn != _isOn)
            {
                _isOn = isOn;
                _revision++;
                if (isOn) _problem = null;
                else
                {
                    cancel = _cancel;
                    if (_problem is { } old && !PhoneSyncRules.TurnsOff(old)) _problem = null;
                }
            }
            else if (isOn || !settings.PhoneSyncEnabled) return;
        }
        // Outside the lock: what waits for this may go on at once, on this thread.
        cancel?.Cancel();
        if (isOn)
        {
            Remember(s => s with { PhoneSyncStoppedBy = null });
            Sync(PhoneSyncReason.TurnedOn);
        }
        // Private mode opened what was open before, and in between the synced data was deleted. Not on this
        // thread: it may be in the middle of changing the switches.
        else if (settings.PhoneSyncEnabled) _ = Task.Run(SwitchOffWithoutTheSheet);
        Changed?.Invoke();
    }

    private void SwitchOffWithoutTheSheet()
    {
        if (_settings.Current is { PhoneSyncEnabled: true, PhoneSyncExplained: false }) _switchTo(false);
    }

    /// <summary>What has to be there after a restart. False when it can't be saved.</summary>
    private bool Remember(Func<ThambiSettings, ThambiSettings> change)
    {
        try
        {
            _settings.Update(change);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Send to my phone: the settings could not be saved: {error.GetType().Name}");
            return false;
        }
    }

    // ---------------------------------------------------------------- when it runs

    /// <summary>
    /// Once, when Thambi may connect. What is remembered is read also while it is off: the streak counts the
    /// phone's days, and the page says whether something was sent.
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_isStarted || _isClosed) return;
            _isStarted = true;
            _starting = Task.Run(StartAsync);
        }
    }

    private async Task StartAsync()
    {
        try
        {
            SwitchOffWithoutTheSheet();
            if (!IsOnIn(_settings.Current) && !_file.Exists) return;
            await _work.WaitAsync().ConfigureAwait(false);
            try
            {
                try { OpenState(); }
                catch (Exception error) when (error is PhoneSyncFailure or OperationCanceledException) { /* The run says so. */ }
                Publish();
            }
            finally { _work.Release(); }
            Sync(PhoneSyncReason.Launch);
        }
        catch (Exception error) { _log.Warn($"Send to my phone could not start: {error.GetType().Name}"); }
        finally { lock (_gate) _starting = null; }
    }

    /// <summary>Call with <see cref="_gate"/> held.</summary>
    private bool CanRun => _isStarted && _isOn && !_isDeleting && !_isClosed;

    /// <summary>Asks for a run. It returns at once, and does nothing while sending is off.</summary>
    public void Sync(PhoneSyncReason reason)
    {
        lock (_gate)
        {
            if (!CanRun || !PhoneSyncRules.IsDue(reason, _lastStart, Now)) return;
            if (reason == PhoneSyncReason.Button)
            {
                _requests.Add(new Request.TryAgain());
                _hasUnreadableScan = false;
                _hasUnsavedScan = false;
            }
            if (_run is not null)
            {
                // One at a time. What changed meanwhile gets a run of its own.
                if (reason != PhoneSyncReason.Window && (_next is null || _next == PhoneSyncReason.Change)) _next = reason;
                return;
            }
            _run = Task.Run(() => KeepRunningAsync(reason));
        }
    }

    private void SomethingChanged()
    {
        lock (_gate)
        {
            if (!CanRun) return;
            _changeTimer ??= _time.CreateTimer(_ => Sync(PhoneSyncReason.Change), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _changeTimer.Change(PhoneSyncRules.ChangeDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task KeepRunningAsync(PhoneSyncReason reason)
    {
        while (true)
        {
            await RunOnceAsync(reason).ConfigureAwait(false);
            lock (_gate)
            {
                if (_next is not { } next || !CanRun)
                {
                    _next = null;
                    _run = null;
                    return;
                }
                reason = next;
                _next = null;
            }
        }
    }

    /// <summary>For the tests: waits until nothing is running any more.</summary>
    internal async Task FinishAsync()
    {
        while (true)
        {
            Task[] going;
            lock (_gate) going = new[] { _starting, _run, _scanTask }.OfType<Task>().ToArray();
            if (going.Length == 0) return;
            await Task.WhenAll(going).ConfigureAwait(false);
        }
    }

    // ---------------------------------------------------------------- one run

    /// <summary>Null when it may not begin. Call with <see cref="_work"/> held.</summary>
    private Run? Begin(bool isDeletion = false)
    {
        lock (_gate)
        {
            if (_isClosed || (!isDeletion && !CanRun)) return null;
            // A deletion goes on when the switch goes off, which it does on the way.
            if (!isDeletion) _cancel = new CancellationTokenSource();
            return new Run(_revision, KindsIn(_settings.Current), isDeletion ? _closing.Token : _cancel.Token);
        }
    }

    /// <summary>Never throws: the page shows what went wrong.</summary>
    private async Task RunOnceAsync(PhoneSyncReason reason)
    {
        await _work.WaitAsync().ConfigureAwait(false);
        PhoneSyncProblem? stoppedBy = null;
        try
        {
            if (Begin() is not { } run) return;
            try
            {
                lock (_gate)
                {
                    if (reason != PhoneSyncReason.Change)
                    {
                        _isRunning = true;
                        _retries = 0;
                    }
                }
                Changed?.Invoke();
                OpenState();
                // What changed here is noted with its time first, also when there is no connection.
                var hasWork = Look(run);
                if (reason == PhoneSyncReason.Change && !hasWork) return;
                lock (_gate)
                {
                    _isRunning = true;
                    _lastStart = Now;
                }
                Changed?.Invoke();
                run.Token = _cloud.Token ?? throw new PhoneSyncFailure(PhoneSyncProblem.SignInAgain);
                await CheckAccountAsync(run).ConfigureAwait(false);
                await SendAsync(run, afterFetch: false).ConfigureAwait(false);
                await FetchAsync(run).ConfigureAwait(false);
                await SendAsync(run, afterFetch: true).ConfigureAwait(false);
                var done = Now;
                Remember(s => s with { PhoneSyncLastDone = done });
                lock (_gate)
                {
                    _problem = null;
                    _retries = 0;
                }
            }
            catch (PhoneSyncFailure failure)
            {
                lock (_gate) _problem = failure.Problem;
                if (PhoneSyncRules.TurnsOff(failure.Problem)) stoppedBy = failure.Problem;
            }
            catch (PhoneSyncChangedMeanwhile)
            {
                bool again;
                lock (_gate) again = ++_retries <= MostRetries;
                if (again) SomethingChanged();
            }
            catch (OperationCanceledException)
            {
                // A switch changed: once more, with the switches as they are now.
                lock (_gate)
                {
                    if (run.Revision != _revision) _next = PhoneSyncReason.TurnedOn;
                }
            }
            finally
            {
                lock (_gate) _isRunning = false;
                Publish();
            }
            if (stoppedBy is { } problem) SwitchOffBecause(problem);
        }
        catch (Exception error)
        {
            // Something nobody thought of must not stop every later run.
            _log.Warn($"Send to my phone stopped: {error.GetType().Name}");
            lock (_gate) _problem = PhoneSyncProblem.Busy;
        }
        finally { _work.Release(); }
    }

    private void SwitchOffBecause(PhoneSyncProblem problem)
    {
        Remember(s => s with { PhoneSyncStoppedBy = PhoneSyncRules.StoppedByName(problem) });
        _switchTo(false);
        _log.Info($"Send to my phone is off: {PhoneSyncRules.StoppedByName(problem)}");
        Stopped?.Invoke(problem);
        Changed?.Invoke();
    }

    /// <summary>After every wait: may this run go on?</summary>
    private void Check(Run run)
    {
        lock (_gate)
        {
            if (_isClosed || run.Revision != _revision) throw new OperationCanceledException("A switch was changed");
        }
    }

    private void ThrowIfClosed()
    {
        lock (_gate)
        {
            if (_isClosed) throw new OperationCanceledException("Thambi is closing");
        }
    }

    /// <summary>The state as it was saved, with everything that was asked for in the meantime.</summary>
    private void OpenState()
    {
        var settings = _settings.Current;
        var next = _state ?? PhoneSyncRules.StateFrom(_file.Read(), settings.PhoneSyncDevice, settings.PhoneSyncEpoch);
        // How the files were found counts once, before the first snapshot. The Notes folder can go at any time.
        var isLater = _hasLookedForLostFiles;
        var lost = PhoneSyncRules.LostKinds(next, isLater || _stores.CardsWereRead, isLater || _stores.PlansWereRead, _stores.HasNotesFolder && (isLater || _stores.HadNotesFolder));
        next = PhoneSyncRules.Forgetting(lost, next);
        _hasLookedForLostFiles = true;
        Request[] requests;
        lock (_gate)
        {
            requests = [.. _requests];
            _requests.Clear();
        }
        foreach (var request in requests)
        {
            next = request switch
            {
                Request.Withdraw withdraw => SyncPlanner.Withdraw(withdraw.Kind, next, Now),
                Request.ScanDone scan => SyncPlanner.ScanDone(scan.Id, next, Now, scan.Remove),
                _ => SyncPlanner.TryAgain(next),
            };
        }
        lock (_gate)
        {
            foreach (var done in requests.OfType<Request.ScanDone>()) _scansInHand.Remove(done.Id);
        }
        Save(next);
    }

    private void Save(SyncState next)
    {
        ThrowIfClosed();
        _state = next;
        var settings = _settings.Current;
        var isSaved = (settings.PhoneSyncDevice == next.Device && settings.PhoneSyncEpoch == next.Epoch)
            || Remember(s => s with { PhoneSyncDevice = next.Device, PhoneSyncEpoch = next.Epoch });
        if (!isSaved || !_stores.IsSaved() || !_file.Write(next)) throw new PhoneSyncFailure(PhoneSyncProblem.NotSaved);
    }

    /// <summary>
    /// This PC as it is now. A kind that could be read when the run began and can't be now ends the run: what
    /// the phone changed in it would pass by.
    /// </summary>
    private SyncSnapshot Here(Run run)
    {
        var here = _stores.Snapshot(run.Kinds, State);
        run.Parts ??= SyncGroups.All.Where(here.Has).ToList();
        if (!run.Parts.All(here.Has)) throw new PhoneSyncChangedMeanwhile();
        return here;
    }

    /// <summary>Notes down what changed here. True when there is something to connect for.</summary>
    private bool Look(Run run)
    {
        var here = Here(run);
        var next = SyncPlanner.Changes(here, State, Now, afterFetch: false).State;
        Save(next);
        return PhoneSyncRules.HasWork(next, (here.Notes ?? []).Where(note => note.IsBeingEdited).Select(note => note.Title).ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// One student's notes must never go to another student's phone: when somebody else is signed in now,
    /// sending goes off and starts from nothing, with the sheet, when it is turned on again.
    /// </summary>
    private async Task CheckAccountAsync(Run run)
    {
        if (run.Token == _checkedToken) return;
        var body = await CallAsync(PhoneSyncCall.Account, run).ConfigureAwait(false);
        Check(run);
        if (PhoneSyncRules.TextIn(body, "name") is not { } name) throw new PhoneSyncFailure(PhoneSyncProblem.Busy);
        var saved = _settings.Current.PhoneSyncAccount;
        if (!PhoneSyncRules.IsSameAccount(saved, name))
        {
            ForgetServer(0);
            Remember(s => s with { PhoneSyncAccount = "", PhoneSyncExplained = false });
            throw new PhoneSyncFailure(PhoneSyncProblem.OtherAccount);
        }
        // Without this a later sign-in of somebody else could not be noticed.
        if (saved != name && !Remember(s => s with { PhoneSyncAccount = name })) throw new PhoneSyncFailure(PhoneSyncProblem.NotSaved);
        _checkedToken = run.Token;
    }

    private async Task SendAsync(Run run, bool afterFetch)
    {
        // Before the first fetch the epoch is not known, and nothing goes out without it.
        if (State.Epoch == 0 && !afterFetch) return;
        // An answer can bring something that has to go out again, so it is looked at more than once.
        for (var round = 0; round < (afterFetch ? 3 : 1); round++)
        {
            var sending = SyncPlanner.Changes(Here(run), State, Now, afterFetch);
            Save(sending.State);
            if (sending.Left.Count == 0) return;
            while (sending.NextBatch is { Count: > 0 } batch)
            {
                var body = await CallAsync(PhoneSyncCall.Push(SyncItem.Push(batch, State.Epoch)), run).ConfigureAwait(false);
                if (SyncPushReply.Decode(body) is not { } reply) throw new PhoneSyncFailure(PhoneSyncProblem.Busy);
                // Taken in before the switches are looked at: the server has these items, whatever was
                // switched off meanwhile.
                (sending, var actions) = SyncPlanner.Sent(batch, reply, sending, Here(run), Now);
                Settle(sending.State, actions);
                Check(run);
            }
        }
    }

    private async Task FetchAsync(Run run)
    {
        var (since, hasStartedAgain) = (State.FetchFrom, false);
        for (var page = 0; page < MostPages; page++)
        {
            var body = await CallAsync(PhoneSyncCall.Fetch(since), run).ConfigureAwait(false);
            Check(run);
            if (SyncPullReply.Decode(body) is not { } reply) throw new PhoneSyncFailure(PhoneSyncProblem.Busy);
            if (!hasStartedAgain && PhoneSyncRules.ServerIsBehind(reply, State) && (reply.Epoch == State.Epoch || State.Epoch == 0))
            {
                hasStartedAgain = true;
                Save(SyncPlanner.Changes(Here(run), SyncPlanner.StartAgain(State, reply.Epoch), Now, afterFetch: false).State);
                since = 0;
                continue;
            }
            var step = SyncPlanner.Apply(reply, since, State, Here(run), Now);
            if (step.WasDeletedElsewhere)
            {
                ForgetServer(step.State.Epoch);
                throw new PhoneSyncFailure(PhoneSyncProblem.DeletedElsewhere);
            }
            Settle(step.State, step.Actions);
            if (reply.UsedBytes is { } used && reply.LimitBytes is { } limit && limit > 0)
            {
                lock (_gate) _space = (used, limit);
            }
            if (step.Next is not { } next) return;
            since = next;
        }
        throw new PhoneSyncFailure(PhoneSyncProblem.Busy);
    }

    /// <summary>
    /// Does what the planner decided, then saves the state it belongs to. When something can't be done here
    /// the old state stays, and the same answer comes again.
    /// </summary>
    private void Settle(SyncState next, IReadOnlyList<SyncAction> actions)
    {
        ThrowIfClosed();
        try { next = PhoneSyncRules.WithNames(_stores.Perform(actions), next); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Send to my phone: what came from the phone could not be saved: {error.GetType().Name}");
            throw new PhoneSyncFailure(PhoneSyncProblem.NotSaved);
        }
        Save(next);
        TakeScans(actions.OfType<SyncAction.TakeScan>().Select(action => action.Scan).ToList());
    }

    private async Task<string> CallAsync(PhoneSyncCall call, Run run)
    {
        var (status, body) = await _cloud.SendAsync(call, run.Token, run.Cancelled).ConfigureAwait(false);
        var (type, epoch) = status == 200 ? default : PhoneSyncRules.ErrorIn(body);
        if (PhoneSyncRules.ProblemOf(status, type) is not { } problem) return body;
        if (problem == PhoneSyncProblem.DeletedElsewhere) ForgetServer(epoch ?? 0);
        throw new PhoneSyncFailure(problem);
    }

    /// <summary>Everything about the server is unknown again. Nothing else on this PC is touched.</summary>
    private void ForgetServer(int epoch)
    {
        if (_state is { } before)
        {
            try { Save(SyncPlanner.StartAgain(before, epoch)); }
            // The old one must not stay: it belongs to data that is gone, or to another account. The device
            // key and the epoch are in the settings.
            catch (PhoneSyncFailure) { _file.Delete(); }
        }
        lock (_gate) _space = null;
        Remember(s => s with { PhoneSyncLastDone = null });
    }

    /// <summary>What the page shows of the state. Call with <see cref="_work"/> held.</summary>
    private void Publish()
    {
        if (_state is { } state)
        {
            lock (_gate)
            {
                if (_isClosed) return;
                _notSent = state.NotSent;
                _leaving = SyncGroups.All.Where(kind => state.ProgressOf(kind) == SyncProgress.Leaving || _requests.Contains(new Request.Withdraw(kind))).ToHashSet();
                _hasSent = PhoneSyncRules.HasSent(state);
            }
            _stores.Show(state.DaysOfOtherDevices);
        }
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- scans

    /// <summary>
    /// Putting a scan into the library means reading its pages, which takes a while. Until it is there its
    /// pages stay on the server.
    /// </summary>
    private void TakeScans(IReadOnlyList<SyncScan> found)
    {
        lock (_gate)
        {
            foreach (var scan in found)
            {
                if (!_scansInHand.Add(scan.Id)) continue;
                _scans.Enqueue(scan);
                _hasUnsavedScan = false;
            }
            if (_scanTask is null && _scans.Count > 0 && !_isClosed) _scanTask = Task.Run(KeepScansAsync);
        }
    }

    private async Task KeepScansAsync()
    {
        while (true)
        {
            SyncScan? scan;
            lock (_gate)
            {
                if (_isClosed || !_scans.TryDequeue(out scan))
                {
                    _scanTask = null;
                    // The pages of what is in the library now can go.
                    Sync(PhoneSyncReason.Change);
                    return;
                }
            }
            var result = PhoneSyncScanResult.NotSaved;
            try { result = await _stores.KeepAsync(scan, _closing.Token).ConfigureAwait(false); }
            catch (Exception error) { _log.Warn($"Send to my phone: a scan could not be added: {error.GetType().Name}"); }
            lock (_gate)
            {
                if (result == PhoneSyncScanResult.NotSaved)
                {
                    // It comes again with the next run.
                    _scansInHand.Remove(scan.Id);
                    _hasUnsavedScan = true;
                }
                else
                {
                    _requests.Add(new Request.ScanDone(scan.Id, Remove: result == PhoneSyncScanResult.Kept));
                    if (result == PhoneSyncScanResult.Unreadable) _hasUnreadableScan = true;
                }
            }
            Changed?.Invoke();
        }
    }

    // ---------------------------------------------------------------- deleting

    /// <summary>
    /// Deletes everything synced from Thambi Cloud and turns sending off. Null when it worked. Everything on
    /// this PC stays.
    /// </summary>
    public async Task<PhoneSyncProblem?> DeleteSyncedDataAsync()
    {
        var (problem, _) = await DeleteAsync(PhoneSyncCall.DeleteData, body =>
        {
            ForgetServer(PhoneSyncRules.NumberIn(body, "epoch") ?? 0);
            // Private mode would turn sending on again by itself when it ends. With this it can't, and the
            // student reads once more what is sent.
            Remember(s => s with { PhoneSyncExplained = false });
        }).ConfigureAwait(false);
        return problem;
    }

    /// <summary>
    /// Deletes the account and everything Thambi Cloud keeps with it. Signing out here is up to the caller
    /// (ThambiHost.DeleteAccountAsync).
    /// </summary>
    public async Task<PhoneSyncAccountDeletion> DeleteAccountAsync()
    {
        var (problem, answer) = await DeleteAsync(PhoneSyncCall.DeleteAccount, _ =>
        {
            ForgetServer(0);
            _file.Delete();
            _checkedToken = null;
            Remember(s => s with { PhoneSyncAccount = "", PhoneSyncExplained = false });
        }).ConfigureAwait(false);
        return new PhoneSyncAccountDeletion(problem, IsSignInKept: PhoneSyncRules.TextIn(answer, "sign_in") == "kept");
    }

    /// <param name="forget">What is forgotten here once it is deleted there. Gets the server's answer.</param>
    private async Task<(PhoneSyncProblem? Problem, string Answer)> DeleteAsync(PhoneSyncCall deletion, Action<string> forget)
    {
        bool wasOn;
        CancellationTokenSource running;
        lock (_gate)
        {
            if (_isDeleting || _isClosed) return (PhoneSyncProblem.Busy, "");
            _isDeleting = true;
            wasOn = _isOn;
            _revision++;
            running = _cancel;
        }
        // The run that is going on ends first.
        running.Cancel();
        Changed?.Invoke();
        await _work.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Begin(isDeletion: true) is not { } run) return (PhoneSyncProblem.Busy, "");
            run.Token = _cloud.Token ?? throw new PhoneSyncFailure(PhoneSyncProblem.SignInAgain);
            OpenState();
            if (wasOn) await FetchTheRestAsync(run).ConfigureAwait(false);
            var answer = await CallAsync(deletion, run).ConfigureAwait(false);
            forget(answer);
            lock (_gate)
            {
                _requests.Clear();
                _scans.Clear();
                _scansInHand.Clear();
                _problem = null;
                _hasUnreadableScan = false;
                _hasUnsavedScan = false;
            }
            Remember(s => s with { PhoneSyncStoppedBy = null });
            _log.Info("Send to my phone: deleted from Thambi Cloud");
            _switchTo(false);
            return (null, answer);
        }
        catch (PhoneSyncFailure failure) { return (failure.Problem, ""); }
        catch (Exception error)
        {
            // A switch was changed, a note was written in all the time, or something nobody thought of.
            _log.Warn($"Send to my phone: nothing was deleted: {error.GetType().Name}");
            return (PhoneSyncProblem.Busy, "");
        }
        finally
        {
            lock (_gate) _isDeleting = false;
            try { Publish(); }
            finally { _work.Release(); }
        }
    }

    /// <summary>What was written on the phone since the last run comes here first: it may be nowhere else.</summary>
    private async Task FetchTheRestAsync(Run run)
    {
        lock (_gate) _hasUnsavedScan = false;
        try
        {
            await CheckAccountAsync(run).ConfigureAwait(false);
            for (var round = 0; round < 3; round++)
            {
                // A note with edits that are not saved yet waits for them, which takes two seconds.
                if (round > 0) await Task.Delay(TimeSpan.FromSeconds(2.5), _time, run.Cancelled).ConfigureAwait(false);
                try
                {
                    Look(run);
                    await FetchAsync(run).ConfigureAwait(false);
                }
                catch (PhoneSyncChangedMeanwhile) when (round < 2) { continue; }
                if (!PhoneSyncRules.HasWaitingNotes(State)) break;
            }
        }
        catch (PhoneSyncFailure failure) when (PhoneSyncRules.TurnsOff(failure.Problem))
        {
            // Nothing of this PC's is there any more, or it is another account's: only the deletion is left.
            return;
        }
        Task? scans;
        lock (_gate) scans = _scanTask;
        if (scans is not null) await scans.WaitAsync(run.Cancelled).ConfigureAwait(false);
        lock (_gate)
        {
            if (_hasUnsavedScan) throw new PhoneSyncFailure(PhoneSyncProblem.NotSaved);
        }
    }

    // ---------------------------------------------------------------- closing

    /// <summary>
    /// Thambi quits, or everything is being erased: from here on nothing is sent and nothing is written any
    /// more. Waits a few seconds for what is being written just now.
    /// </summary>
    public void Dispose()
    {
        CancellationTokenSource running;
        Task? scans;
        lock (_gate)
        {
            if (_isClosed) return;
            _isClosed = true;
            _revision++;
            running = _cancel;
            scans = _scanTask;
            _changeTimer?.Dispose();
        }
        _settings.Changed -= SettingsChanged;
        _stores.Changed -= SomethingChanged;
        _stores.Dispose();
        running.Cancel();
        _closing.Cancel();
        // Whoever comes after this finds that it is closed.
        if (_work.Wait(TimeSpan.FromSeconds(5))) _work.Release();
        else _log.Warn("Send to my phone was still busy when Thambi closed");
        try { scans?.Wait(TimeSpan.FromSeconds(5)); }
        catch (AggregateException) { /* It was stopped. */ }
    }
}

/// <summary>
/// <c>Sync\state.json</c>: what this PC and Thambi Cloud both had last. Titles of notes are in it, so it is
/// kept with the notes, in the folder only this Windows user can read.
/// </summary>
internal sealed class PhoneSyncFile(string path, IThambiLog log)
{
    private string? _written;

    public bool Exists => File.Exists(path);

    /// <summary>Null when there is none. One that can't be read is moved aside, and sync starts again: it then only adds.</summary>
    public SyncState? Read()
    {
        try
        {
            if (!File.Exists(path)) return null;
            if (SyncState.Decode(File.ReadAllText(path)) is { } state) return state;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { log.Warn($"The sync state could not be read: {error.GetType().Name}"); }
        DataFiles.MoveAside(path, "The sync state", log);
        return null;
    }

    public bool Write(SyncState state)
    {
        var text = state.Encode();
        if (text == _written && Exists) return true;
        try
        {
            DataFiles.Write(path, text);
            _written = text;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.Warn($"The sync state could not be saved: {error.GetType().Name}");
            return false;
        }
    }

    public void Delete()
    {
        _written = null;
        try { File.Delete(path); }
        // The folder is not there: neither is the file.
        catch (DirectoryNotFoundException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { log.Warn($"The sync state could not be deleted: {error.GetType().Name}"); }
    }
}
