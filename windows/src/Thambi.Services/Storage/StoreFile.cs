namespace Thambi.Services.Storage;

/// <summary>
/// How a store found its file when Thambi started. A store begins empty in all but the first case, and
/// only the first one means that the student has nothing more than what is in it. Sync asks before it
/// tells Thambi Cloud that something is gone.
/// </summary>
public enum StoreFile
{
    Read,
    Missing,

    /// <summary>It was there, and what is in it made no sense. It is kept beside the new one.</summary>
    Damaged,

    /// <summary>Windows did not let it be read: another program had it, or the disk has a fault. What is in it isn't known.</summary>
    OutOfReach,
}

/// <summary>
/// Knows whether everything in a store's list is in its file. A save can fail (the disk is full), and the
/// list then stays in memory. What never reached the disk would look deleted after the next start.
/// </summary>
internal sealed class SavedItems<T> where T : class
{
    private IReadOnlyList<T> _saved = [];

    /// <summary>The items never change themselves; a change puts another one in the list.</summary>
    public bool Are(IReadOnlyList<T> now) => now.Count == _saved.Count && now.Zip(_saved).All(pair => ReferenceEquals(pair.First, pair.Second));

    public void Remember(IEnumerable<T> now) => _saved = [.. now];
}
