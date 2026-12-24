namespace Thambi.Core.Privacy;

/// <summary>
/// Holds private mode (PrivateModeControl.swift on the Mac): the one switch, what was open before,
/// and the words for the student. The decisions are in <see cref="PrivateMode"/>; what each part
/// really does is handed in as a <see cref="Part"/>, so the tests can use parts of their own.
///
/// Private mode changes the settings themselves and keeps no second copy, so every single switch
/// shows as closed while it is on. The door reads the same saved text and refuses on its own, in
/// case a setting was changed behind Thambi's back.
///
/// The window and the tray menu run on threads of their own and both use this, so every step
/// happens under one lock. <see cref="Changed"/> is raised after it is let go, on whichever thread
/// made the change.
/// </summary>
public sealed class PrivateModeControl
{
    /// <summary>One thing private mode closes. Both must be safe to call again and again.</summary>
    /// <param name="IsOpen">Whether it may send, or see, right now.</param>
    public sealed record Part(Func<bool> IsOpen, Action<bool> SetOpen);

    private readonly Func<string?> _load;
    private readonly Action<string> _save;
    private readonly object _gate = new();
    private IReadOnlyDictionary<PrivateMode.Item, Part> _parts = new Dictionary<PrivateMode.Item, Part>();
    private string? _notice;
    /// <summary>True while private mode itself opens and closes things, so its own changes are never
    /// taken for the student's.</summary>
    private bool _isApplying;
    private int _depth;

    public PrivateModeControl(Func<string?> load, Action<string> save)
    {
        _load = load;
        _save = save;
    }

    /// <summary>Private mode, one of its parts, or the notice may have changed.</summary>
    public event Action? Changed;

    public bool IsOn => PrivateMode.Read(_load()).State.IsOn;

    /// <summary>What just happened, when the student did not press this switch: "Private mode is now
    /// off because you turned on online friends."</summary>
    public string? Notice { get { lock (_gate) return _notice; } }

    /// <summary>Whether something real is connected for this item: the page must not promise what is not there.</summary>
    public bool Controls(PrivateMode.Item item) { lock (_gate) return _parts.ContainsKey(item); }

    public bool IsOpen(PrivateMode.Item item) { lock (_gate) return _parts.TryGetValue(item, out var part) && part.IsOpen(); }

    /// <summary>
    /// Connects the parts, and closes again whatever private mode should have closed: Thambi may
    /// have stopped halfway, or the saved text may be damaged. Called at launch, before anything
    /// that could send starts.
    /// </summary>
    public void Start(IReadOnlyDictionary<PrivateMode.Item, Part> parts) => Step(() =>
    {
        _parts = parts;
        var (state, wasDamaged) = PrivateMode.Read(_load());
        if (!state.IsOn) return;
        if (wasDamaged)
        {
            _notice = PrivateMode.CouldNotRead;
            Saved(state);
        }
        Apply(PrivateMode.Items, open: false);
    });

    /// <summary>The private mode switch itself.</summary>
    public void SetOn(bool on) => Step(() =>
    {
        var state = PrivateMode.Read(_load()).State;
        _notice = null;
        if (on == state.IsOn) return;
        if (on)
        {
            // Saved first: if Thambi stops before everything is closed, the next launch closes the rest.
            if (Saved(PrivateMode.SwitchedOn(state, _parts.Where(part => part.Value.IsOpen()).Select(part => part.Key)))) Apply(PrivateMode.Items, open: false);
        }
        else Leave(PrivateMode.ReopenedBySwitchingOff(state));
    });

    /// <summary>One of the single switches, on the page, in Settings or with the friends.</summary>
    public void Set(PrivateMode.Item item, bool open) => Step(() =>
    {
        if (open) Opened(item);
        if (_parts.TryGetValue(item, out var part)) Try(() => part.SetOpen(open));
    });

    /// <summary>The student opened one thing by hand, anywhere in Thambi: private mode ends. Call it
    /// before the thing starts, because the door is shut until then.</summary>
    public void Opened(PrivateMode.Item item) => Step(() =>
    {
        if (_isApplying) return;
        var state = PrivateMode.Read(_load()).State;
        if (!state.IsOn) return;
        _notice = null;
        // What went wrong on the way is the more useful thing to say.
        if (Leave(PrivateMode.ReopenedByOpening(item, state))) _notice ??= PrivateMode.EndedNotice(item, state);
    });

    /// <summary>The student has read the notice.</summary>
    public void DismissNotice() => Step(() => _notice = null);

    /// <summary>Off is saved first, because the door refuses everything here until it is.</summary>
    private bool Leave(IReadOnlySet<PrivateMode.Item> reopening)
    {
        if (!Saved(PrivateMode.State.Off)) return false;
        Apply(PrivateMode.Items.Where(item => reopening.Contains(item)), open: true);
        return true;
    }

    private void Apply(IEnumerable<PrivateMode.Item> items, bool open)
    {
        var before = _isApplying;
        _isApplying = true;
        try
        {
            // One part that fails must not keep the others open.
            foreach (var item in items)
                if (_parts.TryGetValue(item, out var part)) Try(() => part.SetOpen(open));
        }
        finally { _isApplying = before; }
    }

    private bool Saved(PrivateMode.State state) => Try(() => _save(PrivateMode.TextFor(state)));

    /// <summary>A settings file that can't be written is said, not thrown at whoever pressed the switch.</summary>
    private bool Try(Action change)
    {
        try
        {
            change();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _notice = PrivateMode.CouldNotSave;
            return false;
        }
    }

    /// <summary>One step under the lock. A step inside another one (a store that says
    /// <see cref="Opened"/> while it is being opened) is told to nobody until the outer one is done.</summary>
    private void Step(Action work)
    {
        lock (_gate)
        {
            _depth++;
            try { work(); }
            finally { _depth--; }
            if (_depth > 0) return;
        }
        Changed?.Invoke();
    }
}
