using Thambi.Core;
using Thambi.Core.Library;
using Thambi.Core.Notes;

namespace Thambi.Services.Library;

/// <summary>The note in the editor, as it is typed. Text has "\n" at the end of its lines.</summary>
/// <param name="Sheet">Another number each time the text comes from somewhere else than the keyboard: another note, or its file was changed.</param>
/// <param name="Id">Null for a new note that was never saved.</param>
/// <param name="IsEdited">Something was typed that is not in the file yet.</param>
public sealed record NoteOnDesk(int Sheet, Guid? Id, string Title, string Text, bool IsEdited);

/// <summary>
/// Holds the note being written, so that it doesn't depend on a page: what is typed is here from the
/// first key, and stays until it is in the file. Leaving the page, closing the window, a full disk or
/// a name that is taken lose nothing. A note is only put away for another one once it is saved.
/// </summary>
public sealed class NoteDesk(NotesStore notes, IThambiLog? log = null)
{
    public const string CouldNotSave = "This note couldn't be saved yet, so it stays open here. Check there is free space, then try again.";
    public const string WrittenNotSaved = "The notes Thambi wrote couldn't be saved yet. Check there is free space. Thambi keeps them and tries again.";
    public const string FileIsGone = "The file of this note is gone. It may have been moved or deleted in File Explorer.";
    public const string CouldNotDelete = "This note couldn't be deleted. Close it in other programs, then try again.";

    private readonly IThambiLog _log = log ?? NullLog.Instance;
    /// <summary>One save at a time. Taken before <see cref="_gate"/>, never while holding it.</summary>
    private readonly object _saving = new();
    private readonly object _gate = new();
    private readonly List<(string Title, string Text)> _waiting = [];
    private NoteOnDesk? _current;
    /// <summary>The file as it was when it was last read or written here.</summary>
    private string? _onDisk;
    private int _sheet;

    /// <summary>Raised on the thread that made the change; a save can run in the background.</summary>
    public event Action? Changed;

    /// <summary>The note in the editor, or null.</summary>
    public NoteOnDesk? Current { get { lock (_gate) return _current; } }

    /// <summary>Why the last thing asked for didn't work, for the student. Null when all is well.</summary>
    public string? Problem { get; private set; }

    /// <summary>Something the student should know that is no problem, or null.</summary>
    public string? Message { get; private set; }

    /// <summary>Something typed, or written by Thambi, is only in memory.</summary>
    public bool HasUnsaved { get { lock (_gate) return _waiting.Count > 0 || (_current is { IsEdited: true } note && !IsBlank(note)); } }

    /// <summary>Whether something was typed into the note of this file that is not in the file yet. Send to my phone leaves such a note alone.</summary>
    public bool IsEditing(string file) =>
        Current is { IsEdited: true, Id: { } id } && notes.FileOf(id) is { } open
        // All notes are in one folder, so the name says which one it is.
        && string.Equals(Path.GetFileName(open), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- opening

    /// <summary>Puts a note in the editor, after saving the one that is there. False when that one could not be saved (it stays), or the file is gone.</summary>
    public bool Open(Guid id)
    {
        var isOpen = false;
        lock (_saving)
        {
            if (Current?.Id == id)
            {
                LookAtDisk();
                return true;
            }
            while (!isOpen)
            {
                if (!Save()) return false;
                if (notes.Document(id) is not { } document)
                {
                    lock (_gate) (Problem, Message) = (FileIsGone, null);
                    break;
                }
                isOpen = Put(id, notes.TitleOf(id) ?? NoteFileRules.UntitledTitle, NoteFileRules.Body(document), document);
            }
        }
        Changed?.Invoke();
        return isOpen;
    }

    /// <summary>An empty note, after saving the one that is there. It becomes a file once something is typed.</summary>
    public bool New()
    {
        lock (_saving)
        {
            do
            {
                if (!Save()) return false;
            }
            while (!Put(null, "", "", null));
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>False when a key was pressed since the note that is there was saved: then that comes first again.</summary>
    private bool Put(Guid? id, string title, string text, string? onDisk)
    {
        lock (_gate)
        {
            if (_current is { IsEdited: true } note && !IsBlank(note)) return false;
            _current = new NoteOnDesk(++_sheet, id, title, text, IsEdited: false);
            _onDisk = onDisk;
            (Problem, Message) = (null, null);
            return true;
        }
    }

    // ---------------------------------------------------------------- typing and saving

    /// <summary>Called with every key. Nothing is written yet, and <see cref="Changed"/> is not raised: the editor shows it already.</summary>
    /// <param name="sheet">The note this was typed into. One that is no longer open is left alone.</param>
    public void Edit(int sheet, string title, string text)
    {
        var plain = text.Replace("\r\n", "\n").Replace('\r', '\n');
        lock (_gate)
        {
            if (_current is not { } note || note.Sheet != sheet || (note.Title == title && note.Text == plain)) return;
            _current = note with { Title = title, Text = plain, IsEdited = true };
        }
    }

    /// <summary>Writes what was typed to the file. True when nothing is left that is only in memory.</summary>
    public bool Save()
    {
        bool saved;
        lock (_saving)
        {
            if (!HasUnsaved) return true;
            saved = SaveWaiting();
            if (Current is { IsEdited: true } note && !IsBlank(note)) saved = Save(note) && saved;
        }
        Changed?.Invoke();
        return saved;
    }

    /// <summary>Everything that is only in memory, as Markdown, to copy when it can't be saved.</summary>
    public string UnsavedText()
    {
        lock (_gate)
        {
            var parts = _waiting.Select(note => NoteFileRules.Document(note.Title, note.Text)).ToList();
            if (_current is { IsEdited: true } note && !IsBlank(note))
                parts.Add(NoteFileRules.Document(string.IsNullOrWhiteSpace(note.Title) ? NoteFileRules.UntitledTitle : note.Title.Trim(), note.Text));
            return string.Join("\n\n", parts.Select(part => part.TrimEnd()));
        }
    }

    private bool Save(NoteOnDesk note)
    {
        // Another program changed the file since it was read here: both are kept, and this one becomes a note of its own.
        var isConflict = note.Id is { } known && _onDisk is { } before && notes.Document(known) is { } now && now != before;
        var title = isConflict ? (string.IsNullOrWhiteSpace(note.Title) ? NoteFileRules.UntitledTitle : note.Title.Trim()) + ", your version" : note.Title;
        var titleBefore = note.Id is { } old ? notes.TitleOf(old) : null;
        if (notes.Save(title, note.Text, isConflict ? null : note.Id) is not { } id)
        {
            lock (_gate) (Problem, Message) = (CouldNotSave, null);
            return false;
        }
        var document = notes.Document(id);
        var savedTitle = notes.TitleOf(id) ?? title;
        var isRenamed = savedTitle != titleBefore && savedTitle != StudyLibrary.DisplayTitle(NoteFileRules.FileName(string.IsNullOrWhiteSpace(title) ? NoteFileRules.UntitledTitle : title) + ".md");
        lock (_gate)
        {
            _onDisk = document;
            // More may have been typed while it was being written: that is still to be saved.
            if (_current is { } current && current.Sheet == note.Sheet)
                _current = current with
                {
                    Id = id,
                    Title = isConflict && current.Title == note.Title ? savedTitle : current.Title,
                    IsEdited = current.Title != note.Title || current.Text != note.Text,
                };
            Problem = _waiting.Count > 0 ? WrittenNotSaved : null;
            Message = isConflict ? $"Another program changed this note while you were writing. Both are kept: yours is now \u201C{savedTitle}\u201D."
                : isRenamed ? $"Another note has this name, so this one is saved as \u201C{savedTitle}\u201D."
                : Message;
        }
        return true;
    }

    /// <summary>A new note nobody typed anything into is not kept.</summary>
    private static bool IsBlank(NoteOnDesk note) => !NoteFileRules.IsWorthSaving(note.Title + note.Text, isNew: note.Id is null);

    // ---------------------------------------------------------------- notes Thambi wrote

    /// <summary>
    /// Notes the student asked Thambi for go into the list at once. The note in the editor stays: the
    /// page opens the new one when that disturbs nobody. Null when it could not be written; it is
    /// tried again with every save.
    /// </summary>
    public Guid? AddWritten(string markdown)
    {
        var (title, text) = NoteFileRules.FromWritten(markdown);
        Guid? id;
        lock (_saving)
        {
            id = notes.Save(title, text);
            if (id is null)
                lock (_gate)
                {
                    _waiting.Add((title, text));
                    (Problem, Message) = (WrittenNotSaved, null);
                }
        }
        Changed?.Invoke();
        return id;
    }

    private bool SaveWaiting()
    {
        while (true)
        {
            (string Title, string Text) next;
            lock (_gate)
            {
                if (_waiting.Count == 0) return true;
                next = _waiting[0];
            }
            if (notes.Save(next.Title, next.Text) is null)
            {
                lock (_gate) Problem = WrittenNotSaved;
                return false;
            }
            lock (_gate)
            {
                _waiting.RemoveAt(0);
                if (_waiting.Count == 0) Problem = null;
            }
        }
    }

    // ---------------------------------------------------------------- the file

    /// <summary>
    /// Another program may have changed the file. A note nobody is typing in is shown as it is now;
    /// one with unsaved typing is left alone, and <see cref="Save()"/> keeps both.
    /// </summary>
    public void LookAtDisk()
    {
        Guid id;
        string? document;
        lock (_saving)
        {
            if (Current is not { Id: { } open, IsEdited: false } note) return;
            id = open;
            document = notes.Document(id);
            if (document is null || document == _onDisk) return;
            lock (_gate)
            {
                // A key was pressed in between.
                if (_current is not { IsEdited: false }) return;
                _onDisk = document;
                _current = note with { Sheet = ++_sheet, Title = notes.TitleOf(id) ?? note.Title, Text = NoteFileRules.Body(document) };
            }
        }
        notes.ChangedOnDisk(id, document);
        Changed?.Invoke();
    }

    /// <summary>Deletes a note, or the new one that was never saved (null). What was typed last is written first, so that the Recycle Bin has all of it.</summary>
    public bool Delete(Guid? id)
    {
        var deleted = false;
        lock (_saving)
        {
            var isOpen = Current is { } note && note.Id == id;
            if (id is { } known)
            {
                if (isOpen) Save();
                // Another program had changed it, and what was typed is a note of its own now. The message says so; nothing is deleted yet.
                if (isOpen && Current?.Id != known) return false;
                deleted = notes.Delete(known);
            }
            else deleted = isOpen;
            lock (_gate)
            {
                if (deleted && isOpen) (_current, _onDisk) = (null, null);
                (Problem, Message) = (deleted ? null : CouldNotDelete, null);
            }
        }
        if (!deleted) _log.Warn("A note could not be deleted");
        Changed?.Invoke();
        return deleted;
    }

    /// <summary>The student read it. What is still not saved stays said.</summary>
    public void DismissMessage()
    {
        lock (_gate)
        {
            Message = null;
            if (!HasUnsaved) Problem = null;
        }
        Changed?.Invoke();
    }
}
