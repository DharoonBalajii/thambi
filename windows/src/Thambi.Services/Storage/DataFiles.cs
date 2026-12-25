using System.Text;
using Thambi.Core;

namespace Thambi.Services.Storage;

/// <summary>
/// Thambi's own small files (ThambiFiles.swift): replaced as a whole or not at all, and one that
/// can't be read is kept under another name, so starting empty never writes over it.
/// </summary>
internal static class DataFiles
{
    /// <summary>Writes beside the file, then moves it into place. A full disk leaves the old file whole, and throws.</summary>
    public static void Write(string path, string contents) => Write(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(contents));

    public static void Write(string path, byte[] contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // A temporary name of its own, so two saves at once can't collide.
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            WriteToDisk(temporary, contents);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) try { File.Delete(temporary); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Writes a file and waits until it really is on the disk. Without that, a file that was just moved into
    /// place can be full of zeros after the power went out: Windows keeps the new name before the new contents.
    /// </summary>
    public static void WriteToDisk(string file, byte[] contents)
    {
        using var stream = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(contents);
        stream.Flush(flushToDisk: true);
    }

    /// <summary>The same with text, as UTF-8.</summary>
    public static void WriteToDisk(string file, string contents) => WriteToDisk(file, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(contents));

    /// <summary>
    /// The text of a file. A virus scanner or a backup may have it open just now, so it is tried for almost
    /// half a second before it throws: a store that began empty would look as if everything was gone.
    /// </summary>
    public static string ReadText(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return File.ReadAllText(path); }
            catch (Exception error) when (attempt < 5 && IsHeldByOthers(error)) { Thread.Sleep(100); }
        }
    }

    private static bool IsHeldByOthers(Exception error) =>
        error is IOException or UnauthorizedAccessException && error is not (FileNotFoundException or DirectoryNotFoundException);

    /// <summary>Renames a file that can't be read to <c>name.bad-yyyyMMdd-HHmmss</c>. False when it is still in its place.</summary>
    /// <param name="what">What the log calls it ("Study answers"). Never a file name of the student's.</param>
    public static bool MoveAside(string path, string what, IThambiLog log)
    {
        try
        {
            if (!File.Exists(path)) return true;
            File.Move(path, $"{path}.bad-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: false);
            log.Warn($"{what} could not be read; the file was kept beside the new one");
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.Warn($"{what} could not be read or moved aside: {error.GetType().Name}");
            return false;
        }
    }

    /// <summary>The Mac's dates: seconds since 1 January 2001.</summary>
    public static double AppleSeconds(DateTimeOffset time) => (time - new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero)).TotalSeconds;

    /// <summary>Such a date read back, or null when a damaged number is no date at all (AddSeconds would throw).</summary>
    public static DateTimeOffset? FromAppleSeconds(double seconds)
    {
        var start = new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return seconds >= (DateTimeOffset.MinValue - start).TotalSeconds && seconds < (DateTimeOffset.MaxValue - start).TotalSeconds ? start.AddSeconds(seconds) : null;
    }
}
