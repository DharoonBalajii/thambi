using System.Text.Json;
using System.Text.Json.Serialization;
using Thambi.Core;
using Thambi.Core.Library;
using Thambi.Core.Study;
using Thambi.Services.Storage;

namespace Thambi.Services.Library;

/// <summary>
/// Kept Ask conversations (StudyConversationStore in StudyConversations.swift): one JSON file each in
/// the Conversations folder, in the Mac's format, so an explanation can be found again. On until the
/// student turns it off in Settings.
/// </summary>
/// <param name="files">Seals them on the disk. Without it they are open files, and a file that can't be read stays where it is.</param>
public sealed class ConversationStore(string directory, SettingsStore settings, IThambiLog? log = null, SealedFiles? files = null)
{
    /// <summary>Sixty messages never come near this. Such a file is not read.</summary>
    private const long MaximumFileBytes = 10_000_000;

    private readonly IThambiLog _log = log ?? NullLog.Instance;
    private readonly object _gate = new();
    private readonly List<SavedConversation> _conversations = [];
    /// <summary>Deleted while the folder was still being read.</summary>
    private readonly HashSet<Guid> _deleted = [];
    private Task? _loading;
    private bool _isLoaded;
    private bool _allDeleted;
    private bool _canSave = true;
    private bool _canOpen = true;
    private IReadOnlyList<string> _setAside = [];

    /// <summary>Raised on the thread that made the change.</summary>
    public event Action? Changed;

    /// <summary>The newest first. Search and group them with <see cref="ConversationRules"/>.</summary>
    public IReadOnlyList<SavedConversation> Conversations { get { lock (_gate) return _conversations.OrderByDescending(c => c.UpdatedAt).ToArray(); } }

    public SavedConversation? Find(Guid id) { lock (_gate) return _conversations.Find(c => c.Id == id); }

    public bool IsKeeping => settings.Current.KeepConversations;

    /// <summary>Turned off, nothing more is kept. What is there stays until it is deleted.</summary>
    public void SetKeeping(bool keeps) => settings.Update(s => s with { KeepConversations = keeps });

    /// <summary>Reads the folder in the background, once. Call it when the list is first needed. When some
    /// could not be opened just then, the next call tries again.</summary>
    public Task LoadAsync()
    {
        lock (_gate) return _loading ??= Task.Run(Load);
    }

    /// <summary>What the Ask page should say about saving and opening, or null.</summary>
    public KeptConversationsNotice? Notice
    {
        get { lock (_gate) return KeptConversationsNotices.Choose(_canSave, _canOpen, _setAside, settings.Current.ConversationsSetAside); }
    }

    /// <summary>The student has read that some could not be opened. It is not said again for the same files.</summary>
    public void DismissNotice()
    {
        IReadOnlyList<string> told;
        lock (_gate) told = _setAside;
        try { settings.Update(s => s with { ConversationsSetAside = told }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"A choice could not be saved: {error.GetType().Name}"); }
        Changed?.Invoke();
    }

    /// <summary>For when the saved ones can't be opened any more, by the student's own choice: they stay in
    /// Thambi's folder under other names, friends' messages too, and new ones are kept from now on.
    /// False when that did not work, or when they can be opened after all.</summary>
    public async Task<bool> StartAgainAsync()
    {
        if (files is null || !await Task.Run(files.StartAgain).ConfigureAwait(false)) return false;
        lock (_gate) _canSave = true;
        await LoadAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>Keeps a conversation, or its new state. Call it after each answer. Does nothing when keeping is off or nothing was said yet.</summary>
    public void Save(SavedConversation conversation)
    {
        if (IsKeeping && conversation.Messages.Count > 0) Write(conversation);
    }

    /// <summary>Puts back one that was just deleted, also when nothing new is kept.</summary>
    public void PutBack(SavedConversation conversation) => Write(conversation);

    private void Write(SavedConversation conversation)
    {
        var kept = ConversationRules.Prepared(conversation);
        lock (_gate)
        {
            _conversations.RemoveAll(c => c.Id == kept.Id);
            _conversations.Insert(0, kept);
            var text = JsonSerializer.Serialize(StoredConversation.From(kept), StoredJson.Options);
            try
            {
                if (files is null) DataFiles.Write(FileOf(kept.Id), text);
                else _canSave = files.Save(FileOf(kept.Id), text);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"A conversation could not be saved: {error.GetType().Name}");
            }
            // The key can be had again, so the older ones can be opened too.
            if (_canSave && !_canOpen) _ = LoadAsync();
            // Before the folder is read it isn't known how many there are.
            if (_isLoaded)
                foreach (var old in ConversationRules.Overflow(_conversations)) DeleteUnlocked(old.Id);
        }
        Changed?.Invoke();
    }

    /// <summary>False when its file could not be deleted; the conversation stays in the list then.</summary>
    public bool Delete(Guid id)
    {
        bool isGone;
        lock (_gate) isGone = DeleteUnlocked(id);
        Changed?.Invoke();
        return isGone;
    }

    /// <summary>Deletes every kept conversation, also those not read yet or not readable. False when a file is still there.</summary>
    public bool DeleteAll()
    {
        var isGone = true;
        lock (_gate)
        {
            _allDeleted = !_isLoaded;
            _conversations.Clear();
            _setAside = [];
            _canSave = _canOpen = true;
            if (files is not null) isGone = files.DeleteAll(directory);
            else try
            {
                if (Directory.Exists(directory))
                    // With what a crash left half written.
                    foreach (var file in Directory.GetFiles(directory, "*.json").Concat(Directory.GetFiles(directory, "*.tmp")))
                        if (!TryDelete(file)) isGone = false;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Conversations could not be deleted: {error.GetType().Name}");
                isGone = false;
            }
        }
        Changed?.Invoke();
        return isGone;
    }

    private bool DeleteUnlocked(Guid id)
    {
        if (!(files?.Delete(FileOf(id)) ?? TryDelete(FileOf(id)))) return false;
        _conversations.RemoveAll(c => c.Id == id);
        if (!_isLoaded) _deleted.Add(id);
        return true;
    }

    private bool TryDelete(string file)
    {
        try
        {
            if (File.Exists(file)) File.Delete(file);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"A conversation could not be deleted: {error.GetType().Name}");
            return false;
        }
    }

    // ---------------------------------------------------------------- files

    private string FileOf(Guid id) => Path.Combine(directory, id.ToString("D").ToUpperInvariant() + ".json");

    private void Load()
    {
        var loaded = new List<SavedConversation>();
        var unreadable = 0;
        var isWhole = true;
        if (files is not null) isWhole = LoadSealed(files, loaded);
        else try
        {
            if (Directory.Exists(directory))
                foreach (var file in Directory.GetFiles(directory, "*.json"))
                {
                    if (Read(file) is { } conversation) loaded.Add(conversation);
                    else unreadable++;
                }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Conversations could not be read: {error.GetType().Name}");
        }
        // They stay where they are, for a newer Thambi or a Mac.
        if (unreadable > 0) _log.Warn($"{unreadable} kept conversation(s) could not be read");
        lock (_gate)
        {
            // Anything saved while loading is newer than its file.
            if (!_allDeleted) _conversations.AddRange(loaded.Where(l => !_deleted.Contains(l.Id) && !_conversations.Exists(c => c.Id == l.Id)).ToArray());
            _deleted.Clear();
            // With all of them deleted there is nothing left to open.
            _isLoaded = _canOpen = isWhole || _allDeleted;
            if (files is not null && !_allDeleted) _setAside = files.SetAsideNames(directory);
            if (!_isLoaded) _loading = null;
        }
        Changed?.Invoke();
    }

    /// <summary>False when some can't be opened right now. They are still there.</summary>
    private bool LoadSealed(SealedFiles sealedFiles, List<SavedConversation> loaded)
    {
        if (sealedFiles.Files(directory) is not { } paths) return false;
        var isWhole = true;
        foreach (var path in paths)
        {
            var file = sealedFiles.Load<SavedConversation>(path, text => text.Length > MaximumFileBytes ? null : Parsed(text, path));
            if (file.Value is { } conversation) loaded.Add(conversation);
            else if (file.State == SealedState.NotNow) isWhole = false;
        }
        if (!isWhole) _log.Warn("Some kept conversations can't be opened right now");
        return isWhole;
    }

    /// <summary>Null when the file makes no sense, or is a copy under another name (its conversation is there already).</summary>
    private static SavedConversation? Read(string file)
    {
        try
        {
            return new FileInfo(file).Length > MaximumFileBytes ? null : Parsed(File.ReadAllText(file), file);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static SavedConversation? Parsed(string text, string file)
    {
        var conversation = JsonSerializer.Deserialize<StoredConversation>(text, StoredJson.Options)?.ToConversation();
        return conversation is not null && Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var id) && id == conversation.Id ? conversation : null;
    }
}

/// <summary>A conversation as the Mac writes it (Swift Codable). Swift needs every key that is not marked with a question mark there.</summary>
internal sealed class StoredConversation
{
    public string? Id { get; set; }
    public string? Subject { get; set; }
    public double CreatedAt { get; set; } = double.NaN;
    public double UpdatedAt { get; set; } = double.NaN;
    public List<Message?>? Messages { get; set; }

    public sealed class Message
    {
        public bool IsStudent { get; set; }
        public string? Text { get; set; }
        public List<Source?>? Sources { get; set; }
        public List<int>? CitedNumbers { get; set; }
        public string? Subject { get; set; }
        /// <summary>The marks: 0, 2, 5, 10 or 16.</summary>
        public int? Format { get; set; }
        public double? CostRupees { get; set; }
        public string? SavedNotePath { get; set; }
        public string? LocalModel { get; set; }
        public Asked? AskedWith { get; set; }
        public double? WrittenAt { get; set; }
        /// <summary>Only ever true, or left out.</summary>
        public bool? IsSum { get; set; }
    }

    public sealed class Asked
    {
        public double At { get; set; } = double.NaN;
        public string? Mode { get; set; }
        public string? Language { get; set; }
        public string? Materials { get; set; }

        /// <summary>Null when a part is missing: then that answer is not shown again.</summary>
        public AskedWith? ToAskedWith() =>
            DataFiles.FromAppleSeconds(At) is { } at && Mode is not null && Language is not null && Materials is not null ? new AskedWith(at, Mode, Language, Materials) : null;
    }

    public sealed class Source
    {
        public int Number { get; set; }
        [JsonPropertyName("materialID")] public string? MaterialId { get; set; }
        public string? MaterialTitle { get; set; }
        public string? Subject { get; set; }
        public int? Page { get; set; }
        public string? Text { get; set; }
        public double Score { get; set; }
    }

    public static StoredConversation From(SavedConversation conversation) => new()
    {
        Id = conversation.Id.ToString("D").ToUpperInvariant(),
        Subject = conversation.Subject,
        CreatedAt = DataFiles.AppleSeconds(conversation.CreatedAt),
        UpdatedAt = DataFiles.AppleSeconds(conversation.UpdatedAt),
        Messages = conversation.Messages.Select(message => (Message?)new Message
        {
            IsStudent = message.IsStudent,
            Text = message.Text,
            Sources = message.Sources.Select(source => (Source?)new Source
            {
                Number = source.Number,
                MaterialId = source.MaterialId.ToString("D").ToUpperInvariant(),
                MaterialTitle = source.MaterialTitle,
                Subject = source.Subject,
                Page = source.Page,
                Text = source.Text,
                // JSON has no word for "not a number", and writing one throws.
                Score = double.IsFinite(source.Score) ? source.Score : 0,
            }).ToList(),
            CitedNumbers = message.CitedNumbers.ToList(),
            Subject = message.Subject,
            Format = (int?)message.Format,
            CostRupees = message.CostRupees is { } cost && double.IsFinite(cost) ? cost : null,
            SavedNotePath = message.SavedNotePath,
            LocalModel = message.LocalModel,
            AskedWith = message.AskedWith is { } asked
                ? new Asked { At = DataFiles.AppleSeconds(asked.At), Mode = asked.Mode, Language = asked.Language, Materials = asked.Materials } : null,
            WrittenAt = message.WrittenAt is { } written ? DataFiles.AppleSeconds(written) : null,
            IsSum = message.IsSum ? true : null,
        }).ToList(),
    };

    /// <summary>Null when the id, a date or the messages are missing. One damaged message or passage costs only itself.</summary>
    public SavedConversation? ToConversation()
    {
        if (!Guid.TryParse(Id, out var id) || DataFiles.FromAppleSeconds(CreatedAt) is not { } createdAt || DataFiles.FromAppleSeconds(UpdatedAt) is not { } updatedAt) return null;
        var messages = (Messages ?? []).OfType<Message>().Where(message => message.Text is not null).Select(message => new ConversationMessage
        {
            IsStudent = message.IsStudent,
            Text = message.Text ?? "",
            Sources = (message.Sources ?? []).OfType<Source>()
                .Select(source => new StudySource(source.Number, Guid.TryParse(source.MaterialId, out var material) ? material : Guid.Empty,
                    source.MaterialTitle ?? "", source.Subject ?? "", source.Page, source.Text ?? "", source.Score)).ToArray(),
            CitedNumbers = message.CitedNumbers ?? [],
            Subject = message.Subject,
            Format = message.Format is { } marks && Enum.IsDefined((StudyAnswerFormat)marks) ? (StudyAnswerFormat)marks : null,
            CostRupees = message.CostRupees,
            SavedNotePath = message.SavedNotePath,
            LocalModel = message.LocalModel,
            AskedWith = message.AskedWith?.ToAskedWith(),
            WrittenAt = message.WrittenAt is { } written ? DataFiles.FromAppleSeconds(written) : null,
            IsSum = message.IsSum == true,
        }).ToArray();
        return messages.Length == 0 ? null
            : ConversationRules.Prepared(new SavedConversation { Id = id, Subject = Subject, CreatedAt = createdAt, UpdatedAt = updatedAt, Messages = messages });
    }
}
