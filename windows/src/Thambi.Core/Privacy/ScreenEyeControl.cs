namespace Thambi.Core.Privacy;

/// <summary>
/// What everything else in Thambi may know about the switch "Thambi can see my screen". There is no way
/// to change it from here: only the student does that, by clicking.
/// </summary>
public interface IScreenEye
{
    /// <summary>Whether Thambi may look at the screen right now.</summary>
    bool IsOpenNow();

    /// <summary>Asked by everything that looks at the screen, right before it does. Throws
    /// <see cref="ScreenEyeClosedException"/> while the switch is off.</summary>
    void RequireOpen();

    /// <summary>Whether the student has heard "I can't see your screen right now" since they switched it off.</summary>
    bool IsClosedLineSaid { get; }

    /// <summary>The voice has started to say it. An answer that was stopped before that does not count.</summary>
    void ClosedLineWasSaid();
}

/// <summary>Where the switch is saved. The app uses Credential Manager and the settings, the tests a few
/// variables. Nothing here throws.</summary>
public interface IScreenEyeStorage
{
    /// <summary>The switch's own text.</summary>
    SecretLookup ReadText();
    /// <summary>True when it was saved.</summary>
    bool WriteText(string text);

    // Small notes in the ordinary settings. Other programs could change those, so none of them may open
    // the eye on its own.

    /// <summary>This PC has had the switch before.</summary>
    bool IsIntroduced { get; set; }
    /// <summary>An "off" that could not be saved yet, so that quitting now does not bring the eye back.</summary>
    string? UnsavedOff { get; set; }
    /// <summary>The student has heard that Thambi can't see the screen, since they last switched it off.</summary>
    bool IsClosedLineSaid { get; set; }
}

/// <summary>
/// The switch "Thambi can see my screen" while Thambi runs (ScreenEyeControl.swift on the Mac). It is
/// read once, when Thambi starts, and then held in memory, so asking it costs nothing and never waits
/// for Credential Manager. Any thread may ask.
///
///  - Whatever looks at the screen asks <see cref="RequireOpen"/> itself, right before it looks. No
///    caller can forget to.
///  - Only the student changes it, with a click: <see cref="StudentTurnedOn"/> and
///    <see cref="StudentTurnedOff"/> are called from the tray menu, from Settings and from private
///    mode's own switch (PrivateModeParts.cs), and nowhere else. A question, an answer, a file or another
///    program has no way in. The tests read the source and fail if another file calls them.
///
/// The rules are in <see cref="ScreenEye"/>.
/// </summary>
public sealed class ScreenEyeControl : IScreenEye, IDisposable
{
    /// <summary>How often the clock is looked at while an hour of "off" runs.</summary>
    private static readonly TimeSpan BetweenChecks = TimeSpan.FromSeconds(20);
    /// <summary>A Credential Manager that says no is asked again for a few minutes, not for ever.</summary>
    private const int MostRetries = 10;

    private readonly IScreenEyeStorage _storage;
    private readonly TimeProvider _clock;
    private readonly IThambiLog _log;

    /// <summary>Held while the switch changes and is saved. Asking whether the eye is open doesn't wait for it.</summary>
    private readonly object _gate = new();
    private volatile EyeState _state = EyeState.Off;
    private volatile bool _isClosedLineSaid;
    private volatile bool _isForgotten;
    /// <summary>Closed only because the saved text could not be asked for.</summary>
    private bool _isForNow;
    /// <summary>A choice that could not be saved yet.</summary>
    private string? _unsavedText;
    private int _retriesLeft = MostRetries;
    private ITimer? _timer;

    public ScreenEyeControl(IScreenEyeStorage storage, TimeProvider? clock = null, IThambiLog? log = null)
    {
        _storage = storage;
        _clock = clock ?? TimeProvider.System;
        _log = log ?? NullLog.Instance;
        lock (_gate)
        {
            _isClosedLineSaid = storage.IsClosedLineSaid;
            ReadStorage();
        }
    }

    /// <summary>The switch says something else now. Raised after the change, on the thread that made it.</summary>
    public event Action? Changed;

    /// <summary>What the switch says. For showing it; whatever looks at the screen asks <see cref="RequireOpen"/>.</summary>
    public EyeState State => _state;

    /// <summary>For drawing: the buddy's eyes, the tray icon, the switch. Answers from memory.</summary>
    public bool IsClosed => !_state.IsOn;

    // Asking

    /// <summary>Closes and opens by the clock first, so an hour that ended a second ago counts.</summary>
    public bool IsOpenNow()
    {
        CheckClock();
        return _state.IsOn;
    }

    public void RequireOpen()
    {
        if (!IsOpenNow()) throw new ScreenEyeClosedException();
    }

    // The student's click

    public void StudentTurnedOn() => Choose(EyeState.On);

    public void StudentTurnedOff(bool forAnHour) => Choose(forAnHour ? ScreenEye.OffForAnHour(Now()) : EyeState.Off);

    private void Choose(EyeState newState) => Change(() =>
    {
        _isForNow = false;
        _retriesLeft = MostRetries;
        Show(newState);
        Save(ScreenEye.TextFor(newState));
        UpdateTimer();
    });

    // The line said once

    public bool IsClosedLineSaid => _isClosedLineSaid;

    public void ClosedLineWasSaid()
    {
        lock (_gate)
        {
            if (_isForgotten || _state.IsOn || _isClosedLineSaid) return;
            _isClosedLineSaid = true;
            _storage.IsClosedLineSaid = true;
        }
    }

    // Erase everything

    /// <summary>Called before Credential Manager and the settings are emptied: nothing is saved after this,
    /// so nothing comes back.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _isForgotten = true;
            _timer?.Dispose();
            _timer = null;
        }
    }

    public void Dispose() => Forget();

    // Reading and saving. Everything from here on runs inside the lock.

    /// <summary>One change at a time. Whoever listens is told outside the lock, so it may ask back.</summary>
    private void Change(Action work)
    {
        bool isChanged;
        lock (_gate)
        {
            if (_isForgotten) return;
            var before = _state;
            work();
            isChanged = before != _state;
        }
        if (isChanged) Changed?.Invoke();
    }

    private void ReadStorage()
    {
        if (_storage.UnsavedOff is { } unsavedOff)
        {
            // Last time an "off" could not be saved. It still counts, but only as an "off".
            var reading = ScreenEye.Read(new SecretLookup.Found(unsavedOff), Now(), isIntroduced: true);
            if (!reading.State.IsOn)
            {
                Show(reading.State);
                Save(ScreenEye.TextFor(reading.State));
                UpdateTimer();
                return;
            }
            _storage.UnsavedOff = null;
        }
        Take(ScreenEye.Read(_storage.ReadText(), Now(), _storage.IsIntroduced));
    }

    private void Take(EyeReading reading)
    {
        _isForNow = reading.IsForNow;
        Show(reading.State);
        if (reading.Write is { } text) Save(text);
        else if (reading.Introduces) _storage.IsIntroduced = true;
        UpdateTimer();
    }

    private void Show(EyeState newState)
    {
        // Open again: the next time it is switched off is said again.
        if (newState.IsOn && _isClosedLineSaid)
        {
            _isClosedLineSaid = false;
            _storage.IsClosedLineSaid = false;
        }
        _state = newState;
    }

    private void Save(string text)
    {
        if (_storage.WriteText(text))
        {
            _unsavedText = null;
            if (_storage.UnsavedOff is not null) _storage.UnsavedOff = null;
            if (!_storage.IsIntroduced) _storage.IsIntroduced = true;
        }
        else
        {
            _unsavedText = text;
            _storage.UnsavedOff = text == ScreenEye.OnText ? null : text;
            _log.Warn("The screen switch could not be saved yet");
        }
    }

    // The clock

    private long Now() => _clock.GetUtcNow().ToUnixTimeSeconds();

    private void CheckClock()
    {
        // Nearly always nothing has changed, and then nobody waits for anybody.
        if (ScreenEye.Refreshed(_state, Now()) is null) return;
        Change(() =>
        {
            if (ScreenEye.Refreshed(_state, Now()) is { } reading) Take(reading);
        });
    }

    /// <summary>Every few seconds while there is something to wait for: the end of the hour, or a Credential
    /// Manager that could not be asked.</summary>
    internal void TimerTicked()
    {
        CheckClock();
        Change(() =>
        {
            if (_retriesLeft > 0 && (_isForNow || _unsavedText is not null))
            {
                _retriesLeft--;
                if (_isForNow) ReadStorage();
                else if (_unsavedText is { } text) Save(text);
            }
            UpdateTimer();
        });
    }

    private void UpdateTimer()
    {
        var isNeeded = _state.End is not null || (_retriesLeft > 0 && (_isForNow || _unsavedText is not null));
        if (!isNeeded)
        {
            _timer?.Dispose();
            _timer = null;
        }
        else
        {
            _timer ??= _clock.CreateTimer(_ => Tick(), null, BetweenChecks, BetweenChecks);
        }
    }

    private void Tick()
    {
        try { TimerTicked(); }
        catch (Exception error) { _log.Warn($"The screen switch's clock failed: {error.GetType().Name}"); }
    }
}
