using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Thambi.Core;
using Thambi.Core.Study;
using Thambi.Core.Library;
using Thambi.Core.Notes;
using Thambi.Services.Storage;

namespace Thambi.Services.Library;

/// <summary>Progress of an import, for the Library page.</summary>
public sealed record ImportProgress(int Done, int Total, string CurrentFile);

/// <param name="WasStopped">The student stopped it. What was added until then is kept.</param>
public sealed record ImportResult(IReadOnlyList<StudyMaterial> Added, IReadOnlyList<(string File, string Reason)> Failed, bool WasStopped = false)
{
    /// <summary>Photos and scans in which this PC found nothing to read. They are in the list all the same, so that the AI can read them.</summary>
    public IReadOnlyList<StudyMaterial> WithoutText => Added.Where(material => material.PassageCount == 0).ToArray();
}

/// <summary>
/// The study library on disk (port of StudyLibraryStore.swift), in the Mac's own format so a
/// library copied from the Mac opens here: Library\materials.json and Library\passages\&lt;id&gt;.json.
/// The list is read at once, because the pages show it. The passages, which are many times larger, are read
/// off the UI thread, and whoever needs them that early waits for them.
/// Search runs on a snapshot index, made off the UI thread when it is first asked after a change. While
/// files are being added, questions are answered from the index of before.
/// </summary>
public sealed class StudyLibraryStore : IStudyLibrarySearch
{
    internal const string UnreadableKind = "this kind of file can't be read";

    private readonly string _directory;
    private readonly string _notesDirectory;
    private readonly MaterialReader _reader;
    private readonly Func<IReadOnlyList<string>> _memorySubjects;
    private readonly IMeaningEncoder? _meaning;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private List<StudyMaterial> _materials = [];
    private Dictionary<Guid, IReadOnlyList<StudyPassage>> _passages = [];
    /// <summary>Counts the changes to the passages. The index was made for <see cref="_indexVersion"/>.</summary>
    private int _version;
    private int _indexVersion;
    private StudyLibrary.SearchIndex _index = new([]);
    /// <summary>One index is made at a time: a second question waits for it instead of making it again.</summary>
    private readonly object _indexGate = new();
    /// <summary>For the tests.</summary>
    internal int IndexesMade { get; private set; }
    /// <summary>Two files are added at a time: an older list must not be written over a newer one.</summary>
    private readonly object _saveGate = new();
    /// <summary>Held while the passages of a material are put together, written and taken over, so that two
    /// changes of the same one don't mix. Taken before <see cref="_gate"/>, which no writing to the disk holds
    /// up: the pages ask for that one.</summary>
    private readonly object _passagesGate = new();
    /// <summary>How many imports are running.</summary>
    private int _imports;
    /// <summary>Ends when the passages on the disk have been read. It never fails.</summary>
    private Task _loading = Task.CompletedTask;

    public StudyLibraryStore(string libraryDirectory, string notesDirectory, MaterialReader reader, Func<IReadOnlyList<string>> memorySubjects,
        IMeaningEncoder? meaning = null, IThambiLog? log = null)
    {
        _directory = libraryDirectory;
        _notesDirectory = notesDirectory;
        _reader = reader;
        _memorySubjects = memorySubjects;
        _meaning = meaning;
        _log = log ?? NullLog.Instance;
        Load();
        ListNotesLeftOut();
    }

    public event Action? Changed;

    public IReadOnlyList<StudyMaterial> Materials { get { lock (_gate) return _materials.ToArray(); } }
    public bool IsEmpty { get { lock (_gate) return _materials.Count == 0; } }
    public IReadOnlyList<string> Subjects { get { lock (_gate) return _materials.Select(m => m.Subject).Distinct().Order().ToArray(); } }

    private string MaterialsFile => Path.Combine(_directory, "materials.json");
    private string PassagesFile(Guid id) => Path.Combine(_directory, "passages", id.ToString("D").ToUpperInvariant() + ".json");

    // ---------------------------------------------------------------- search

    public Task<(IReadOnlyList<StudySource> Sources, bool IsRelevant)> FindSourcesAsync(string question, string? subject, int limit, CancellationToken cancellationToken, bool dropsWeakOnes = false)
    {
        if (IsEmpty) return Task.FromResult<(IReadOnlyList<StudySource>, bool)>(([], false));
        return Task.Run<(IReadOnlyList<StudySource>, bool)>(() =>
        {
            var (index, materials) = CurrentIndex();
            if (index.IsEmpty) return ([], false);
            IReadOnlySet<Guid>? allowed = subject is null ? null : materials.Values.Where(m => m.Subject == subject).Select(m => m.Id).ToHashSet();
            var questionMeaning = _meaning?.Encode([question]).FirstOrDefault() ?? [];
            var matches = StudyLibrary.Search(question, questionMeaning, index, allowed, limit);
            if (dropsWeakOnes) matches = StudyLibrary.WithoutWeakMatches(matches);
            return (StudyLibrary.Sources(matches, index, materials), StudyLibrary.MatchesAreRelevant(matches));
        }, cancellationToken);
    }

    /// <summary>
    /// The index for the passages as they are now. Making it reads every passage, so it is made once
    /// after a change, however many files that change added, and without holding up the pages.
    /// </summary>
    private (StudyLibrary.SearchIndex Index, Dictionary<Guid, StudyMaterial> Materials) CurrentIndex()
    {
        WaitForPassages();
        lock (_indexGate)
        {
            Dictionary<Guid, StudyMaterial> materials;
            StudyPassage[] passages;
            int version;
            lock (_gate)
            {
                materials = _materials.ToDictionary(m => m.Id);
                // An import changes the passages with every file. Making the index anew for each question
                // meanwhile would slow down both. The first files of a library are found at once, though.
                if (_indexVersion == _version || (_imports > 0 && !_index.IsEmpty)) return (_index, materials);
                version = _version;
                passages = _materials.SelectMany(m => _passages.GetValueOrDefault(m.Id) ?? []).ToArray();
            }
            var index = new StudyLibrary.SearchIndex(passages);
            IndexesMade++;
            lock (_gate)
            {
                _index = index;
                _indexVersion = version;
            }
            return (index, materials);
        }
    }

    /// <summary>So that the first question after a start or an import doesn't wait for it.</summary>
    private void MakeIndexSoon() => _ = MakeIndexAsync();

    private async Task MakeIndexAsync()
    {
        await _loading.ConfigureAwait(false);
        await Task.Run(() => { CurrentIndex(); }).ConfigureAwait(false);
    }

    /// <summary>Only in the first second after a start is there anything to wait for. Never call it with a lock held.</summary>
    private void WaitForPassages() => _loading.GetAwaiter().GetResult();

    /// <summary>Every passage of a subject or one material, in order, for quizzes and flashcards.</summary>
    public IReadOnlyList<(StudyMaterial Material, StudyPassage Passage)> Passages(string? subject, Guid? materialId)
    {
        WaitForPassages();
        lock (_gate)
            return _materials
                .Where(m => (subject is null || m.Subject == subject) && (materialId is null || m.Id == materialId))
                .SelectMany(m => (_passages.GetValueOrDefault(m.Id) ?? []).Select(p => (m, p)))
                .ToArray();
    }

    public string? SubjectMemoryFor(string? scope, IReadOnlyList<StudySource> sources)
    {
        var kept = _memorySubjects();
        var subject = scope is not null ? (kept.Contains(scope) ? scope : null)
            : sources.Count > 0 && kept.Contains(sources[0].Subject) ? sources[0].Subject : null;
        if (subject is null) return null;
        WaitForPassages();
        lock (_gate) return StudyLibrary.SubjectMemory(subject, _materials, _passages)?.Text;
    }

    // ---------------------------------------------------------------- adding and removing

    /// <summary>Adds single files. Without a subject, the name of the folder each is in.</summary>
    public Task<ImportResult> AddFilesAsync(IReadOnlyList<string> paths, string? subject, IProgress<ImportProgress>? progress, CancellationToken cancellationToken) =>
        AddAsync(paths.Select(path => new FileToAdd(path, subject ?? Path.GetFileName(Path.GetDirectoryName(path)) ?? "")).ToArray(), progress, cancellationToken);

    /// <summary>
    /// Reads and adds the files, two at a time: a folder of scans read all at once would fill the
    /// memory and make each of them slower. One damaged file costs only itself. Stopping doesn't
    /// throw; what was added until then is kept.
    /// </summary>
    public async Task<ImportResult> AddAsync(IReadOnlyList<FileToAdd> files, IProgress<ImportProgress>? progress, CancellationToken cancellationToken)
    {
        var outcomes = new (StudyMaterial? Material, string? Reason)[files.Count];
        var done = 0;
        var wasStopped = false;
        lock (_gate) _imports++;
        try
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, files.Count), new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = cancellationToken }, async (i, token) =>
            {
                progress?.Report(new ImportProgress(Volatile.Read(ref done), files.Count, Path.GetFileName(files[i].Path)));
                outcomes[i] = await AddOneAsync(files[i], token).ConfigureAwait(false);
                // After each file, so that a PC that is switched off in the middle keeps what is there.
                if (outcomes[i].Material is not null) Save();
                Interlocked.Increment(ref done);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { wasStopped = true; }
        finally { lock (_gate) _imports--; }
        if (!wasStopped) progress?.Report(new ImportProgress(files.Count, files.Count, ""));

        var added = outcomes.Where(outcome => outcome.Material is not null).Select(outcome => outcome.Material!).ToArray();
        var failed = outcomes.Select((outcome, i) => (File: Path.GetFileName(files[i].Path), outcome.Reason))
            .Where(outcome => outcome.Reason is not null).Select(outcome => (outcome.File, outcome.Reason!)).ToArray();
        if (added.Length > 0) MakeIndexSoon();
        _log.Info($"Library import: {added.Length} added, {failed.Length} failed{(wasStopped ? ", stopped" : "")}");
        return new ImportResult(added, failed, wasStopped);
    }

    /// <summary>The new material, or why there is none. Throws only when it is stopped.</summary>
    private async Task<(StudyMaterial? Material, string? Reason)> AddOneAsync(FileToAdd file, CancellationToken cancellationToken)
    {
        if (StudyLibrary.KindForFileExtension(Path.GetExtension(file.Path)) is not { } kind) return (null, UnreadableKind);
        MaterialText text;
        try { text = await _reader.ReadAsync(file.Path, kind, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (MaterialReadException error) { return (null, error.Reason); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return (null, "the file could not be opened"); }
        catch (Exception error)
        {
            // Damaged files fail in many ways (XmlException, InvalidDataException, Windows' own for a picture).
            _log.Warn($"A file could not be read: {error.GetType().Name}");
            return (null, "the file is damaged or can't be read");
        }
        // A photo or a scan without text stays, so that the AI can read it. In any other file there is nothing to find.
        if (kind is not (MaterialKind.Pdf or MaterialKind.Image) && text.PageTexts.All(string.IsNullOrWhiteSpace)) return (null, "no text was found in it");
        try { return (AddMaterial(file.Path, kind, StudyLibrary.DisplayTitle(Path.GetFileName(file.Path)), StudyLibrary.CleanedSubjectName(file.Subject), text), null); }
        catch (Exception error)
        {
            _log.Warn($"A material could not be saved: {error.GetType().Name}");
            return (null, "it could not be saved on this PC. Is the disk full?");
        }
    }

    /// <param name="keptId">The entry this one takes the place of. Cards and answers made from it keep pointing at it.</param>
    private StudyMaterial AddMaterial(string path, MaterialKind kind, string title, string subject, MaterialText text, Guid? keptId = null)
    {
        // Adding the same file again replaces the older copy, under its id: cards made from it keep their source.
        bool IsSameEntry(StudyMaterial other) => IsSamePath(other.SourcePath, path) && (other.Kind == MaterialKind.Note) == (kind == MaterialKind.Note);
        var known = keptId;
        lock (_gate) known ??= _materials.Find(IsSameEntry)?.Id;
        var id = known ?? Guid.NewGuid();
        var passages = new List<StudyPassage>();
        var hasPages = kind is MaterialKind.Pdf or MaterialKind.Slides;
        // The place in this list is the page a citation names, so it never gets shorter.
        var pageTexts = hasPages ? StudyLibrary.WithoutRepeatedEdges(text.PageTexts) : text.PageTexts;
        for (var page = 0; page < pageTexts.Count && passages.Count < StudyLibrary.MaximumPassagesPerMaterial; page++)
            foreach (var passage in StudyLibrary.Passages(pageTexts[page]))
                passages.Add(new StudyPassage(id, hasPages ? page + 1 : null, passage));
        if (_meaning is not null && passages.Count > 0)
        {
            var vectors = _meaning.Encode(passages.Select(p => p.Text).ToArray());
            passages = passages.Select((p, i) => p with { Meaning = i < vectors.Count ? vectors[i] : null }).ToList();
        }
        var material = new StudyMaterial
        {
            Id = id,
            Title = title,
            Subject = subject,
            Kind = kind,
            SourcePath = path,
            PageCount = text.PageTexts.Count,
            PassageCount = passages.Count,
            CharacterCount = passages.Sum(p => p.Text.Length),
            AddedAt = DateTimeOffset.UtcNow,
            PagesReadFromPictures = text.PagesReadFromPictures,
            LooksGarbled = kind is MaterialKind.Pdf or MaterialKind.Image
                && (passages.Count == 0 || StudyPageReading.LooksGarbled(string.Join(' ', passages.Take(12).Select(p => p.Text)))),
            LeftOutHiddenText = text.LeftOutHiddenText,
        };
        // Right after a start its old file may just be open, and Windows would not let it be replaced.
        if (known is not null) WaitForPassages();
        lock (_passagesGate)
        {
            // Before the list knows of it: when the disk is full nothing has changed.
            WritePassages(id, passages);
            lock (_gate)
            {
                foreach (var old in _materials.Where(m => m.Id != id && IsSameEntry(m)).Select(m => m.Id).ToList()) RemoveUnlocked(old);
                _materials.RemoveAll(m => m.Id == id);
                _materials.Add(material);
                _passages[id] = passages;
                _version++;
            }
        }
        return material;
    }

    /// <summary>
    /// Puts what the AI read from pictures of pages in place of what was known of those pages
    /// (PageReader); the other pages stay as they are. False when the material is no longer there.
    /// Throws when the text can't be written, and then nothing has changed.
    /// </summary>
    /// <param name="pages">Page numbers, from 1, and their text. A photo is page 1.</param>
    public bool ReplacePages(Guid id, IReadOnlyDictionary<int, string> pages)
    {
        bool hasPages;
        lock (_gate)
        {
            if (_materials.Find(m => m.Id == id) is not { } material) return false;
            hasPages = material.Kind == MaterialKind.Pdf;
        }
        var fresh = pages.SelectMany(page => StudyLibrary.Passages(page.Value).Select(text => new StudyPassage(id, hasPages ? page.Key : null, text))).ToList();
        if (_meaning is not null && fresh.Count > 0)
        {
            var vectors = _meaning.Encode(fresh.Select(p => p.Text).ToArray());
            fresh = fresh.Select((p, i) => p with { Meaning = i < vectors.Count ? vectors[i] : null }).ToList();
        }
        WaitForPassages();
        lock (_passagesGate)
        {
            IReadOnlyList<StudyPassage> known;
            lock (_gate) known = _passages.GetValueOrDefault(id) ?? [];
            var kept = known.Where(p => hasPages && !pages.ContainsKey(p.Page ?? 0));
            // Reading order, so quizzes and subject memory still run through the book. The sort is stable.
            var all = kept.Concat(fresh).OrderBy(p => p.Page ?? 0).Take(StudyLibrary.MaximumPassagesPerMaterial).ToList();
            if (!TakeOver(id, all, material => material with
            {
                PagesReadWithAi = material.PagesReadWithAi.Union(pages.Keys).Order().ToArray(),
                LooksGarbled = false,
            })) return false;
        }
        Save();
        return true;
    }

    /// <summary>
    /// Writes the new passages of a material that is in the list, and then takes them over. False when it is
    /// not there any more, and then no file of it stays. Throws when they can't be written, and then nothing
    /// has changed. Call with <see cref="_passagesGate"/> held.
    /// </summary>
    private bool TakeOver(Guid id, IReadOnlyList<StudyPassage> passages, Func<StudyMaterial, StudyMaterial> change)
    {
        lock (_gate) if (_materials.TrueForAll(m => m.Id != id)) return false;
        WritePassages(id, passages);
        lock (_gate)
        {
            var index = _materials.FindIndex(m => m.Id == id);
            if (index < 0)
            {
                // Removed while the file was being written.
                RemoveUnlocked(id);
                return false;
            }
            _passages[id] = passages;
            _materials[index] = change(_materials[index]) with { PassageCount = passages.Count, CharacterCount = passages.Sum(p => p.Text.Length) };
            _version++;
            return true;
        }
    }

    /// <summary>
    /// Writes one of the library's own notes anew (the note of a longer job grows as its parts get
    /// done). False when there is no such note any more, or it is not in the Notes folder: then
    /// nothing is written.
    /// </summary>
    public bool UpdateNote(string path, string markdown)
    {
        StudyMaterial? note;
        lock (_gate) note = _materials.Find(m => m.Kind == MaterialKind.Note && string.Equals(m.SourcePath, path, StringComparison.OrdinalIgnoreCase));
        if (note is null || !File.Exists(path)) return false;
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(_notesDirectory).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) return false;
        WriteReplacing(path, Encoding.UTF8.GetBytes(markdown));
        KeepNoteText(note.Id, markdown);
        return true;
    }

    /// <summary>A note's file was changed by another program: questions find what is in it now. The file itself is only read.</summary>
    public void NoteChangedOnDisk(Guid id, string markdown)
    {
        if (Materials.Any(m => m.Id == id && m.Kind == MaterialKind.Note)) KeepNoteText(id, markdown);
    }

    private void KeepNoteText(Guid id, string markdown)
    {
        var passages = StudyLibrary.Passages(markdown).Take(StudyLibrary.MaximumPassagesPerMaterial).Select(text => new StudyPassage(id, null, text)).ToList();
        if (_meaning is not null && passages.Count > 0)
        {
            var vectors = _meaning.Encode(passages.Select(p => p.Text).ToArray());
            passages = passages.Select((p, i) => p with { Meaning = i < vectors.Count ? vectors[i] : null }).ToList();
        }
        WaitForPassages();
        // When it was taken out of the library meanwhile, its file is still up to date.
        lock (_passagesGate) if (!TakeOver(id, passages, material => material)) return;
        Save();
    }

    /// <summary>Puts a material under another subject. Cards and answers made from it stay where they are.</summary>
    public void Move(Guid id, string subject)
    {
        lock (_gate)
        {
            var index = _materials.FindIndex(m => m.Id == id);
            if (index < 0) return;
            _materials[index] = _materials[index] with { Subject = StudyLibrary.CleanedSubjectName(subject) };
        }
        Save();
    }

    /// <summary>
    /// The original was moved or renamed, and the student shows where it is now. What was read from it
    /// stays. Null when that worked; otherwise a sentence that says why this is not the file.
    /// </summary>
    public async Task<string?> FileIsNowAtAsync(Guid id, string path, CancellationToken cancellationToken = default)
    {
        if (Materials.FirstOrDefault(m => m.Id == id && m.Kind != MaterialKind.Note) is not { } material) return "This material was removed from your library.";
        if (StudyLibrary.KindForFileExtension(Path.GetExtension(path)) != material.Kind) return "That is another kind of file. Choose the one you added.";
        // With other pages, every page an answer names would be the wrong one.
        if (material.Kind == MaterialKind.Pdf && await Task.Run(() => MaterialReader.PdfPageCount(path), cancellationToken).ConfigureAwait(false) != material.PageCount)
            return "That PDF has another number of pages, so it is not the one you added. Add it to your library as a new file.";
        lock (_gate)
        {
            var index = _materials.FindIndex(m => m.Id == id);
            if (index >= 0) _materials[index] = _materials[index] with { SourcePath = path };
        }
        Save();
        return null;
    }

    public void Remove(Guid id)
    {
        lock (_gate) RemoveUnlocked(id);
        Save();
    }

    private void RemoveUnlocked(Guid id)
    {
        _materials.RemoveAll(m => m.Id == id);
        _passages.Remove(id);
        _version++;
        try { File.Delete(PassagesFile(id)); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* a copy nobody reads any more */ }
    }

    /// <summary>Saves a note as Markdown and adds it to the library. Only called in Write mode, or for the student's own note.</summary>
    /// <param name="replacing">The note this one takes the place of. It keeps its id, and with another title its file gets another name.</param>
    public string SaveNote(string title, string markdown, Guid? replacing = null)
    {
        Directory.CreateDirectory(_notesDirectory);
        var name = NoteFileRules.FileName(title);
        var oldPath = replacing is { } id ? NoteFile(id) : null;
        var path = oldPath;
        if (path is null || StudyLibrary.DisplayTitle(Path.GetFileName(path)) != StudyLibrary.DisplayTitle(name + ".md"))
        {
            // The name of another note is taken. The note's own name with other capitals is not.
            path = WriteUnderFreeName(name, ".md", Encoding.UTF8.GetBytes(markdown), oldPath);
        }
        else WriteReplacing(path, Encoding.UTF8.GetBytes(markdown));
        try { AddMaterial(path, MaterialKind.Note, StudyLibrary.DisplayTitle(Path.GetFileName(path)), "Notes", new MaterialText([markdown], 0), replacing); }
        catch when (!IsSamePath(path, oldPath))
        {
            // The disk filled up in between. Nothing lists the new file, and the next try would write a second one.
            try { File.Delete(path); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"A half saved note stays: {error.GetType().Name}"); }
            throw;
        }
        Save();
        // The new file is whole and in the list before the old one goes.
        if (oldPath is not null && !IsSamePath(path, oldPath))
        {
            try { File.Delete(oldPath); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"The old file of a renamed note stays: {error.GetType().Name}"); }
        }
        return path;
    }

    /// <summary>A bigger file in the Notes folder is not taken for a note, and is not sent to the phone.</summary>
    public const int MaximumNoteBytes = 30_000_000;

    /// <summary>The list is there and could not be read. It is kept beside the first new one.</summary>
    private bool _listIsOutOfReach;

    /// <summary>
    /// Sync changed files in the Notes folder (Cloud/PhoneSyncNotes.cs), and the list follows. A note keeps
    /// its id and its subject, also under another name. The files are only read here.
    /// </summary>
    /// <param name="written">Names of files, and what each was called before when it was renamed.</param>
    public void NoteFilesChanged(IReadOnlyList<(string Name, string? Before)> written, IReadOnlyList<string> removed)
    {
        foreach (var (name, before) in written) ListNote(name, (before is null ? null : EntryOf(before)) ?? EntryOf(name));
        foreach (var name in removed.Where(name => !File.Exists(Path.Combine(_notesDirectory, name))))
            if (EntryOf(name) is { } gone)
                lock (_gate) RemoveUnlocked(gone.Id);
        if (written.Count + removed.Count > 0) Save();
    }

    /// <summary>Whether the list on the disk names this material: a list that can't be written is only logged.</summary>
    public bool IsListed(Guid id)
    {
        try { return File.ReadAllText(MaterialsFile).Contains(id.ToString("D"), StringComparison.OrdinalIgnoreCase); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// A note whose file is in the Notes folder is never missing from the list: Thambi may have been closed
    /// between writing the file and writing the list, or the list was damaged.
    /// </summary>
    private void ListNotesLeftOut()
    {
        // What the list names isn't known then, and every note would get a second id.
        if (_listIsOutOfReach) return;
        try
        {
            var folder = new DirectoryInfo(_notesDirectory);
            if (!folder.Exists) return;
            var listed = Materials.Where(m => m.Kind == MaterialKind.Note).Select(FileNameOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var found = 0;
            foreach (var file in folder.EnumerateFiles("*.md").Where(file => !listed.Contains(file.Name)).ToList())
            {
                // A link could point at any file on this PC, and a file this big is no note.
                if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length > MaximumNoteBytes) continue;
                if (ListNote(file.Name, null, file.LastWriteTimeUtc)) found++;
            }
            if (found == 0) return;
            _log.Info($"Notes put back into the library list: {found}");
            Save();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"The Notes folder could not be read: {error.GetType().Name}"); }
    }

    /// <summary>Puts what is in a note's file into the list, in place of <paramref name="known"/>. The caller saves the list.</summary>
    private bool ListNote(string name, StudyMaterial? known, DateTime? savedAt = null)
    {
        var path = Path.Combine(_notesDirectory, name);
        try
        {
            var note = AddMaterial(path, MaterialKind.Note, StudyLibrary.DisplayTitle(name), known?.Subject ?? "Notes", new MaterialText([File.ReadAllText(path)], 0), known?.Id);
            if (savedAt is not { } time) return true;
            lock (_gate)
            {
                var index = _materials.FindIndex(m => m.Id == note.Id);
                if (index >= 0) _materials[index] = _materials[index] with { AddedAt = new DateTimeOffset(time) };
            }
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Its file is there, so it is listed at the next start.
            _log.Warn($"A note could not be put into the library list: {error.GetType().Name}");
            return false;
        }
    }

    private StudyMaterial? EntryOf(string noteFile) =>
        Materials.FirstOrDefault(m => m.Kind == MaterialKind.Note && string.Equals(FileNameOf(m), noteFile, StringComparison.OrdinalIgnoreCase));

    /// <summary>A list that came from a Mac has the Mac's kind of path in it.</summary>
    private static string FileNameOf(StudyMaterial material) => material.SourcePath[(material.SourcePath.LastIndexOfAny(['/', '\\']) + 1)..];

    /// <summary>
    /// Keeps a marked screen ("Save as picture") beside the notes. A note is plain text and can't hold a
    /// picture, so it is added to the library as a picture of its own, read on this PC like any other.
    /// Throws when the file can't be written, and then nothing has changed.
    /// </summary>
    public async Task<string> SavePictureAsync(string title, byte[] png, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_notesDirectory);
        var name = NoteFileRules.FileName(title);
        var path = WriteUnderFreeName(name, ".png", png, own: null);
        // The picture is the student's own from here on. If its words can't be read it is still kept.
        var text = new MaterialText([""], 0);
        try { text = await _reader.ReadAsync(path, MaterialKind.Image, cancellationToken).ConfigureAwait(false); }
        catch (Exception error) when (error is MaterialReadException or IOException or UnauthorizedAccessException) { _log.Warn($"A saved picture could not be read: {error.GetType().Name}"); }
        AddMaterial(path, MaterialKind.Image, StudyLibrary.DisplayTitle(Path.GetFileName(path)), "Notes", text);
        Save();
        return path;
    }

    /// <summary>
    /// The Markdown file of a note, or null when it is gone. Only ever one in Thambi's own Notes
    /// folder: a list that came from a Mac names a place on that Mac, so the file is looked for here by its name.
    /// </summary>
    public string? NoteFile(Guid id)
    {
        if (Materials.FirstOrDefault(m => m.Id == id && m.Kind == MaterialKind.Note) is not { } note) return null;
        var name = FileNameOf(note);
        // "C:other.md" would lead out of the folder on Windows.
        if (name.Length == 0 || name.Contains('\0') || name.Contains(':') || !name.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return null;
        var path = Path.Combine(_notesDirectory, name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Windows takes capitals and small letters in a path for the same.</summary>
    private static bool IsSamePath(string path, string? other) => string.Equals(path, other, StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- files

    private void Load()
    {
        List<StudyMaterial> materials;
        try
        {
            if (!File.Exists(MaterialsFile)) return;
            var stored = JsonSerializer.Deserialize<List<StoredMaterial>>(DataFiles.ReadText(MaterialsFile), StoredJson.Options) ?? [];
            materials = stored.Select(s => s?.ToMaterial()).Where(m => m is not null).Select(m => m!).DistinctBy(m => m.Id).ToList();
        }
        catch (JsonException)
        {
            // Starting empty would let the next import's Save() overwrite the whole list, so the
            // unreadable file is kept beside it for recovery.
            if (!MoveAside(MaterialsFile)) _listIsOutOfReach = true;
            return;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Library could not be read: {error.GetType().Name}");
            _listIsOutOfReach = true;
            return;
        }

        lock (_gate)
        {
            _materials = materials;
            _version++;
        }
        if (materials.Count == 0) return;
        // A list of its own: the other one changes when something is added or removed meanwhile.
        StudyMaterial[] listed = [.. materials];
        _loading = Task.Run(() => LoadPassages(listed));
        MakeIndexSoon();
    }

    /// <summary>Not on the UI thread: a full library is tens of megabytes in hundreds of files.</summary>
    private void LoadPassages(IReadOnlyList<StudyMaterial> materials)
    {
        // One damaged passages file costs only that material's search, never the whole library:
        // the material stays listed so the next Save() keeps it.
        var passages = new Dictionary<Guid, IReadOnlyList<StudyPassage>>();
        foreach (var material in materials)
        {
            var file = PassagesFile(material.Id);
            if (!File.Exists(file)) file = Path.Combine(_directory, "passages", material.Id.ToString("D") + ".json");
            if (!File.Exists(file)) continue;
            try
            {
                var storedPassages = JsonSerializer.Deserialize<List<StoredPassage>>(DataFiles.ReadText(file), StoredJson.Options) ?? [];
                passages[material.Id] = storedPassages.OfType<StoredPassage>().Select(p => p.ToPassage()).ToList();
            }
            catch (JsonException)
            {
                MoveAside(file);
            }
            // Whatever else is wrong with a file: everybody who searches waits for this to end well.
            catch (Exception error) { _log.Warn($"Library passages could not be read: {error.GetType().Name}"); }
        }
        lock (_gate)
        {
            foreach (var (id, read) in passages)
            {
                // Read again, or removed, in the meantime: then what is on the disk was older.
                if (_passages.ContainsKey(id) || _materials.TrueForAll(m => m.Id != id)) continue;
                _passages[id] = read;
            }
            _version++;
        }
    }

    /// <summary>Renames an unreadable file to <c>name.bad-yyyyMMdd-HHmmss</c> so it is never overwritten. False when it is still in its place.</summary>
    private bool MoveAside(string file)
    {
        var aside = $"{file}.bad-{DateTime.Now:yyyyMMdd-HHmmss}";
        try
        {
            File.Move(file, aside, overwrite: false);
            _log.Warn($"Unreadable library file kept as {Path.GetFileName(aside)}");
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Unreadable library file could not be moved aside: {error.GetType().Name}");
            return false;
        }
    }

    /// <summary>
    /// Saves the list. A full disk or a locked file is logged, not thrown: it is called from button
    /// handlers, and the whole list is still in memory, so the next successful save writes it all.
    /// </summary>
    private void Save()
    {
        lock (_saveGate)
        {
            List<StoredMaterial> snapshot;
            lock (_gate) snapshot = _materials.Select(StoredMaterial.From).ToList();
            try
            {
                Directory.CreateDirectory(_directory);
                WriteReplacing(MaterialsFile, JsonSerializer.SerializeToUtf8Bytes(snapshot, StoredJson.Options));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Library list could not be saved: {error.GetType().Name}");
            }
        }
        Changed?.Invoke();
    }

    private void WritePassages(Guid id, IReadOnlyList<StudyPassage> passages)
    {
        Directory.CreateDirectory(Path.Combine(_directory, "passages"));
        WriteReplacing(PassagesFile(id), JsonSerializer.SerializeToUtf8Bytes(passages.Select(StoredPassage.From).ToList(), StoredJson.Options));
    }

    /// <summary>
    /// Writes a new file into the Notes folder, under this name or the next free one, and gives back its path.
    /// A file that is there is never written over, also when it came in this very moment: two notes with one
    /// title can be saved at once (an answer, a routine, the phone).
    /// </summary>
    /// <param name="own">The file that may be replaced: the note's own.</param>
    private string WriteUnderFreeName(string name, string ending, byte[] contents, string? own)
    {
        for (var number = 1; ; number++)
        {
            var path = Path.Combine(_notesDirectory, number == 1 ? name + ending : $"{name} {number}{ending}");
            var isOwn = IsSamePath(path, own);
            if (!isOwn && File.Exists(path)) continue;
            try
            {
                WriteReplacing(path, contents, replaces: isOwn);
                return path;
            }
            catch (IOException) when (!isOwn && File.Exists(path)) { /* taken in between */ }
        }
    }

    /// <summary>
    /// Writes beside the file, then moves it into place, so a crash or a full disk leaves the old
    /// file whole instead of half a new one. The temporary name is unique, so two saves can't collide.
    /// </summary>
    private void WriteReplacing(string file, byte[] contents, bool replaces = true)
    {
        if (_listIsOutOfReach && file == MaterialsFile)
        {
            // Everything in it is still only there. When it can't be copied, nothing is written over it.
            if (File.Exists(file)) File.Copy(file, file + ".unreadable", overwrite: true);
            _listIsOutOfReach = false;
        }
        var temporary = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            DataFiles.WriteToDisk(temporary, contents);
            File.Move(temporary, file, replaces);
        }
        finally
        {
            if (File.Exists(temporary)) try { File.Delete(temporary); } catch (IOException) { }
        }
    }
}

/// <summary>
/// The Mac's JSON shapes (Swift Codable defaults): camelCase keys, "materialID", lowercase enum
/// raw values, dates as seconds since 1 January 2001, meaning vectors as base64 float32.
/// </summary>
internal static class StoredJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static readonly DateTimeOffset AppleReferenceDate = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);
}

internal sealed class StoredMaterial
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Kind { get; set; } = "text";
    public string SourcePath { get; set; } = "";
    public int PageCount { get; set; }
    public int PassageCount { get; set; }
    public int CharacterCount { get; set; }
    public double AddedAt { get; set; }
    public int PagesReadFromPictures { get; set; }
    /// <summary>Absent for a material no page of which was read with AI.</summary>
    [JsonPropertyName("pagesReadWithAI")] public List<int>? PagesReadWithAi { get; set; }
    /// <summary>True or absent, as the Mac writes it.</summary>
    public bool? LooksGarbled { get; set; }
    /// <summary>True or absent, as the Mac writes it.</summary>
    public bool? LeftOutHiddenText { get; set; }

    public static StoredMaterial From(StudyMaterial material) => new()
    {
        Id = material.Id.ToString("D").ToUpperInvariant(),
        Title = material.Title,
        Subject = material.Subject,
        Kind = material.Kind.ToString().ToLowerInvariant(),
        SourcePath = material.SourcePath,
        PageCount = material.PageCount,
        PassageCount = material.PassageCount,
        CharacterCount = material.CharacterCount,
        AddedAt = (material.AddedAt - StoredJson.AppleReferenceDate).TotalSeconds,
        PagesReadFromPictures = material.PagesReadFromPictures,
        PagesReadWithAi = material.PagesReadWithAi.Count == 0 ? null : material.PagesReadWithAi.ToList(),
        LooksGarbled = material.LooksGarbled ? true : null,
        LeftOutHiddenText = material.LeftOutHiddenText ? true : null,
    };

    public StudyMaterial? ToMaterial()
    {
        if (!Guid.TryParse(Id, out var id) || !Enum.TryParse<MaterialKind>(Kind, ignoreCase: true, out var kind)) return null;
        return new StudyMaterial
        {
            Id = id,
            // A damaged list can say null for each of them.
            Title = Title ?? "",
            Subject = Subject ?? "",
            Kind = kind,
            SourcePath = SourcePath ?? "",
            PageCount = PageCount,
            PassageCount = PassageCount,
            CharacterCount = CharacterCount,
            AddedAt = DataFiles.FromAppleSeconds(AddedAt) ?? StoredJson.AppleReferenceDate,
            PagesReadFromPictures = PagesReadFromPictures,
            PagesReadWithAi = PagesReadWithAi is { Count: > 0 } read ? read.ToArray() : Array.Empty<int>(),
            LooksGarbled = LooksGarbled == true,
            LeftOutHiddenText = LeftOutHiddenText == true,
        };
    }
}

internal sealed class StoredPassage
{
    [JsonPropertyName("materialID")] public string MaterialId { get; set; } = "";
    public int? Page { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Raw little-endian float32 values, base64 (the Mac's compact form).</summary>
    public byte[]? MeaningData { get; set; }
    /// <summary>Older Mac libraries stored the vector as a list of numbers.</summary>
    public float[]? Meaning { get; set; }

    public static StoredPassage From(StudyPassage passage) => new()
    {
        MaterialId = passage.MaterialId.ToString("D").ToUpperInvariant(),
        Page = passage.Page,
        Text = passage.Text,
        MeaningData = passage.Meaning is { Length: > 0 } vector ? MemoryMarshal.AsBytes(vector.AsSpan()).ToArray() : null,
    };

    public StudyPassage ToPassage()
    {
        float[]? meaning = Meaning;
        if (MeaningData is { Length: > 0 } data && data.Length % 4 == 0) meaning = MemoryMarshal.Cast<byte, float>(data).ToArray();
        return new StudyPassage(Guid.TryParse(MaterialId, out var id) ? id : Guid.Empty, Page, Text ?? "", meaning);
    }
}
