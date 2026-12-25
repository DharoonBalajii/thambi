using System.Text.RegularExpressions;
using Thambi.Core.Study;

namespace Thambi.Core.Notes;

/// <summary>
/// How a note is named and laid out as a Markdown file (saveNote in StudyLibraryStore.swift, and the
/// editor in NotesPage.swift): the title is the file's name and its first line.
/// </summary>
public static class NoteFileRules
{
    public const string UntitledTitle = "Untitled note";
    public const int MaximumNameCharacters = 60;
    public const int MaximumFirstWordsCharacters = 80;
    /// <summary>Windows allows 255 with the ending and a number. An emoji can be many UTF-16 units and still one character.</summary>
    private const int MaximumNameLength = 200;

    // The Mac's list, and what Windows refuses besides.
    private static readonly Regex NotInAName = new(@"[/:\\?%*|""<>\x00-\x1F]", RegexOptions.CultureInvariant);
    private static readonly Regex DeviceName = new(@"^(?:con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|$)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>The title as a file name, without ".md". Never empty, and never a path to somewhere else.</summary>
    public static string FileName(string title)
    {
        var name = ReadableText.Prefix(NotInAName.Replace(title, "-").Trim(), MaximumNameCharacters);
        while (name.Length > MaximumNameLength) name = ReadableText.Prefix(name, ReadableText.Count(name) - 1);
        name = name.TrimEnd();
        if (name.Length == 0 || name[0] == '.') return "Note";
        // Windows keeps these names for devices, whatever comes behind the dot.
        return DeviceName.IsMatch(name) ? "Note " + name : name;
    }

    /// <summary>What is written to the file.</summary>
    public static string Document(string title, string text) => $"# {Regex.Replace(title, "[\r\n]+", " ")}\n\n{WithPlainLineEnds(text)}";

    /// <summary>What the editor shows of a file: the text without its title.</summary>
    public static string Body(string document)
    {
        var text = WithPlainLineEnds(document);
        if (!text.StartsWith("# ", StringComparison.Ordinal)) return text;
        var end = text.IndexOf('\n');
        return end < 0 ? "" : text[end..].Trim('\n');
    }

    /// <summary>
    /// The title and the text of notes Thambi wrote: the title is their heading, or else the beginning
    /// of the first line, which then stays in the text.
    /// </summary>
    public static (string Title, string Text) FromWritten(string markdown)
    {
        var text = WithPlainLineEnds(markdown).Trim();
        var end = text.IndexOf('\n');
        var first = end < 0 ? text : text[..end];
        var heading = Regex.Match(first, "^#{1,6} +(.+)$", RegexOptions.CultureInvariant);
        var title = ReadableText.Prefix(FirstWords(heading.Success ? heading.Groups[1].Value : first), MaximumNameCharacters).Trim();
        var rest = !heading.Success ? text : end < 0 ? "" : text[end..].Trim('\n');
        return (title.Length == 0 ? "Notes from Thambi" : title, rest);
    }

    /// <summary>A new note nobody typed anything into is not kept. One that was saved before is, also when it is emptied.</summary>
    public static bool IsWorthSaving(string text, bool isNew) => !isNew || !string.IsNullOrWhiteSpace(text);

    /// <summary>The beginning of the text on one line, without Markdown, for the list.</summary>
    public static string FirstWords(string document)
    {
        var lines = NotesMarkdown.Lines(ReadableText.Prefix(Body(document), 800)).Select(line => line.Kind == NoteLineKind.Table
            ? string.Join(' ', line.TableRows.SelectMany(row => row).Select(cell => NotesMarkdown.PlainText(cell)))
            : line.PlainText);
        return ReadableText.Prefix(Regex.Replace(string.Join(' ', lines), @"\s+", " ").Trim(), MaximumFirstWordsCharacters);
    }

    /// <summary>A text box on Windows ends its lines with "\r", Notepad with "\r\n". Files have "\n", as on the Mac.</summary>
    private static string WithPlainLineEnds(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');
}
