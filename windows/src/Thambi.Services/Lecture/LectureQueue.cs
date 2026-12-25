using Thambi.Core;
using Thambi.Core.Study;

namespace Thambi.Services.Lecture;

/// <summary>Closes sound so that only this Windows user can open it again. On the PC that is Windows' own data protection.</summary>
public interface ILectureSeal
{
    byte[] Close(byte[] sound);

    /// <summary>What <see cref="Close"/> was given. Throws when <paramref name="closed"/> is damaged or someone else's.</summary>
    byte[] Open(byte[] closed);
}

/// <summary>
/// The pieces of a lecture that wait for the recogniser. On a PC that keeps up there is never more
/// than one or two, and they stay in memory. When the PC can't keep up the rest waits in files of
/// Thambi's own folder: closed for this Windows user, deleted as soon as they are read, and swept away
/// at the start and at the end. So memory stays the same however long the lecture is.
///
/// One thread adds and one thread takes.
/// </summary>
internal sealed class LectureQueue(string folder, ILectureSeal seal, IThambiLog log)
{
    public enum Outcome { Added, CannotStore, TooFarBehind }

    public const int PiecesInMemory = 2;
    /// <summary>An hour and a half of sound, about 170 MB. A PC that is further behind will never catch up.</summary>
    public double MostSeconds { get; init; } = 90 * 60;
    private const string Extension = ".sound";

    /// <summary>A piece in memory, or the file it waits in.</summary>
    private sealed record Waiting(LecturePiece Piece, double Seconds, string? File);

    private readonly object _gate = new();
    private readonly Queue<Waiting> _waiting = new();
    private int _inMemory;
    private int _files;
    private double _seconds;
    private double _lostSeconds;
    private bool _isComplete;
    private bool _isAbandoned;

    /// <summary>How much sound waits.</summary>
    public double Seconds { get { lock (_gate) return _seconds; } }

    /// <summary>Sound that was stored but could not be read back.</summary>
    public double LostSeconds { get { lock (_gate) return _lostSeconds; } }

    public Outcome Add(LecturePiece piece)
    {
        var seconds = piece.Seconds;
        string file;
        lock (_gate)
        {
            if (_isComplete) return Outcome.Added; // given up: nobody will take it
            if (_inMemory < PiecesInMemory)
            {
                _inMemory++;
                Put(new Waiting(piece, seconds, null));
                return Outcome.Added;
            }
            if (_seconds + seconds > MostSeconds) return Outcome.TooFarBehind;
            file = Path.Combine(folder, $"{++_files:000000}{Extension}");
        }
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(file, seal.Close(piece.Pcm));
        }
        catch (Exception error)
        {
            log.Warn($"Sound of a lecture could not be stored: {error.GetType().Name}");
            Delete(file);
            return Outcome.CannotStore;
        }
        Array.Clear(piece.Pcm);
        lock (_gate)
        {
            if (!_isAbandoned)
            {
                Put(new Waiting(piece with { Pcm = [] }, seconds, file));
                return Outcome.Added;
            }
        }
        Delete(file);
        return Outcome.Added;
    }

    private void Put(Waiting entry)
    {
        _waiting.Enqueue(entry);
        _seconds += entry.Seconds;
        Monitor.Pulse(_gate);
    }

    /// <summary>The next piece. Waits for one; null when there will be no more.</summary>
    public LecturePiece? Take()
    {
        while (true)
        {
            Waiting next;
            lock (_gate)
            {
                while (_waiting.Count == 0)
                {
                    if (_isComplete) return null;
                    Monitor.Wait(_gate);
                }
                next = _waiting.Dequeue();
                _seconds = _waiting.Count == 0 ? 0 : _seconds - next.Seconds;
                if (next.File is null) _inMemory--;
            }
            if (next.File is not { } file) return next.Piece;
            byte[]? closed = null;
            try { closed = File.ReadAllBytes(file); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { log.Warn($"Stored sound could not be read: {error.GetType().Name}"); }
            // Before anything else can go wrong: read once, then gone.
            Delete(file);
            try
            {
                if (closed is not null) return next.Piece with { Pcm = seal.Open(closed) };
            }
            catch (Exception error) { log.Warn($"Stored sound could not be opened: {error.GetType().Name}"); }
            lock (_gate) _lostSeconds += next.Seconds;
        }
    }

    /// <summary>Nothing more will be added. What waits is still given out.</summary>
    public void Complete()
    {
        lock (_gate)
        {
            _isComplete = true;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Drops everything that waits, and its files.</summary>
    public void Abandon()
    {
        Waiting[] dropped;
        lock (_gate)
        {
            _isComplete = true;
            _isAbandoned = true;
            dropped = [.. _waiting];
            _waiting.Clear();
            _seconds = 0;
            Monitor.PulseAll(_gate);
        }
        foreach (var entry in dropped)
        {
            if (entry.File is { } file) Delete(file);
            else Array.Clear(entry.Piece.Pcm);
        }
    }

    private void Delete(string file)
    {
        try { File.Delete(file); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { log.Warn($"Stored sound could not be deleted yet: {error.GetType().Name}"); }
    }

    /// <summary>Deletes sound that was left behind, by a crash or by a program that held on to a file.</summary>
    public static void Sweep(string soundFolder, IThambiLog warnings)
    {
        try
        {
            if (!Directory.Exists(soundFolder)) return;
            var stayed = 0;
            foreach (var file in Directory.GetFiles(soundFolder, "*" + Extension))
            {
                try { File.Delete(file); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { stayed++; }
            }
            if (stayed > 0) warnings.Warn($"Old sound could not be deleted yet: {stayed} files");
            else if (!Directory.EnumerateFileSystemEntries(soundFolder).Any()) Directory.Delete(soundFolder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { warnings.Warn($"Old sound could not be deleted: {error.GetType().Name}"); }
    }
}
