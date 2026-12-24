using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Thambi.Core;
using Thambi.Core.Study;
using Thambi.Core.Library;
using Thambi.Core.Notes;

namespace Thambi.Services.Library;

/// <summary>Progress of an import, for the Library page.</summary>
public sealed record ImportProgress(int Done, int Total, string CurrentFile);

public sealed record ImportResult(IReadOnlyList<StudyMaterial> Added, IReadOnlyList<(string File, string Reason)> Failed);

/// <summary>
/// The study library on disk (port of StudyLibraryStore.swift), in the Mac's own format so a
/// library copied from the Mac opens here: Library\materials.json and Library\passages\&lt;id&gt;.json.
/// Search runs on a snapshot index rebuilt after every change, off the UI thread.
/// </summary>
public sealed class StudyLibraryStore : IStudyLibrarySearch
{
    private readonly string _directory;
    private readonly string _notesDirectory;
    private readonly MaterialReader _reader;
    private readonly Func<IReadOnlyList<string>> _memorySubjects;
    private readonly IMeaningEncoder? _meaning;
    private readonly IThambiLog _log;
    private readonly object _gate = new();
    private List<StudyMaterial> _materials = [];
    private Dictionary<Guid, IReadOnlyList<StudyPassage>> _passages = [];
    private StudyLibrary.SearchIndex _index = new([]);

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
    }

    public event Action? Changed;

    public IReadOnlyList<StudyMaterial> Materials { get { lock (_gate) return _materials.ToArray(); } }
    public bool IsEmpty { get { lock (_gate) return _materials.Count == 0; } }
    public IReadOnlyList<string> Subjects { get { lock (_gate) return _materials.Select(m => m.Subject).Distinct().Order().ToArray(); } }

    private string MaterialsFile => Path.Combine(_directory, "materials.json");
    private string PassagesFile(Guid id) => Path.Combine(_directory, "passages", id.ToString("D").ToUpperInvariant() + ".json");

    // ---------------------------------------------------------------- search

    public Task<(IReadOnlyList<StudySource> Sources, bool IsRelevant)> FindSourcesAsync(string question, string? subject, int limit, CancellationToken cancellationToken)
    {
        StudyLibrary.SearchIndex index;
        Dictionary<Guid, StudyMaterial> materials;
        lock (_gate)
        {
            index = _index;
            materials = _materials.ToDictionary(m => m.Id);
        }
        if (index.IsEmpty) return Task.FromResult<(IReadOnlyList<StudySource>, bool)>(([], false));
        IReadOnlySet<Guid>? allowed = subject is null ? null : materials.Values.Where(m => m.Subject == subject).Select(m => m.Id).ToHashSet();
        return Task.Run<(IReadOnlyList<StudySource>, bool)>(() =>
        {
            var questionMeaning = _meaning?.Encode([question]).FirstOrDefault() ?? [];
            var matches = StudyLibrary.Search(question, questionMeaning, index, allowed, limit);
            return (StudyLibrary.Sources(matches, index, materials), StudyLibrary.MatchesAreRelevant(matches));
        }, cancellationToken);
    }

    /// <summary>Every passage of a subject or one material, in order, for quizzes and flashcards.</summary>
    public IReadOnlyList<(StudyMaterial Material, StudyPassage Passage)> Passages(string? subject, Guid? materialId)
    {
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
        lock (_gate) return StudyLibrary.SubjectMemory(subject, _materials, _passages)?.Text;
    }

    // ---------------------------------------------------------------- adding and removing

    public async Task<ImportResult> AddFilesAsync(IReadOnlyList<string> paths, string? subject, IProgress<ImportProgress>? progress, CancellationToken cancellationToken)
    {
        var added = new List<StudyMaterial>();
        var failed = new List<(string, string)>();
        for (var i = 0; i < paths.Count; i++)
        {
            var path = paths[i];
            var name = Path.GetFileName(path);
            progress?.Report(new ImportProgress(i, paths.Count, name));
            if (StudyLibrary.KindForFileExtension(Path.GetExtension(path)) is not { } kind)
            {
                failed.Add((name, "this kind of file can't be read"));
                continue;
            }
            try
            {
                var text = await _reader.ReadAsync(path, kind, cancellationToken).ConfigureAwait(false);
                var materialSubject = StudyLibrary.CleanedSubjectName(subject ?? new DirectoryInfo(Path.GetDirectoryName(path) ?? "").Name);
                added.Add(AddMaterial(path, kind, StudyLibrary.DisplayTitle(name), materialSubject, text));
            }
            catch (OperationCanceledException) { throw; }
            catch (MaterialReadException error) { failed.Add((name, error.Reason)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { failed.Add((name, "the file could not be opened")); }
        }
        progress?.Report(new ImportProgress(paths.Count, paths.Count, ""));
        if (added.Count > 0) Save();
        _log.Info($"Library import: {added.Count} added, {failed.Count} failed");
        return new ImportResult(added, failed);
    }

    /// <param name="keptId">The entry this one takes the place of. Cards and answers made from it keep pointing at it.</param>
    private StudyMaterial AddMaterial(string path, MaterialKind kind, string title, string subject, MaterialText text, Guid? keptId = null)
    {
        var id = keptId ?? Guid.NewGuid();
        var passages = new List<StudyPassage>();
        var hasPages = kind is MaterialKind.Pdf or MaterialKind.Slides;
        for (var page = 0; page < text.PageTexts.Count && passages.Count < StudyLibrary.MaximumPassagesPerMaterial; page++)
            foreach (var passage in StudyLibrary.Passages(text.PageTexts[page]))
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
        };
        lock (_gate)
        {
            // Adding the same file again replaces the older copy.
            var replaced = _materials.Where(m => m.Id == id || (IsSamePath(m.SourcePath, path) && m.Kind != MaterialKind.Note)).Select(m => m.Id).ToList();
            foreach (var old in replaced) RemoveUnlocked(old);
            _materials.Add(material);
            _passages[id] = passages;
            WritePassages(id, passages);
            RebuildIndexUnlocked();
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
        lock (_gate)
        {
            var index = _materials.FindIndex(m => m.Id == id);
            if (index < 0) return false;
            var kept = (_passages.GetValueOrDefault(id) ?? []).Where(p => hasPages && !pages.ContainsKey(p.Page ?? 0));
            // Reading order, so quizzes and subject memory still run through the book. The sort is stable.
            var all = kept.Concat(fresh).OrderBy(p => p.Page ?? 0).Take(StudyLibrary.MaximumPassagesPerMaterial).ToList();
            WritePassages(id, all);
            _passages[id] = all;
            _materials[index] = _materials[index] with
            {
                PassageCount = all.Count,
                CharacterCount = all.Sum(p => p.Text.Length),
                PagesReadWithAi = _materials[index].PagesReadWithAi.Union(pages.Keys).Order().ToArray(),
                LooksGarbled = false,
            };
            RebuildIndexUnlocked();
        }
        Save();
        return true;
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
        WriteReplacing(path, markdown);
        var passages = StudyLibrary.Passages(markdown).Take(StudyLibrary.MaximumPassagesPerMaterial).Select(text => new StudyPassage(note.Id, null, text)).ToList();
        if (_meaning is not null && passages.Count > 0)
        {
            var vectors = _meaning.Encode(passages.Select(p => p.Text).ToArray());
            passages = passages.Select((p, i) => p with { Meaning = i < vectors.Count ? vectors[i] : null }).ToList();
        }
        lock (_gate)
        {
            var index = _materials.FindIndex(m => m.Id == note.Id);
            if (index < 0) return true; // taken out of the library meanwhile; its file is up to date
            WritePassages(note.Id, passages);
            _passages[note.Id] = passages;
            _materials[index] = _materials[index] with { PassageCount = passages.Count, CharacterCount = passages.Sum(p => p.Text.Length) };
            RebuildIndexUnlocked();
        }
        Save();
        return true;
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
        try { File.Delete(PassagesFile(id)); } catch (IOException) { }
        RebuildIndexUnlocked();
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
            path = Path.Combine(_notesDirectory, name + ".md");
            // The name of another note is taken. The note's own name with other capitals is not.
            for (var counter = 2; File.Exists(path) && !IsSamePath(path, oldPath); counter++) path = Path.Combine(_notesDirectory, $"{name} {counter}.md");
        }
        WriteReplacing(path, markdown);
        AddMaterial(path, MaterialKind.Note, StudyLibrary.DisplayTitle(Path.GetFileName(path)), "Notes", new MaterialText([markdown], 0), replacing);
        Save();
        // The new file is whole and in the list before the old one goes.
        if (oldPath is not null && !IsSamePath(path, oldPath))
        {
            try { File.Delete(oldPath); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"The old file of a renamed note stays: {error.GetType().Name}"); }
        }
        return path;
    }

    /// <summary>
    /// The Markdown file of a note, or null when it is gone. Only ever one in Thambi's own Notes
    /// folder: a list that came from a Mac names a place on that Mac, so the file is looked for here by its name.
    /// </summary>
    public string? NoteFile(Guid id)
    {
        if (Materials.FirstOrDefault(m => m.Id == id && m.Kind == MaterialKind.Note) is not { } note) return null;
        var name = note.SourcePath[(note.SourcePath.LastIndexOfAny(['/', '\\']) + 1)..];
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
            var stored = JsonSerializer.Deserialize<List<StoredMaterial>>(File.ReadAllText(MaterialsFile), StoredJson.Options) ?? [];
            materials = stored.Select(s => s.ToMaterial()).Where(m => m is not null).Select(m => m!).ToList();
        }
        catch (JsonException)
        {
            // Starting empty would let the next import's Save() overwrite the whole list, so the
            // unreadable file is kept beside it for recovery.
            MoveAside(MaterialsFile);
            return;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Library could not be read: {error.GetType().Name}");
            return;
        }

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
                var storedPassages = JsonSerializer.Deserialize<List<StoredPassage>>(File.ReadAllText(file), StoredJson.Options) ?? [];
                passages[material.Id] = storedPassages.Select(p => p.ToPassage()).ToList();
            }
            catch (JsonException)
            {
                MoveAside(file);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Library passages could not be read: {error.GetType().Name}");
            }
        }
        lock (_gate)
        {
            _materials = materials;
            _passages = passages;
            RebuildIndexUnlocked();
        }
    }

    /// <summary>Renames an unreadable file to <c>name.bad-yyyyMMdd-HHmmss</c> so it is never overwritten.</summary>
    private void MoveAside(string file)
    {
        var aside = $"{file}.bad-{DateTime.Now:yyyyMMdd-HHmmss}";
        try
        {
            File.Move(file, aside, overwrite: false);
            _log.Warn($"Unreadable library file kept as {Path.GetFileName(aside)}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Unreadable library file could not be moved aside: {error.GetType().Name}");
        }
    }

    /// <summary>
    /// Saves the list. A full disk or a locked file is logged, not thrown: it is called from button
    /// handlers, and the whole list is still in memory, so the next successful save writes it all.
    /// </summary>
    private void Save()
    {
        List<StoredMaterial> snapshot;
        lock (_gate) snapshot = _materials.Select(StoredMaterial.From).ToList();
        try
        {
            Directory.CreateDirectory(_directory);
            WriteReplacing(MaterialsFile, JsonSerializer.Serialize(snapshot, StoredJson.Options));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Library list could not be saved: {error.GetType().Name}");
        }
        Changed?.Invoke();
    }

    private void WritePassages(Guid id, IReadOnlyList<StudyPassage> passages)
    {
        Directory.CreateDirectory(Path.Combine(_directory, "passages"));
        WriteReplacing(PassagesFile(id), JsonSerializer.Serialize(passages.Select(StoredPassage.From).ToList(), StoredJson.Options));
    }

    /// <summary>
    /// Writes beside the file, then moves it into place, so a crash or a full disk leaves the old
    /// file whole instead of half a new one. The temporary name is unique, so two saves can't collide.
    /// </summary>
    private static void WriteReplacing(string file, string contents)
    {
        var temporary = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, contents);
            File.Move(temporary, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) try { File.Delete(temporary); } catch (IOException) { }
        }
    }

    private void RebuildIndexUnlocked() =>
        _index = new StudyLibrary.SearchIndex(_materials.SelectMany(m => _passages.GetValueOrDefault(m.Id) ?? []).ToArray());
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
    };

    public StudyMaterial? ToMaterial()
    {
        if (!Guid.TryParse(Id, out var id) || !Enum.TryParse<MaterialKind>(Kind, ignoreCase: true, out var kind)) return null;
        return new StudyMaterial
        {
            Id = id,
            Title = Title,
            Subject = Subject,
            Kind = kind,
            SourcePath = SourcePath,
            PageCount = PageCount,
            PassageCount = PassageCount,
            CharacterCount = CharacterCount,
            AddedAt = StoredJson.AppleReferenceDate.AddSeconds(AddedAt),
            PagesReadFromPictures = PagesReadFromPictures,
            PagesReadWithAi = PagesReadWithAi is { Count: > 0 } read ? read.ToArray() : Array.Empty<int>(),
            LooksGarbled = LooksGarbled == true,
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
        return new StudyPassage(Guid.TryParse(MaterialId, out var id) ? id : Guid.Empty, Page, Text, meaning);
    }
}
