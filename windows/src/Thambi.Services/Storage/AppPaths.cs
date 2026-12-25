namespace Thambi.Services.Storage;

/// <summary>
/// Where Thambi keeps the student's files: %LOCALAPPDATA%\Thambi (not roamed to other PCs).
/// The layout matches the Mac's ~/Library/Application Support/Thambi, so a library folder copied
/// across opens as is. Tests pass their own root.
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Thambi");
    }

    public string Root { get; }
    public string MemoryFile => Path.Combine(Root, "memory.txt");
    public string DictionaryFile => Path.Combine(Root, "dictionary.txt");
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string LibraryDirectory => Path.Combine(Root, "Library");
    public string NotesDirectory => Path.Combine(Root, "Notes");
    public string PracticeDirectory => Path.Combine(Root, "Practice");
    public string FriendsDirectory => Path.Combine(Root, "Friends");
    public string OnlineFriendsDirectory => Path.Combine(FriendsDirectory, "Online");
    /// <summary>Kept Ask conversations, one file each.</summary>
    public string ConversationsDirectory => Path.Combine(Root, "Conversations");
    /// <summary>The concept map of each subject that has one, one file each.</summary>
    public string ConceptMapsDirectory => Path.Combine(Root, "ConceptMaps");
    /// <summary>Which note is the spoken revision of which file. The revisions themselves are notes.</summary>
    public string RevisionsFile => Path.Combine(Root, "Revisions", "revisions.json");
    /// <summary>The key that opens the conversations and friends' messages, wrapped by the Windows account.</summary>
    public string ConversationKeyFile => Path.Combine(Root, "conversation.key");
    /// <summary>The file of the sample subject, while the student has it.</summary>
    public string SampleDirectory => Path.Combine(Root, "Sample");
    /// <summary>What this PC and Thambi Cloud both had last ("Send to my phone"). Titles of notes are in it.</summary>
    public string SyncStateFile => Path.Combine(Root, "Sync", "state.json");
    /// <summary>Pages the student scanned with the phone, one PDF for each scan.</summary>
    public string FromPhoneDirectory => Path.Combine(Root, "From phone");
    /// <summary>One line of counts for each answer (the Usage page). Never sent anywhere.</summary>
    public string UsageFile => Path.Combine(Root, "usage.jsonl");
    /// <summary>Sound of a lecture that this PC could not write down fast enough: closed, and deleted as soon as it is read.</summary>
    public string LectureSoundDirectory => Path.Combine(Root, "Lecture");
    /// <summary>How long the student waited, in milliseconds (the Usage page). Never sent anywhere.</summary>
    public string TimingsFile => Path.Combine(Root, "timings.json");
    public string LogFile => Path.Combine(Root, "thambi.log");
    /// <summary>The minute each kind of connection was last used (the "What leaves this PC" page).</summary>
    public string NetworkUseFile => Path.Combine(Root, "network-last-used.json");
    /// <summary>A git-ignored key file the student may drop here once; imported, then deleted.</summary>
    public string KeyImportFile => Path.Combine(Root, "thambi-keys.env");

    /// <summary>The Notes folder was not there when Thambi started. The notes that were in it were not deleted one by one (PhoneSync.cs).</summary>
    public bool NotesFolderWasMissing { get; private set; }

    public void EnsureCreated()
    {
        NotesFolderWasMissing |= !Directory.Exists(NotesDirectory);
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(LibraryDirectory);
        Directory.CreateDirectory(NotesDirectory);
    }
}
