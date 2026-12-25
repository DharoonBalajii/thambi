using System.Text.RegularExpressions;

namespace Thambi.Core.Notes;

/// <summary>A text and the selected part of it. Start and End are the same when nothing is selected.</summary>
public sealed record EditedNote(string Text, int Start, int End);

/// <summary>
/// The buttons above a note: heading, list, bold and table. Each takes the text and what is selected,
/// and gives both back. Pressing it again takes the marks off again. The phone has the same rules
/// (mobile/lib/rules/note_edit.dart) and the same tests. Lines end with "\n".
/// </summary>
public static class NoteEditing
{
    private const string EmptyTable = "| Term | Meaning |\n| --- | --- |\n|  |  |\n|  |  |";

    private static readonly Regex HeadingMark = new(@"^#{1,6}[ \t]+", RegexOptions.CultureInvariant);
    private static readonly Regex ListMark = new(@"^[ \t]*[-*+][ \t]+", RegexOptions.CultureInvariant);
    private static readonly Regex AnyMark = new(@"^(#{1,6}[ \t]+|[ \t]*([-*+]|[0-9]{1,3}[.)])[ \t]+)", RegexOptions.CultureInvariant);

    /// <summary>Every selected line becomes a heading, or plain text again when all of them are one.</summary>
    public static EditedNote ToggleHeading(string text, int start, int end) => ToggleLines(text, start, end, HeadingMark, "## ");

    /// <summary>Every selected line becomes a list item, or plain text again when all of them are one.</summary>
    public static EditedNote ToggleList(string text, int start, int end) => ToggleLines(text, start, end, ListMark, "- ");

    private static EditedNote ToggleLines(string text, int start, int end, Regex has, string mark)
    {
        var (low, high) = Inside(text, start, end);
        var first = low == 0 ? 0 : text.LastIndexOf('\n', low - 1) + 1;
        var next = text.IndexOf('\n', high);
        var last = next < 0 ? text.Length : next;
        var lines = text[first..last].Split('\n');
        var filled = lines.Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
        var takesOff = filled.Length > 0 && filled.All(line => has.IsMatch(line));

        var written = new List<string>();
        var (newStart, newEnd) = (low, high);
        var at = first; // where this line starts in the old text
        foreach (var line in lines)
        {
            string old, fresh;
            if (takesOff) (old, fresh) = (has.Match(line).Value, "");
            else if (string.IsNullOrWhiteSpace(line) && lines.Length > 1) (old, fresh) = ("", ""); // the empty lines between paragraphs stay empty
            else if (has.IsMatch(line)) (old, fresh) = ("", "");
            else (old, fresh) = (AnyMark.Match(line).Value, mark); // a heading becomes a list item, not both
            written.Add(fresh + line[old.Length..]);
            // Both ends of the selection stay on the letter they were on.
            if (low > at || (low == at && old.Length == 0)) newStart += fresh.Length - Math.Min(low - at, old.Length);
            if (high > at || (high == at && old.Length == 0)) newEnd += fresh.Length - Math.Min(high - at, old.Length);
            at += line.Length + 1;
        }
        return new EditedNote(text[..first] + string.Join('\n', written) + text[last..], Math.Min(newStart, newEnd), newEnd);
    }

    /// <summary>
    /// The selected words become bold, or plain again. With nothing selected the marks are put around
    /// the place where the student goes on typing.
    /// </summary>
    public static EditedNote ToggleBold(string text, int start, int end)
    {
        var (low, high) = Inside(text, start, end);
        // Spaces at the ends stay outside: "** word**" would not be bold.
        while (low < high && char.IsWhiteSpace(text[low])) low++;
        while (high > low && char.IsWhiteSpace(text[high - 1])) high--;
        var (before, chosen, after) = (text[..low], text[low..high], text[high..]);
        if (before.EndsWith("**", StringComparison.Ordinal) && after.StartsWith("**", StringComparison.Ordinal))
            return new EditedNote(before[..^2] + chosen + after[2..], low - 2, high - 2);
        if (chosen.Length == 0) return new EditedNote(before + "****" + after, low + 2, low + 2);
        if (chosen.Length > 4 && chosen.StartsWith("**", StringComparison.Ordinal) && chosen.EndsWith("**", StringComparison.Ordinal)
            && !chosen[2..^2].Contains("**", StringComparison.Ordinal))
            return new EditedNote(before + chosen[2..^2] + after, low, high - 4);

        // Bold ends with its line, so each line gets its own marks, after "- " or "## ".
        var bold = string.Join('\n', chosen.Split('\n').Select(line =>
        {
            var mark = AnyMark.Match(line).Value;
            var words = line[mark.Length..].TrimEnd().Replace("**", "", StringComparison.Ordinal);
            return string.IsNullOrWhiteSpace(words) ? line : $"{mark}**{words}**";
        }));
        // One piece of a line stays selected without its marks, so that pressing again takes them off.
        var inner = !chosen.Contains('\n') && !AnyMark.IsMatch(chosen) ? 2 : 0;
        return new EditedNote(before + bold + after, low + inner, low + bold.Length - inner);
    }

    /// <summary>An empty table below the line the cursor is in, with its first heading selected.</summary>
    public static EditedNote InsertTable(string text, int start, int end)
    {
        var (_, high) = Inside(text, start, end);
        var next = text.IndexOf('\n', high);
        var at = next < 0 ? text.Length : next;
        // A table needs an empty line before it, or it would belong to the paragraph.
        var before = text[..at].TrimEnd('\n');
        var opening = before.Length == 0 ? "" : before + "\n\n";
        var rest = text[at..].TrimStart('\n');
        return new EditedNote(opening + EmptyTable + "\n\n" + rest, opening.Length + 2, opening.Length + 6);
    }

    /// <summary>A place outside the text never crashes. Below zero means there is no cursor: then the end of the text counts.</summary>
    private static (int Low, int High) Inside(string text, int start, int end)
    {
        if (start < 0 || end < 0) return (text.Length, text.Length);
        var (a, b) = (Math.Min(start, text.Length), Math.Min(end, text.Length));
        return a <= b ? (a, b) : (b, a);
    }
}
