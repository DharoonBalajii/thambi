using Thambi.Core.Notes;
using Windows.ApplicationModel.DataTransfer;

namespace Thambi.App;

/// <summary>
/// The only place that puts something on the clipboard. Windows can keep what is copied in the
/// clipboard history and send it to the student's other devices through Microsoft; notes, drawings
/// and friend codes are left out of both, so copying sends nothing anywhere.
/// </summary>
internal static class ClipboardCopy
{
    /// <summary>False when another program is holding the clipboard: then nothing was copied.</summary>
    public static bool Copy(DataPackage package)
    {
        try { return Clipboard.SetContentWithOptions(package, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false }); }
        catch (Exception) { return false; }
    }

    public static bool Copy(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        return Copy(package);
    }

    /// <summary>Stays on the clipboard after Thambi is closed.</summary>
    public static bool CopyToKeep(string text)
    {
        if (!Copy(text)) return false;
        try
        {
            Clipboard.Flush();
            return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>A note with its headings, lists and tables for Word, Google Docs and mail, and as plain text for the rest.</summary>
    public static bool CopyFormatted(string markdown)
    {
        var package = new DataPackage();
        // Older Windows programs need "\r\n", or all lines run into one.
        package.SetText(NotesMarkdown.PlainText(markdown).ReplaceLineEndings("\r\n"));
        package.SetHtmlFormat(HtmlFormatHelper.CreateHtmlFormat(NoteBlocks.Html(NoteBlocks.Blocks(markdown))));
        return Copy(package);
    }
}
