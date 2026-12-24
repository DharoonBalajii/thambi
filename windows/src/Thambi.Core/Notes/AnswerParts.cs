using System.Text;
using Thambi.Core.Study;

namespace Thambi.Core.Notes;

/// <summary>A part of an answer or a note that is drawn in its own way. Two parts with the same text are equal.</summary>
public abstract record AnswerPart
{
    private AnswerPart() { }

    /// <summary>Markdown without code blocks and without formulas on their own: see <see cref="NotesMarkdown.Lines"/>.</summary>
    public sealed record Prose(string Markdown) : AnswerPart;
    public sealed record Code(string Text) : AnswerPart;
    /// <summary>The LaTeX of a formula on a line of its own.</summary>
    public sealed record Formula(string Latex) : AnswerPart;
}

/// <summary>
/// Splits an answer into what is drawn as text, as code and as formulas, the way the Mac does
/// (AnswerTextView in AskPage.swift). Text is also split at empty lines: while an answer is being
/// written only its last part changes, and everything above it can stay as it is.
/// </summary>
public static class AnswerParts
{
    private const string Fence = "```";

    public static IReadOnlyList<AnswerPart> Split(string markdown)
    {
        var parts = new List<AnswerPart>();
        var buffer = new List<string>();
        var isInCode = false;
        void Flush()
        {
            var text = string.Join('\n', buffer);
            buffer.Clear();
            if (string.IsNullOrWhiteSpace(text)) return;
            if (isInCode) parts.Add(new AnswerPart.Code(text));
            else AddText(parts, text);
        }
        foreach (var line in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            if (!line.TrimStart().StartsWith(Fence, StringComparison.Ordinal))
            {
                buffer.Add(line);
                continue;
            }
            Flush();
            isInCode = !isInCode;
        }
        // Code that is still being written has no closing fence yet.
        Flush();
        return parts;
    }

    /// <summary>How many parts at the start are the same in both, and so need not be drawn again.</summary>
    public static int SameAtStart(IReadOnlyList<AnswerPart> before, IReadOnlyList<AnswerPart> now)
    {
        var count = 0;
        while (count < before.Count && count < now.Count && before[count] == now[count]) count++;
        return count;
    }

    private static void AddText(List<AnswerPart> parts, string text)
    {
        foreach (var piece in StudyMath.Pieces(text))
        {
            if (piece.IsFormula) parts.Add(new AnswerPart.Formula(piece.Text));
            else AddParagraphs(parts, piece.Text);
        }
    }

    private static void AddParagraphs(List<AnswerPart> parts, string text)
    {
        var paragraph = new StringBuilder();
        void Flush()
        {
            if (paragraph.Length > 0) parts.Add(new AnswerPart.Prose(paragraph.ToString()));
            paragraph.Clear();
        }
        foreach (var line in text.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                Flush();
                continue;
            }
            // Spaces at the start stay: they say how deep a list goes.
            if (paragraph.Length > 0) paragraph.Append('\n');
            paragraph.Append(line);
        }
        Flush();
    }
}
