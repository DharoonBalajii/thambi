using System.Security;
using Thambi.Core.Library;

namespace Thambi.Services.Library;

/// <summary>One file to add, and the subject it goes to.</summary>
public sealed record FileToAdd(string Path, string Subject);

/// <summary>
/// What the student chose or dropped, with folders opened up (add(_:subject:) in
/// StudyLibraryStore.swift). A folder's name is the subject unless one is given. Links and hidden
/// files are skipped, so a shared folder of "notes" can't point at any file on this PC, whose text
/// would then be sent with questions. The walk stops early, so a whole drive can't stall the app.
/// </summary>
/// <param name="NotAdded">Files the student chose themselves that can't be read, with the reason.</param>
/// <param name="OtherFiles">Files inside a folder that are no study material (music, programs).</param>
/// <param name="LeftOut">Files beyond the most that are added at a time, without those that are in the library already.</param>
/// <param name="StoppedEarly">The folder is so large that not all of it was looked at.</param>
public sealed record ImportSelection(IReadOnlyList<FileToAdd> Files, IReadOnlyList<(string File, string Reason)> NotAdded, int OtherFiles, int LeftOut, bool StoppedEarly)
{
    public const int MaximumFiles = 200;
    public const int MaximumVisited = 20_000;
    public const string GeneralSubject = "General";

    private static readonly EnumerationOptions Listing = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };

    /// <summary>What to say about files that were left out, or null.</summary>
    public string? LeftOutText =>
        StoppedEarly ? "This folder is very large, so Thambi stopped looking part of the way. Add the folders inside it one by one."
        : LeftOut == 0 ? null
        : $"{MaximumFiles} files are added at a time, so {(LeftOut == 1 ? "1 was" : $"{LeftOut} were")} left out. Add the same again for the rest.";

    /// <summary>Looks at the disk, so not on the UI thread.</summary>
    /// <param name="library">What is there already. When there are too many files, new ones go first.</param>
    public static ImportSelection Of(IReadOnlyList<string> paths, string? subject, IReadOnlyList<StudyMaterial> library, CancellationToken cancellationToken = default, int maximumFiles = MaximumFiles)
    {
        var given = string.IsNullOrWhiteSpace(subject) ? null : StudyLibrary.CleanedSubjectName(subject);
        var files = new List<FileToAdd>();
        var notAdded = new List<(string File, string Reason)>();
        // Windows takes capitals and small letters in a path for the same.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var (otherFiles, visited, stoppedEarly) = (0, 0, false);

        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.Exists(path))
            {
                var folder = new DirectoryInfo(path);
                var folderSubject = given ?? StudyLibrary.CleanedSubjectName(folder.Name);
                foreach (var file in FilesIn(folder))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (++visited > MaximumVisited)
                    {
                        stoppedEarly = true;
                        break;
                    }
                    if (StudyLibrary.KindForFileExtension(file.Extension) is null) otherFiles++;
                    else if (seen.Add(file.FullName)) files.Add(new FileToAdd(file.FullName, folderSubject));
                }
            }
            else if (!File.Exists(path)) notAdded.Add((Path.GetFileName(path), "the file is not there any more"));
            else if (StudyLibrary.KindForFileExtension(Path.GetExtension(path)) is null) notAdded.Add((Path.GetFileName(path), StudyLibraryStore.UnreadableKind));
            else if (seen.Add(path)) files.Add(new FileToAdd(path, given ?? GeneralSubject));
        }
        if (files.Count <= maximumFiles) return new ImportSelection(files, notAdded, otherFiles, 0, stoppedEarly);

        var known = library.Select(material => material.SourcePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The sort is stable: the files keep their order otherwise.
        var ordered = files.OrderBy(file => known.Contains(file.Path)).ToArray();
        return new ImportSelection(ordered[..maximumFiles], notAdded, otherFiles, ordered[maximumFiles..].Count(file => !known.Contains(file.Path)), stoppedEarly);
    }

    /// <summary>
    /// The files of a folder and of those inside it, each folder by name. No link is followed, so
    /// nothing outside the chosen folder is ever reached. (A file that is still in OneDrive is no link.)
    /// </summary>
    private static IEnumerable<FileInfo> FilesIn(DirectoryInfo root)
    {
        var folders = new Stack<DirectoryInfo>();
        folders.Push(root);
        for (var opened = 0; opened < MaximumVisited && folders.TryPop(out var folder); opened++)
        {
            FileSystemInfo[] items;
            try
            {
                items = folder.EnumerateFileSystemInfos("*", Listing).Take(MaximumVisited + 1)
                    .Where(item => !item.Name.StartsWith('.') && item.LinkTarget is null)
                    .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException) { continue; }
            foreach (var file in items.OfType<FileInfo>()) yield return file;
            foreach (var inner in items.OfType<DirectoryInfo>().Reverse()) folders.Push(inner);
        }
    }
}
