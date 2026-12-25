namespace Thambi.Core.Ask;

/// <summary>
/// How often a page shows an answer that is still being written. The words come many times a second, and
/// each time the page has to set them again; twelve times a second reads just as smoothly. Nothing is left
/// out: a change either asks for the next showing or finds that one is still to come, and a showing always
/// shows all there is by then.
/// </summary>
/// <param name="time">Only the tests give one.</param>
public sealed class AnswerPace(TimeProvider? time = null)
{
    public const int MostInASecond = 12;
    public static readonly TimeSpan Between = TimeSpan.FromSeconds(1.0 / MostInASecond);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    /// <summary>1 from the first change until the showing that has it.</summary>
    private int _isComing;
    private long? _shownAt;

    /// <summary>Something changed; can be called from any thread.</summary>
    /// <returns>True when the caller has to see to it that it is shown; false when that is on its way already.</returns>
    public bool Changed() => Interlocked.Exchange(ref _isComing, 1) == 0;

    /// <summary>How long the next showing still has to wait. Zero when it may be now.</summary>
    public TimeSpan Wait()
    {
        if (_shownAt is not { } shownAt) return TimeSpan.Zero;
        var left = Between - _time.GetElapsedTime(shownAt);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>Call right before reading what there is to show, so that a change from here on asks for another one.</summary>
    public void Showing()
    {
        _shownAt = _time.GetTimestamp();
        Volatile.Write(ref _isComing, 0);
    }
}
