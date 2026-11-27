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
    public string LogFile => Path.Combine(Root, "thambi.log");
    /// <summary>A git-ignored key file the student may drop here once; imported, then deleted.</summary>
    public string KeyImportFile => Path.Combine(Root, "thambi-keys.env");

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(LibraryDirectory);
        Directory.CreateDirectory(NotesDirectory);
    }
}
