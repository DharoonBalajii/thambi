using System.Text;
using Thambi.Core.Sync;
using Thambi.Services.Library;

namespace Thambi.Services.Cloud;

/// <summary>
/// Something on this PC was changed between the moment sync looked and the moment it wanted to write, or
/// another program has the file open. Nothing is written over it: the run ends and looks again.
/// </summary>
internal sealed class PhoneSyncChangedMeanwhile() : Exception("Changed meanwhile");

/// <summary>What was done to the files, for the library's list. Names of files, without a folder.</summary>
internal sealed class PhoneSyncNoteChanges
{
    /// <summary>Files with new text, and what each was called before when it was there already.</summary>
    public List<(string Name, string? Before)> Written { get; } = [];
    public List<string> Removed { get; } = [];

    /// <summary>Titles that could not be used, and the ones that were used instead.</summary>
    public Dictionary<string, string> OtherNames { get; } = [];
}

/// <summary>
/// The Notes folder as sync reads and changes it. A note is only ever replaced as a whole: the new text is
/// written beside it first and then takes its place, so when anything fails (the disk is full, a file is
/// locked) the note that was there is still there. Used by one run at a time.
/// </summary>
internal sealed class PhoneSyncNotes
{
    private const string Unfinished = ".thambi-sync-";
    private const string Ending = ".md";
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Text is null when the file can't be read, or is no note.</summary>
    private sealed record Seen(string Path, DateTime Modified, long Bytes, string? Text);

    private readonly string _folder;
    private readonly Action<string> _delete;

    /// <summary>By title. Files that did not change are not read again.</summary>
    private Dictionary<string, Seen> _seen = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="delete">Moves a file to the Recycle Bin.</param>
    public PhoneSyncNotes(string folder, Action<string> delete)
    {
        _folder = folder;
        _delete = delete;
        try
        {
            // Left behind when Thambi was stopped in the middle of a change. The notes themselves are whole.
            if (Directory.Exists(folder))
                foreach (var file in Directory.GetFiles(folder, Unfinished + "*")) File.Delete(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* They are no notes, and stay out of the way. */ }
    }

    public bool Exists => Directory.Exists(_folder);

    /// <summary>What the last <see cref="Perform"/> did, also when it could not do everything.</summary>
    public PhoneSyncNoteChanges Changes { get; private set; } = new();

    // ---------------------------------------------------------------- reading

    /// <summary>
    /// Every note, or null when that can't be said for sure: the folder can't be read, or a note that both
    /// sides know is there but can't be read. A note must not look deleted because of that. A file that
    /// was never sent and can't be read is only left out.
    /// </summary>
    /// <param name="known">Titles both sides know.</param>
    /// <param name="isBeingEdited">Asked with the file's whole path.</param>
    public IReadOnlyList<SyncNote>? Read(IReadOnlySet<string> known, Func<string, bool> isBeingEdited)
    {
        if (!Exists)
        {
            if (known.Count > 0) return null;
            return [];
        }
        if (!Look()) return null;
        var notes = new List<SyncNote>();
        foreach (var (title, file) in _seen)
        {
            if (file.Text is { } text) notes.Add(new SyncNote(title, text, SyncTime.Milliseconds(new DateTimeOffset(file.Modified)), isBeingEdited(file.Path)));
            else if (known.Contains(title)) return null;
        }
        return notes.OrderBy(note => note.Title, StringComparer.Ordinal).ToList();
    }

    private bool Look()
    {
        var now = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var file in new DirectoryInfo(_folder).EnumerateFiles("*" + Ending))
            {
                var title = file.Name[..^Ending.Length];
                var (modified, bytes) = (file.LastWriteTimeUtc, file.Length);
                if (_seen.TryGetValue(title, out var before) && before.Text is not null && before.Path == file.FullName && before.Modified == modified && before.Bytes == bytes)
                {
                    now[title] = before;
                    continue;
                }
                // A link is not followed: it could point at any file on this PC.
                var isNote = !file.Attributes.HasFlag(FileAttributes.ReparsePoint) && bytes <= StudyLibraryStore.MaximumNoteBytes;
                now[title] = new Seen(file.FullName, modified, bytes, isNote ? TextOf(file.FullName) : null);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
        _seen = now;
        return true;
    }

    /// <summary>
    /// Null when it can't be read, or is not text: with signs put in for what makes no sense it would look
    /// changed, and could take the place of the real one.
    /// </summary>
    private static string? TextOf(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes is [0xEF, 0xBB, 0xBF, ..]) return Strict.GetString(bytes, 3, bytes.Length - 3);
            // Notepad can save as UTF-16, and says so at the start.
            using var reader = new StreamReader(new MemoryStream(bytes), Strict, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException) { return null; }
    }

    // ---------------------------------------------------------------- changing

    /// <summary>
    /// Carries out the actions that are about notes, in their order. All new texts are on the disk before the
    /// first note changes. Gives back the titles that could not be used, with the ones used instead. When it
    /// throws, no note was lost and all of it may come again.
    /// </summary>
    public IReadOnlyDictionary<string, string> Perform(IReadOnlyList<SyncAction> actions)
    {
        var changes = Changes = new PhoneSyncNoteChanges();
        var ready = new string?[actions.Count];
        try
        {
            for (var i = 0; i < actions.Count; i++)
            {
                switch (actions[i])
                {
                    case SyncAction.WriteNote write:
                        if (write.Replacing is { } old) CheckUntouched(old);
                        ready[i] = Prepare(write.Title, write.Text);
                        break;
                    case SyncAction.KeepCopy copy:
                        ready[i] = Prepare(copy.Title, copy.Text);
                        break;
                    case SyncAction.TrashNote trash:
                        CheckUntouched(trash.Title);
                        break;
                }
            }
            for (var i = 0; i < actions.Count; i++)
            {
                switch (actions[i])
                {
                    case SyncAction.WriteNote { Replacing: { } old } write when _seen.ContainsKey(old):
                        Replace(ready[i]!, old, write.Title, changes);
                        break;
                    case SyncAction.WriteNote write:
                        var used = Put(ready[i]!, write.Title);
                        if (used != write.Title) changes.OtherNames[write.Title] = used;
                        changes.Written.Add((used + Ending, null));
                        break;
                    case SyncAction.KeepCopy copy:
                        changes.Written.Add((Put(ready[i]!, copy.Title) + Ending, null));
                        break;
                    case SyncAction.TrashNote trash:
                        Trash(trash.Title, changes);
                        break;
                }
            }
            return changes.OtherNames;
        }
        finally
        {
            foreach (var file in ready)
                if (file is not null && File.Exists(file)) try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>The new text first and then the new name, so that the note is whole at every moment.</summary>
    private void Replace(string ready, string old, string title, PhoneSyncNoteChanges changes)
    {
        CheckUntouched(old);
        var file = _seen[old].Path;
        var name = Path.GetFileName(file);
        File.Move(ready, file, overwrite: true);
        _seen.Remove(old);
        if (title == old)
        {
            changes.Written.Add((name, name));
            return;
        }
        var renamed = PathOf(title);
        try
        {
            File.Move(file, renamed, overwrite: false);
            changes.Written.Add((Path.GetFileName(renamed), name));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Something that is not a note of both sides has the name.
            changes.OtherNames[title] = name[..^Ending.Length];
            changes.Written.Add((name, name));
        }
    }

    private void Trash(string title, PhoneSyncNoteChanges changes)
    {
        CheckUntouched(title);
        var file = _seen.TryGetValue(title, out var seen) ? seen.Path : PathOf(title);
        if (File.Exists(file)) _delete(file);
        _seen.Remove(title);
        changes.Removed.Add(Path.GetFileName(file));
    }

    /// <summary>
    /// Puts a new file under this name, or under the next free one when something else has got it meanwhile.
    /// A file that is there is never written over.
    /// </summary>
    private string Put(string ready, string title)
    {
        for (var number = 1; ; number++)
        {
            var name = number == 1 ? title : $"{title} {number}";
            var file = PathOf(name);
            try
            {
                File.Move(ready, file, overwrite: false);
                return name;
            }
            catch (IOException) when (number < 200 && (File.Exists(file) || Directory.Exists(file))) { }
        }
    }

    private string Prepare(string title, string text)
    {
        // A note with nothing in it keeps its heading, so that it can be found and opened here. It is sent
        // in the same words either way.
        if (SyncText.IsBlank(text)) text = SyncNotes.Document(title, text);
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, Unfinished + Guid.NewGuid().ToString("N"));
        File.WriteAllText(file, text, Strict);
        return file;
    }

    /// <summary>The note is as it was read, and no other program has it open: Windows would refuse halfway then.</summary>
    private void CheckUntouched(string title)
    {
        if (!_seen.TryGetValue(title, out var before)) return;
        var now = new FileInfo(before.Path);
        if (!now.Exists || now.LastWriteTimeUtc != before.Modified || now.Length != before.Bytes) throw new PhoneSyncChangedMeanwhile();
        try { new FileStream(before.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(); }
        catch (IOException) { throw new PhoneSyncChangedMeanwhile(); }
    }

    /// <summary>Titles are made by SyncNotes.FileTitle. One that would lead out of the folder is no title.</summary>
    private string PathOf(string title)
    {
        var name = title + Ending;
        var path = Path.Combine(_folder, name);
        if (Path.GetFileName(path) != name) throw new IOException("Not a file name");
        return path;
    }
}
