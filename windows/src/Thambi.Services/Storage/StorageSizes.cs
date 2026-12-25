namespace Thambi.Services.Storage;

/// <summary>What Thambi's own folder takes on the disk, in bytes (StorageSizes in AdminPage.swift).</summary>
public sealed record StorageSizes(long Library, long Notes, long Speech, long Usage, long Other)
{
    /// <summary>A folder with more files than this was not made by Thambi.</summary>
    private const int MostFiles = 200_000;

    public long Total => Library + Notes + Speech + Usage + Other;

    /// <summary>Walks the folder, so not on the window's thread. A file that can't be looked at counts as nothing.</summary>
    /// <param name="speechDirectory">The models that Thambi hears and speaks with on this PC.</param>
    public static StorageSizes Measure(AppPaths paths, string speechDirectory)
    {
        long library = 0, notes = 0, speech = 0, usage = 0, other = 0;
        // Links are left out: what they lead to is not in the folder.
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try
        {
            foreach (var file in new DirectoryInfo(paths.Root).EnumerateFiles("*", options).Take(MostFiles))
            {
                long bytes;
                try { bytes = file.Length; }
                catch (IOException) { continue; } // deleted this moment
                if (file.FullName.Equals(paths.UsageFile, StringComparison.OrdinalIgnoreCase) || file.FullName.Equals(paths.TimingsFile, StringComparison.OrdinalIgnoreCase)) usage += bytes;
                else if (IsInside(file.FullName, paths.LibraryDirectory)) library += bytes;
                else if (IsInside(file.FullName, paths.NotesDirectory)) notes += bytes;
                else if (IsInside(file.FullName, speechDirectory)) speech += bytes;
                else other += bytes;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* what was counted so far */ }
        return new StorageSizes(library, notes, speech, usage, other);
    }

    private static bool IsInside(string file, string directory) =>
        file.StartsWith(directory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
