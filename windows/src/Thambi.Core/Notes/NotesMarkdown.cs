using System.Text.RegularExpressions;

namespace Thambi.Core.Notes;

public enum NoteLineKind { Heading, Bullet, Numbered, Paragraph, Table, Spacer }

/// <summary>One line of a note as it is shown. No Markdown characters are left in it.</summary>
public sealed record NoteLine
{
    public required NoteLineKind Kind { get; init; }
    public IReadOnlyList<NoteRun> Runs { get; init; } = [];
    /// <summary>How far a bullet or a number is moved in, 0 to 3.</summary>
    public int Level { get; init; }
    /// <summary>The number of a numbered line as it was written, "3".</summary>
    public string? Number { get; init; }
    /// <summary>Only for a table: rows of cells, every row with the same number of them.</summary>
    public IReadOnlyList<IReadOnlyList<IReadOnlyList<NoteRun>>> TableRows { get; init; } = [];
    /// <summary>The first row of the table names the columns.</summary>
    public bool HasHeader { get; init; }

    public string PlainText => NotesMarkdown.PlainText(Runs);
}

/// <summary>
/// Turns the Markdown of a note into lines to show (the display part of NotesMarkdown.swift):
/// real bullets, headings, bold text and tables, never a raw *, #, or |. When notes are written at
/// all, and how their wording is tidied, is in <see cref="NotesRules"/>.
/// </summary>
public static class NotesMarkdown
{
    public const int MaximumTableColumns = 6;

    public static IReadOnlyList<NoteLine> Lines(string markdown)
    {
        var lines = new List<NoteLine>();
        var rawLines = markdown.Replace("\r\n", "\n").Split('\n');
        for (var index = 0; index < rawLines.Length;)
        {
            // A run of "| a | b |" lines is one table.
            var tableLines = rawLines.Skip(index).TakeWhile(IsTableRow).ToArray();
            if (tableLines.Length > 0)
            {
                index += tableLines.Length;
                if (Table(tableLines) is { } table) lines.Add(table);
                continue;
            }

            var rawLine = rawLines[index++];
            var indentation = rawLine.TakeWhile(c => c is ' ' or '\t').Sum(c => c == '\t' ? 2 : 1);
            var level = Math.Min(3, indentation / 2);
            var content = rawLine.Trim();
            if (content.Length == 0)
            {
                if (lines.Count > 0 && lines[^1].Kind != NoteLineKind.Spacer) lines.Add(new NoteLine { Kind = NoteLineKind.Spacer });
                continue;
            }
            // Horizontal rules (---, ***) carry no content.
            if (Regex.IsMatch(content, @"^([-*_]\s*){3,}$")) continue;

            if (Regex.Match(content, @"^#{1,6}\s+") is { Success: true } heading)
                lines.Add(new NoteLine { Kind = NoteLineKind.Heading, Runs = InlineMarkdown.Runs(content[heading.Length..]) });
            else if (Regex.Match(content, @"^[-*+•]\s+") is { Success: true } bullet)
                lines.Add(new NoteLine { Kind = NoteLineKind.Bullet, Level = level, Runs = InlineMarkdown.Runs(content[bullet.Length..]) });
            else if (Regex.Match(content, @"^(\d{1,3})[.)]\s+") is { Success: true } number)
                lines.Add(new NoteLine { Kind = NoteLineKind.Numbered, Level = level, Number = number.Groups[1].Value, Runs = InlineMarkdown.Runs(content[number.Length..]) });
            else
                lines.Add(new NoteLine { Kind = NoteLineKind.Paragraph, Runs = InlineMarkdown.Runs(content) });
        }
        while (lines.Count > 0 && lines[^1].Kind == NoteLineKind.Spacer) lines.RemoveAt(lines.Count - 1);
        while (lines.Count > 0 && lines[0].Kind == NoteLineKind.Spacer) lines.RemoveAt(0);
        return lines;
    }

    private static bool IsTableRow(string rawLine)
    {
        var content = rawLine.Trim();
        return content.Length > 1 && content[0] == '|';
    }

    /// <summary>"| a | b |" as ["a", "b"].</summary>
    private static string[] Cells(string rawLine)
    {
        var content = rawLine.Trim()[1..];
        if (content.EndsWith('|')) content = content[..^1];
        return content.Split('|').Select(cell => cell.Trim()).ToArray();
    }

    private static NoteLine? Table(string[] sourceLines)
    {
        var rows = new List<string[]>();
        var hasHeader = false;
        for (var index = 0; index < sourceLines.Length; index++)
        {
            var cells = Cells(sourceLines[index]);
            // The "|---|:---:|" line under a table's header.
            if (cells.All(cell => Regex.IsMatch(cell, "^:?-+:?$")))
            {
                if (index == 1) hasHeader = true;
                continue;
            }
            if (cells.Take(MaximumTableColumns).Any(cell => cell.Length > 0)) rows.Add(cells.Take(MaximumTableColumns).ToArray());
        }
        if (rows.Count == 0) return null;
        var columns = rows.Max(row => row.Length);
        return new NoteLine
        {
            Kind = NoteLineKind.Table,
            HasHeader = hasHeader && rows.Count > 1,
            TableRows = rows.Select(row => (IReadOnlyList<IReadOnlyList<NoteRun>>)Enumerable.Range(0, columns)
                .Select(column => InlineMarkdown.Runs(column < row.Length ? row[column] : "")).ToArray()).ToArray(),
        };
    }

    /// <summary>
    /// Plain text for the Copy button: real bullets, no Markdown characters. The cells of a table are
    /// separated by tabs, so they paste into Word, Docs or Excel as a table.
    /// </summary>
    public static string PlainText(string markdown) => string.Join('\n', Lines(markdown).Select(line => line.Kind switch
    {
        NoteLineKind.Heading => line.PlainText.ToUpperInvariant(),
        NoteLineKind.Bullet => new string(' ', line.Level * 2) + "• " + line.PlainText,
        NoteLineKind.Numbered => new string(' ', line.Level * 2) + $"{line.Number}. " + line.PlainText,
        NoteLineKind.Table => string.Join('\n', line.TableRows.Select(row => string.Join('\t', row.Select(cell => PlainText(cell))))),
        _ => line.PlainText,
    }));

    public static string PlainText(IReadOnlyList<NoteRun> runs) => string.Concat(runs.Select(run => run.Text));

    /// <summary>
    /// Web pages and e-mail only. Notes are written by the model and may echo a document or a screen,
    /// so a link never opens a file, a network folder or another app's own address on this PC.
    /// </summary>
    public static bool IsSafeLink(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var address)) return false;
        if (address.Scheme == Uri.UriSchemeMailto) return true;
        // Uri is generous with slashes, and could take the x of "https:///x" for a host.
        return (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps) && address.Host.Length > 0
            && Regex.IsMatch(link, @"^[A-Za-z]+://[^/\\?#]");
    }
}
