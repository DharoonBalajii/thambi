using Microsoft.VisualBasic.FileIO;

namespace Thambi.Platform.Windows.Shell;

/// <summary>Deletes a file the way File Explorer does, so that it can be brought back.</summary>
public static class RecycleBin
{
    /// <summary>Throws IOException or UnauthorizedAccessException when the file stays where it is.</summary>
    public static void Send(string path)
    {
        try { FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin); }
        // Windows asked (the file is too large for the Recycle Bin, or in use) and the student said no.
        catch (OperationCanceledException error) { throw new IOException("Not deleted", error); }
    }
}
