using Thambi.Core;
using Thambi.Core.Library;
using Thambi.Core.Notes;
using Thambi.Core.Study;

namespace Thambi.Services.Library;

/// <summary>One line in the list of notes.</summary>
public sealed record NoteSummary(Guid Id, string Title, DateTimeOffset SavedAt, string FirstWords);

/// <summary>A note opened in the editor. The text is without the title.</summary>
public sealed record OpenNote(Guid Id, string Title, string Text, string FilePath);

/// <summary>
/// The student's notes: Markdown files in the Notes folder, listed in the library so that questions
/// find them (NotesPage.swift and saveNote in StudyLibraryStore.swift). This is a view on the
/// library; it keeps nothing of its own.
/// </summary>
/// <param name="delete">How a file is deleted. On Windows it goes to the Recycle Bin. Throws IOException or UnauthorizedAccessException when it can't.</param>
public sealed class NotesStore(StudyLibraryStore library, IThambiLog? log = null, Action<string>? delete = null)
{
    private readonly IThambiLog _log = log ?? NullLog.Instance;
    private readonly Action<string> _delete = delete ?? File.Delete;

    /// <summary>Any change to the library, so also one to the notes. Raised on the thread that made it.</summary>
    public event Action? Changed
    {
        add => library.Changed += value;
        remove => library.Changed -= value;
    }

    /// <summary>The newest first. With a query, those that hold every word of it in the title or the text.</summary>
    public IReadOnlyList<NoteSummary> List(string query = "")
    {
        var words = ReadableText.Comparable(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var texts = library.Passages(null, null).Where(p => p.Material.Kind == MaterialKind.Note).ToLookup(p => p.Material.Id, p => p.Passage.Text);
        return library.Materials.Where(m => m.Kind == MaterialKind.Note)
            .Where(note =>
            {
                if (words.Length == 0) return true;
                var text = ReadableText.Comparable(note.Title + " " + string.Join(' ', texts[note.Id]));
                return words.All(word => ReadableText.Contains(text, word));
            })
            .OrderByDescending(note => note.AddedAt)
            .Select(note => new NoteSummary(note.Id, note.Title, note.AddedAt, NoteFileRules.FirstWords(texts[note.Id].FirstOrDefault() ?? "")))
            .ToArray();
    }

    /// <summary>Null when the file is gone or can't be read. Never an empty text instead: saving that would lose the note.</summary>
    public OpenNote? Open(Guid id)
    {
        if (Document(id) is not { } document || library.Materials.FirstOrDefault(m => m.Id == id) is not { } note || library.NoteFile(id) is not { } path) return null;
        return new OpenNote(id, note.Title, NoteFileRules.Body(document), path);
    }

    /// <summary>The title as the list has it, or null when there is no such note.</summary>
    public string? TitleOf(Guid id) => library.Materials.FirstOrDefault(m => m.Id == id && m.Kind == MaterialKind.Note)?.Title;

    /// <summary>Its Markdown file, or null when that is gone.</summary>
    public string? FileOf(Guid id) => library.NoteFile(id);

    /// <summary>Another program changed the file: questions find what is in it now.</summary>
    public void ChangedOnDisk(Guid id, string document)
    {
        try { library.NoteChangedOnDisk(id, document); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"A changed note could not be read in again: {error.GetType().Name}"); }
    }

    /// <summary>The whole Markdown file, title and all, to copy or to save elsewhere. Null when it is gone.</summary>
    public string? Document(Guid id)
    {
        if (library.NoteFile(id) is not { } path) return null;
        try { return File.ReadAllText(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"A note could not be read: {error.GetType().Name}");
            return null;
        }
    }

    /// <summary>
    /// Saves a new note, or one that was opened under its <paramref name="id"/>. Its id stays the same
    /// however often it is saved or renamed. Null when the file could not be written: keep the text on the page then.
    /// </summary>
    public Guid? Save(string title, string text, Guid? id = null)
    {
        var name = string.IsNullOrWhiteSpace(title) ? NoteFileRules.UntitledTitle : title.Trim();
        try
        {
            var path = library.SaveNote(name, NoteFileRules.Document(name, text), id);
            return id ?? library.Materials.LastOrDefault(m => m.Kind == MaterialKind.Note && m.SourcePath == path)?.Id;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"A note could not be saved: {error.GetType().Name}");
            return null;
        }
    }

    /// <summary>Deletes the note and its Markdown file. False when the file could not be deleted; the note stays then.</summary>
    public bool Delete(Guid id)
    {
        // Two entries can name one file (a list from a Mac, or a file that was deleted by hand and written
        // again). The file goes with the last of them.
        if (library.NoteFile(id) is { } shared
            && library.Materials.Any(other => other.Id != id && string.Equals(library.NoteFile(other.Id), shared, StringComparison.OrdinalIgnoreCase)))
        {
            library.Remove(id);
            return true;
        }
        try
        {
            if (library.NoteFile(id) is { } path) _delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"A note could not be deleted: {error.GetType().Name}");
            return false;
        }
        library.Remove(id);
        return true;
    }
}
