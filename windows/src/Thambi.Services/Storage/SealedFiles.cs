using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Thambi.Core;
using Thambi.Core.Privacy;

namespace Thambi.Services.Storage;

public enum SealedState
{
    Found,
    Missing,
    /// <summary>It was there and can't be opened. It is kept under another name.</summary>
    SetAside,
    /// <summary>It is there, and the key or the disk can't be asked right now. Ask again later, and until then don't save anything in its place.</summary>
    NotNow,
}

public sealed record SealedLoad<T>(SealedState State, T? Value = null) where T : class
{
    /// <summary>The value, or <paramref name="empty"/> when there is none to be had. Null means: not now.</summary>
    public T? Or(T empty) => State switch { SealedState.Found => Value, SealedState.NotNow => null, _ => empty };
}

/// <summary>
/// Saved conversations and friends' messages, sealed on the disk (SealedFiles.swift, <see cref="SealedFile"/>)
/// so that someone who gets hold of the disk can't read them. What must never happen is that a saved
/// conversation is lost. So a file is replaced as a whole, after its replacement is complete on the
/// disk; one that can't be opened is moved aside, never written over; while the key can't be read
/// nothing is written and nothing is moved, and what should be saved waits in memory for the next
/// save; and a new key is made only when there clearly is none, after every file sealed with the lost
/// one was moved aside. An old, open file is read as it is, and sealed on its next save or quietly at launch.
/// </summary>
public sealed class SealedFiles
{
    /// <summary>A folder with sealed files.</summary>
    /// <param name="Prefix">Goes before the file's name where the name is sealed in: two folders have a messages.json.</param>
    /// <param name="Ours">The exact name of a file Thambi wrote there, or null.</param>
    private sealed record Place(string Folder, string Prefix, Func<string, string?> Ours);

    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    private readonly Place[] _places;
    private readonly ISealingKeyStore _keys;
    private readonly IThambiLog _log;
    /// <summary>After a refusal the key store is left alone for this long, so many files don't mean many questions.</summary>
    private readonly TimeSpan _pause;
    private readonly Action<string, byte[]> _replace;
    private readonly object _gate = new();
    private byte[]? _key;
    private long _askAgainAt = long.MinValue;
    /// <summary>Saves that have not reached the disk, the newest for each file.</summary>
    private readonly Dictionary<string, string> _waiting = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Files this run has read or written. Any other file is looked at before it is replaced.</summary>
    private readonly HashSet<string> _known = new(StringComparer.OrdinalIgnoreCase);
    private bool _isClosed;

    public SealedFiles(AppPaths paths, ISealingKeyStore keys, IThambiLog? log = null, TimeSpan? pause = null, Action<string, byte[]>? replace = null)
    {
        _keys = keys;
        _log = log ?? NullLog.Instance;
        _pause = pause ?? TimeSpan.FromSeconds(5);
        _replace = replace ?? ((path, bytes) => WriteWhole(path, bytes, replaces: true));
        _places =
        [
            new Place(paths.ConversationsDirectory, "", ConversationName),
            // Your own name in friends (profile.json) stays open: there is nothing of anyone else in it.
            new Place(paths.FriendsDirectory, "", name => Listed(name, "friends.json", "messages.json")),
            new Place(paths.OnlineFriendsDirectory, "Online/", name => Listed(name, "messages.json", "read.json", "checked.json", "seen.json")),
        ];
    }

    private static string? ConversationName(string name) =>
        name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(name[..^5], "D", out var id) ? id.ToString("D").ToUpperInvariant() + ".json" : null;

    private static string? Listed(string name, params string[] names) => names.FirstOrDefault(listed => listed.Equals(name, StringComparison.OrdinalIgnoreCase));

    // ---------------------------------------------------------------- reading

    /// <param name="parse">Makes something of the text. Null, or a JSON error, means it is damaged.</param>
    public SealedLoad<T> Load<T>(string path, Func<string, T?> parse) where T : class
    {
        lock (_gate)
        {
            if (_waiting.TryGetValue(path, out var unsaved) && Parsed(unsaved, parse) is { } kept) return new SealedLoad<T>(SealedState.Found, kept);
            var onDisk = Opened(path);
            if (onDisk.Value is not { } bytes) return new SealedLoad<T>(onDisk.State);
            // An editor may have put a mark of its own before an open file.
            if (Parsed(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'), parse) is { } value) return new SealedLoad<T>(SealedState.Found, value);
            return new SealedLoad<T>(SetAside(path) ? SealedState.SetAside : SealedState.NotNow);
        }
    }

    private static T? Parsed<T>(string text, Func<string, T?> parse) where T : class
    {
        try { return parse(text); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or ArgumentException or NotSupportedException or OverflowException) { return null; }
    }

    /// <summary>The files Thambi wrote in a folder. Null when the folder can't be read right now.</summary>
    public IReadOnlyList<string>? Files(string folder)
    {
        if (PlaceAt(folder) is not { } place || Names(folder) is not { } names) return null;
        return names.Select(place.Ours).OfType<string>().Distinct().Select(name => Path.Combine(folder, name)).ToArray();
    }

    /// <summary>The names of files that were moved aside in a folder.</summary>
    public IReadOnlyList<string> SetAsideNames(string folder) =>
        (Names(folder) ?? []).Where(name => name.Contains(".json.bad-", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();

    // ---------------------------------------------------------------- saving

    /// <summary>False when it did not reach the disk. Then it waits in memory and goes with the next save.</summary>
    public bool Save(string path, string text)
    {
        lock (_gate)
        {
            if (_isClosed) return false;
            _waiting[path] = text;
            WriteWaiting();
            return !_waiting.ContainsKey(path);
        }
    }

    /// <summary>True when the newest save of this file is on the disk. One that waits is tried once more.</summary>
    public bool IsSaved(string path)
    {
        lock (_gate)
        {
            if (_waiting.ContainsKey(path)) WriteWaiting();
            return !_waiting.ContainsKey(path);
        }
    }

    /// <summary>Removes a file, and what was moved aside under its name. False when something is still there.</summary>
    public bool Delete(string path)
    {
        lock (_gate)
        {
            _waiting.Remove(path);
            _known.Remove(path);
            var name = Path.GetFileName(path);
            return DeleteWhere(Path.GetDirectoryName(path) ?? "", other =>
                other.Equals(name, StringComparison.OrdinalIgnoreCase) || other.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Removes every file Thambi wrote in a folder, also those it could not open. False when something is still there.</summary>
    public bool DeleteAll(string folder)
    {
        lock (_gate)
        {
            if (PlaceAt(folder) is not { } place) return false;
            foreach (var path in _waiting.Keys.Where(path => PlaceAt(Path.GetDirectoryName(path)) == place).ToArray()) _waiting.Remove(path);
            return DeleteWhere(folder, name => IsRelated(place, name));
        }
    }

    /// <summary>Before quitting: one more try for what is still only in memory.</summary>
    public void Finish()
    {
        lock (_gate)
        {
            _askAgainAt = long.MinValue;
            WriteWaiting();
        }
    }

    /// <summary>"Erase everything": deletes the key. From here on no file is written and no key is made, however late a save comes.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _isClosed = true;
            _key = null;
            _waiting.Clear();
            _keys.Delete();
        }
    }

    /// <summary>The student gave up on a key that Windows won't open any more (Windows was installed
    /// again, say). Every sealed file and the key are kept under other names, and a new key can be made.</summary>
    public bool StartAgain()
    {
        lock (_gate)
        {
            // Not when it can be read after all.
            if (_isClosed || _key is not null || _keys.Look() is SealingKey.Found) return false;
            if (!SetAllSealedAside()) return false;
            _keys.SetAside();
            _askAgainAt = long.MinValue;
            WriteWaiting();
            return true;
        }
    }

    // ---------------------------------------------------------------- old files

    /// <summary>Seals the open files older versions left, one at a time so nobody waits long. Stops at the
    /// first that doesn't work (a full disk, a key that can't be read): the next launch goes on. Not for the window's thread.</summary>
    public void SealOldFiles()
    {
        foreach (var place in _places)
            foreach (var name in Names(place.Folder) ?? [])
            {
                var isDone = true;
                lock (_gate)
                {
                    if (_isClosed) return;
                    if (place.Ours(name) is { } ours) isDone = SealIfOpen(Path.Combine(place.Folder, ours));
                    else if (IsRelated(place, name) && name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) DeleteLeftover(Path.Combine(place.Folder, name));
                }
                if (!isDone) return;
            }
    }

    /// <summary>False when it should have been sealed and could not be.</summary>
    private bool SealIfOpen(string path)
    {
        if (_waiting.ContainsKey(path)) return true;
        string text;
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (SealedFile.IsSealed(bytes)) return true;
            text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
            using var json = JsonDocument.Parse(text);
        }
        // A damaged one is left to whoever loads it: that is where the student is told.
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { return true; }
        return Write(path, text);
    }

    /// <summary>Half a file from a save that was cut off. An hour, in case a second copy of Thambi is saving.</summary>
    private static void DeleteLeftover(string path)
    {
        try { if (File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddHours(-1)) File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* the next launch tries again */ }
    }

    // ---------------------------------------------------------------- with the lock held

    /// <summary>What a file on the disk holds, opened.</summary>
    private SealedLoad<byte[]> Opened(string path)
    {
        if (_isClosed) return new SealedLoad<byte[]>(SealedState.NotNow);
        var onDisk = Bytes(path);
        if (onDisk.Value is not { } bytes) return onDisk;
        if (SealedFile.IsSealed(bytes))
        {
            switch (Key())
            {
                case SealingKey.Found key when SealedFile.Open(bytes, key.Bytes, NameOf(path)) is { } plain:
                    onDisk = new SealedLoad<byte[]>(SealedState.Found, plain);
                    break;
                case SealingKey.Unavailable:
                    return new SealedLoad<byte[]>(SealedState.NotNow);
                default:
                    return new SealedLoad<byte[]>(SetAside(path) ? SealedState.SetAside : SealedState.NotNow);
            }
        }
        _known.Add(path);
        return onDisk;
    }

    /// <summary>A file as it is on the disk. One that is there and can't be read, also not a moment later, is moved aside.</summary>
    private SealedLoad<byte[]> Bytes(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return new SealedLoad<byte[]>(SealedState.Found, File.ReadAllBytes(path)); }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return new SealedLoad<byte[]>(SealedState.Missing); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (attempt < 3) { Thread.Sleep(50); continue; }
                // A virus scanner or a backup has it open. That is not the file's fault.
                if (error.HResult is SharingViolation or LockViolation) return new SealedLoad<byte[]>(SealedState.NotNow);
                return new SealedLoad<byte[]>(SetAside(path) ? SealedState.SetAside : SealedState.NotNow);
            }
        }
    }

    private bool SetAside(string path)
    {
        _known.Remove(path);
        return DataFiles.MoveAside(path, "A saved conversation or list of messages", _log);
    }

    private void WriteWaiting()
    {
        foreach (var (path, text) in _waiting.ToArray())
            if (Write(path, text)) _waiting.Remove(path);
    }

    private bool Write(string path, string text)
    {
        if (_isClosed) return false;
        if (!_known.Contains(path) && Opened(path).State == SealedState.NotNow) return false;
        if (Key(forWriting: true) is not SealingKey.Found key) return false;
        try
        {
            _replace(path, SealedFile.Seal(Encoding.UTF8.GetBytes(text), key.Bytes, NameOf(path)));
            _known.Add(path);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"A conversation or messages could not be saved: {error.GetType().Name}");
            return false;
        }
    }

    /// <summary>The key for opening a file. For writing, one is made when there is none, and it is made sure
    /// that the store still has it: what is sealed with a key nobody keeps is lost at the next launch.</summary>
    private SealingKey Key(bool forWriting = false)
    {
        SealingKey opened = _key is null ? new SealingKey.Unavailable() : new SealingKey.Found(_key);
        if (_key is not null && !forWriting) return opened;
        if (Environment.TickCount64 < _askAgainAt) return opened;
        var answer = _keys.Look();
        if (answer is SealingKey.Missing)
        {
            if (!forWriting) return answer;
            if (_key is null && !SetAllSealedAside()) return new SealingKey.Unavailable();
            _keys.Add(_key ?? RandomNumberGenerator.GetBytes(SealedFile.KeyBytes));
            // What the store holds now is the key, also when another copy of Thambi was quicker.
            answer = _keys.Look();
        }
        if (answer is SealingKey.Found { Bytes.Length: SealedFile.KeyBytes } found)
        {
            _key = found.Bytes;
            return found;
        }
        _askAgainAt = Environment.TickCount64 + (long)_pause.TotalMilliseconds;
        // Refused since it was read: the key is still there, so the one in memory is right.
        return answer is SealingKey.Unavailable ? opened : new SealingKey.Unavailable();
    }

    /// <summary>No sealed file can be opened again. False when one could not be moved.</summary>
    private bool SetAllSealedAside()
    {
        foreach (var place in _places)
        {
            if (Names(place.Folder) is not { } names) return false;
            foreach (var name in names.Select(place.Ours).OfType<string>().Distinct())
            {
                var path = Path.Combine(place.Folder, name);
                var onDisk = Bytes(path);
                if (onDisk.State == SealedState.NotNow) return false;
                if (onDisk.Value is { } bytes && SealedFile.IsSealed(bytes) && !SetAside(path)) return false;
            }
        }
        return true;
    }

    // ---------------------------------------------------------------- the disk

    private Place? PlaceAt(string? folder) => _places.FirstOrDefault(place => place.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));

    /// <summary>The name that is sealed in with a file.</summary>
    private string NameOf(string path)
    {
        var name = Path.GetFileName(path);
        return PlaceAt(Path.GetDirectoryName(path)) is { } place && place.Ours(name) is { } ours
            ? place.Prefix + ours
            : throw new ArgumentException("This file is not on the list of sealed files.", nameof(path));
    }

    /// <summary>One of Thambi's files, one that was moved aside, or half of one.</summary>
    private static bool IsRelated(Place place, string name)
    {
        var end = name.IndexOf(".json", StringComparison.OrdinalIgnoreCase);
        return end >= 0 && place.Ours(name[..(end + 5)]) is not null;
    }

    /// <summary>The names in a folder: none when there is no such folder, null when it can't be read.</summary>
    private static string[]? Names(string folder)
    {
        try { return Directory.Exists(folder) ? Directory.GetFiles(folder).Select(path => Path.GetFileName(path)).ToArray() : []; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private bool DeleteWhere(string folder, Func<string, bool> isMeant)
    {
        if (Names(folder) is not { } names) return false;
        var isGone = true;
        foreach (var name in names.Where(isMeant))
        {
            try { File.Delete(Path.Combine(folder, name)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"A saved file could not be deleted: {error.GetType().Name}");
                isGone = false;
            }
        }
        return isGone;
    }

    /// <summary>Writes beside the file, makes sure it is all on the disk, and only then puts it in the file's
    /// place. If the power goes out in between, the old file is still whole.</summary>
    internal static void WriteWhole(string path, byte[] bytes, bool replaces)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (!File.ReadAllBytes(temporary).AsSpan().SequenceEqual(bytes)) throw new IOException("Not everything was written.");
            File.Move(temporary, path, replaces);
        }
        finally
        {
            if (File.Exists(temporary)) try { File.Delete(temporary); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
