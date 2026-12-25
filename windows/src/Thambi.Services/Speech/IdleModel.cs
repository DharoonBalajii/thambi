using Thambi.Core;

namespace Thambi.Services.Speech;

/// <summary>
/// A speech model that is in memory only while it is needed. Each one takes a few hundred megabytes, and
/// most of the day nobody talks to Thambi. It is loaded at its first use and let go when nobody has used
/// it for <see cref="IdleTime"/>; the next use loads it again, which takes about a second.
///
/// It is never let go under somebody. Every use is counted, and a recording that will need the model in a
/// moment, or in an hour, says so with <see cref="Keep"/>. One use runs at a time.
/// </summary>
internal sealed class IdleModel<T> : IDisposable where T : class, IDisposable
{
    private readonly string _name;
    private readonly Func<T> _load;
    private readonly TimeProvider _clock;
    private readonly IThambiLog _log;
    /// <summary>Held while the model loads and while it works. Always taken before <see cref="_gate"/>.</summary>
    private readonly object _workGate = new();
    /// <summary>For the fields below. Never held for longer than a moment.</summary>
    private readonly object _gate = new();
    private T? _model;
    private int _keepers;
    private bool _isWorking;
    private bool _isClosed;
    private ITimer? _timer;
    /// <summary>Tells a timer that has just run out from the one that took its place.</summary>
    private int _wait;

    /// <param name="name">For the log: "voice", "speech recognition".</param>
    public IdleModel(string name, Func<T> load, TimeProvider? clock = null, IThambiLog? log = null)
    {
        _name = name;
        _load = load;
        _clock = clock ?? TimeProvider.System;
        _log = log ?? NullLog.Instance;
    }

    /// <summary>How long a model stays after its last use.</summary>
    public static TimeSpan IdleTime => TimeSpan.FromMinutes(10);

    /// <summary>Quitting waits this long for a model that is working. After that the model stays as it is:
    /// Windows takes the memory back when Thambi's process ends, a moment later.</summary>
    public static TimeSpan LongestGoodbye => TimeSpan.FromMilliseconds(500);

    public bool IsLoaded { get { lock (_gate) return _model is not null; } }

    /// <summary>Thambi is closing: what is still working should stop.</summary>
    public bool IsClosed { get { lock (_gate) return _isClosed; } }

    /// <summary>The model isn't let go until what this gives back is disposed. Loads nothing.</summary>
    public IDisposable Keep()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_isClosed, this);
            _keepers++;
            StopWaiting();
        }
        return new Keeper(this);
    }

    /// <summary>Works with the model, and loads it first when it isn't there. Waits for its turn.</summary>
    public TResult Use<TResult>(Func<T, TResult> work)
    {
        using var kept = Keep();
        lock (_workGate)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_isClosed, this);
                _isWorking = true;
            }
            try { return work(Loaded()); }
            finally
            {
                lock (_gate)
                {
                    _isWorking = false;
                    Monitor.PulseAll(_gate);
                }
            }
        }
    }

    /// <summary>Loads the model now, so that the next use does not wait for it. One that is there stays for
    /// another ten minutes.</summary>
    public void WarmUp()
    {
        if (IsLoaded) Keep().Dispose();
        else Use(_ => true);
    }

    /// <summary>Only called under <see cref="_workGate"/>, by somebody who is counted.</summary>
    private T Loaded()
    {
        lock (_gate) if (_model is { } ready) return ready;
        var loaded = _load();
        lock (_gate)
        {
            if (!_isClosed)
            {
                _model = loaded;
                _log.Info($"The {_name} model is loaded.");
                return loaded;
            }
        }
        // Thambi was closed while it loaded.
        loaded.Dispose();
        throw new ObjectDisposedException(nameof(IdleModel<T>));
    }

    private void LetGoOf()
    {
        lock (_gate)
        {
            _keepers--;
            if (_keepers > 0 || _isClosed || _model is null) return;
            StopWaiting();
            var wait = _wait;
            _timer = _clock.CreateTimer(_ => Unload(wait), null, IdleTime, Timeout.InfiniteTimeSpan);
        }
    }

    private void StopWaiting()
    {
        _wait++;
        _timer?.Dispose();
        _timer = null;
    }

    private void Unload(int wait)
    {
        T? model;
        lock (_gate)
        {
            // Somebody came in the same moment as the timer.
            if (_keepers > 0 || _isClosed || wait != _wait) return;
            StopWaiting();
            model = _model;
            _model = null;
        }
        if (model is null) return;
        try
        {
            model.Dispose();
            _log.Info($"The {_name} model was let go after ten minutes without use.");
        }
        // On a timer's thread an error would end the whole app.
        catch (Exception error) { _log.Warn($"The {_name} model could not be let go: {error.GetType().Name}"); }
    }

    public void Dispose()
    {
        T? model = null;
        lock (_gate)
        {
            if (_isClosed) return;
            _isClosed = true;
            StopWaiting();
            var end = Environment.TickCount64 + (long)LongestGoodbye.TotalMilliseconds;
            while (_isWorking && end - Environment.TickCount64 is > 0 and var left) Monitor.Wait(_gate, (int)left);
            // Taking it away from native code that is running would crash.
            if (!_isWorking) (model, _model) = (_model, null);
        }
        model?.Dispose();
    }

    private sealed class Keeper(IdleModel<T> owner) : IDisposable
    {
        private int _isDone;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _isDone, 1) == 0) owner.LetGoOf();
        }
    }
}
