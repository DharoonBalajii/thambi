using System.Text;
using System.Text.RegularExpressions;

namespace Thambi.Core.Notes;

/// <summary>A part of a note that takes lines of its own.</summary>
public abstract record NoteBlock
{
    public sealed record Heading(int Level, IReadOnlyList<NoteRun> Runs) : NoteBlock;
    public sealed record Paragraph(IReadOnlyList<NoteRun> Runs) : NoteBlock;
    public sealed record Bullet(IReadOnlyList<NoteRun> Runs) : NoteBlock;
    public sealed record Numbered(IReadOnlyList<NoteRun> Runs) : NoteBlock;
    public sealed record Quote(IReadOnlyList<NoteRun> Runs) : NoteBlock;
    public sealed record Code(string Text, string Language) : NoteBlock;
    public sealed record Formula(string Text) : NoteBlock;
    public sealed record Divider : NoteBlock;
    /// <summary>The first row names the columns. Every row has the same number of cells.</summary>
    public sealed record Table(IReadOnlyList<IReadOnlyList<string>> Rows) : NoteBlock;
}

/// <summary>
/// A Markdown note as blocks, for formatted text that Google Docs, Word and mail take from the
/// clipboard (NoteBlocks.swift).
/// </summary>
public static class NoteBlocks
{
    /// <summary>No sentence is this long. Such a line is kept as it is, so odd text can't keep the app busy.</summary>
    private const int MaximumLineCharacters = 10_000;

    // ---------------------------------------------------------------- reading Markdown

    public static IReadOnlyList<NoteBlock> Blocks(string markdown)
    {
        var blocks = new List<NoteBlock>();
        var paragraph = new List<string>();
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        void Flush()
        {
            if (paragraph.Count > 0) blocks.Add(new NoteBlock.Paragraph(Runs(string.Join(' ', paragraph))));
            paragraph.Clear();
        }
        var index = 0;
        while (index < lines.Length)
        {
            var line = lines[index++].Trim();
            if (line.Length == 0)
            {
                Flush();
                continue;
            }
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                Flush();
                var code = new List<string>();
                while (index < lines.Length && !lines[index].Trim().StartsWith("```", StringComparison.Ordinal)) code.Add(lines[index++]);
                index++;
                blocks.Add(new NoteBlock.Code(string.Join('\n', code), line[3..].Trim()));
                continue;
            }
            if (line.StartsWith("$$", StringComparison.Ordinal))
            {
                Flush();
                var formula = new StringBuilder();
                var rest = line[2..];
                while (true)
                {
                    var end = rest.IndexOf("$$", StringComparison.Ordinal);
                    formula.Append(end < 0 ? rest : rest[..end]);
                    if (end >= 0 || index >= lines.Length) break;
                    formula.Append('\n');
                    rest = lines[index++];
                }
                if (formula.ToString().Trim() is { Length: > 0 } text) blocks.Add(new NoteBlock.Formula(text));
                continue;
            }
            if (Regex.IsMatch(line, @"^(-{3,}|\*{3,}|_{3,})$"))
            {
                Flush();
                blocks.Add(new NoteBlock.Divider());
            }
            else if (Regex.Match(line, @"^(#{1,6})\s+") is { Success: true } heading)
            {
                Flush();
                blocks.Add(new NoteBlock.Heading(heading.Groups[1].Length, Runs(line[heading.Length..])));
            }
            else if (Regex.Match(line, @"^[-*•+]\s+") is { Success: true } bullet)
            {
                Flush();
                blocks.Add(new NoteBlock.Bullet(Runs(line[bullet.Length..])));
            }
            else if (Regex.Match(line, @"^\d{1,3}[.)]\s+") is { Success: true } number)
            {
                Flush();
                blocks.Add(new NoteBlock.Numbered(Runs(line[number.Length..])));
            }
            else if (line[0] == '>')
            {
                Flush();
                blocks.Add(new NoteBlock.Quote(Runs(line[1..].Trim())));
            }
            else if (IsTableRow(line))
            {
                Flush();
                var rows = new List<string[]> { Cells(line) };
                for (; index < lines.Length && IsTableRow(lines[index].Trim()); index++)
                {
                    var row = Cells(lines[index].Trim());
                    // The "|---|---|" line under the names of the columns.
                    if (!row.All(cell => Regex.IsMatch(cell, "^:?-+:?$"))) rows.Add(row);
                }
                var columns = rows.Max(row => row.Length);
                blocks.Add(new NoteBlock.Table(rows
                    .Select(row => (IReadOnlyList<string>)Enumerable.Range(0, columns).Select(column => column < row.Length ? row[column] : "").ToArray()).ToArray()));
            }
            else paragraph.Add(line);
        }
        Flush();
        return blocks;
    }

    private static bool IsTableRow(string line) => line.Length > 2 && line[0] == '|' && line[^1] == '|';

    private static string[] Cells(string line) => line[1..^1].Split('|').Select(cell => cell.Trim()).ToArray();

    // The Mac's \w: a letter with an Indian vowel sign is part of its word there, but not for C#'s \w.
    private const string InWord = @"[\w\p{M}\u200C\u200D]";
    private static readonly Regex Inline = new(
        @"\*\*(.+?)\*\*|__(.+?)__|`([^`]+)`|\$([^$\n]+)\$|\[([^\]]+)\]\((https?://[^)\s]+)\)"
        + $@"|(?<!\*|{InWord})\*(?=\S)([^*\n]+)(?<=\S)\*(?!\*|{InWord})|(?<!{InWord})_(?=\S)([^_\n]+)(?<=\S)_(?!{InWord})", RegexOptions.CultureInvariant);

    /// <summary>**bold**, *italic*, `code`, $formula$ and [links](https://…). Anything unmatched stays as typed.</summary>
    public static IReadOnlyList<NoteRun> Runs(string text)
    {
        if (text.Length > MaximumLineCharacters) return [new NoteRun(text)];
        var runs = new List<NoteRun>();
        var position = 0;
        foreach (Match match in Inline.Matches(text))
        {
            if (match.Index > position) runs.Add(new NoteRun(text[position..match.Index]));
            string? Group(int number) => match.Groups[number].Success ? match.Groups[number].Value : null;
            if ((Group(1) ?? Group(2)) is { } bold) runs.Add(new NoteRun(bold, IsBold: true));
            else if ((Group(3) ?? Group(4)) is { } code) runs.Add(new NoteRun(code, IsCode: true));
            else if (Group(5) is { } label) runs.Add(new NoteRun(label, Link: Group(6)));
            else if ((Group(7) ?? Group(8)) is { } italic) runs.Add(new NoteRun(italic, IsItalic: true));
            position = match.Index + match.Length;
        }
        if (position < text.Length) runs.Add(new NoteRun(text[position..]));
        return runs;
    }

    // ---------------------------------------------------------------- HTML (pastes as formatted text)

    public static string Html(IReadOnlyList<NoteBlock> blocks)
    {
        var output = new StringBuilder("<meta charset=\"utf-8\">");
        var list = "";
        void Close()
        {
            if (list.Length > 0) output.Append($"</{list}>");
            list = "";
        }
        void Item(string kind, IReadOnlyList<NoteRun> runs)
        {
            if (list != kind)
            {
                Close();
                output.Append($"<{kind}>");
                list = kind;
            }
            output.Append($"<li>{InlineHtml(runs)}</li>");
        }
        foreach (var block in blocks)
        {
            if (block is not (NoteBlock.Bullet or NoteBlock.Numbered)) Close();
            switch (block)
            {
                case NoteBlock.Bullet bullet: Item("ul", bullet.Runs); break;
                case NoteBlock.Numbered numbered: Item("ol", numbered.Runs); break;
                case NoteBlock.Heading heading:
                    var level = Math.Min(heading.Level, 4);
                    output.Append($"<h{level}>{InlineHtml(heading.Runs)}</h{level}>");
                    break;
                case NoteBlock.Paragraph paragraph: output.Append($"<p>{InlineHtml(paragraph.Runs)}</p>"); break;
                case NoteBlock.Quote quote: output.Append($"<blockquote>{InlineHtml(quote.Runs)}</blockquote>"); break;
                case NoteBlock.Code code: output.Append($"<pre><code>{Escaped(code.Text)}</code></pre>"); break;
                case NoteBlock.Formula formula: output.Append($"<p><code>{Escaped(formula.Text)}</code></p>"); break;
                case NoteBlock.Divider: output.Append("<hr>"); break;
                case NoteBlock.Table table:
                    output.Append("<table>");
                    for (var row = 0; row < table.Rows.Count; row++)
                    {
                        var cell = row == 0 ? "th" : "td";
                        output.Append("<tr>").AppendJoin("", table.Rows[row].Select(text => $"<{cell}>{InlineHtml(Runs(text))}</{cell}>")).Append("</tr>");
                    }
                    output.Append("</table>");
                    break;
            }
        }
        Close();
        return output.ToString();
    }

    private static string InlineHtml(IReadOnlyList<NoteRun> runs) => string.Concat(runs.Select(run =>
    {
        var text = Escaped(run.Text);
        if (run.IsCode) text = $"<code>{text}</code>";
        if (run.IsBold) text = $"<b>{text}</b>";
        if (run.IsItalic) text = $"<i>{text}</i>";
        return run.Link is { } link ? $"<a href=\"{Escaped(link)}\">{text}</a>" : text;
    }));

    private static string Escaped(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
