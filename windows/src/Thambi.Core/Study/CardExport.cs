using System.Text;
using Thambi.Core.Planner;
using Thambi.Core.Practice;

namespace Thambi.Core.Study;

/// <summary>
/// Flashcards as a file for Anki or for a spreadsheet: the same rules as CardExport.swift, with the
/// same tests. A formula in a card is written the way the card shows it: x², not $x^2$.
/// Anki's rules: https://docs.ankiweb.net/importing/text-files.html
/// </summary>
public static class CardExport
{
    // ---------------------------------------------------------------- Anki

    /// <summary>
    /// Tab-separated text that Anki imports as front and back. The deck is the subject; without one,
    /// every card goes to the deck of its own subject, which Anki makes when it isn't there.
    /// </summary>
    public static string Anki(IEnumerable<StudyCard> cards, string? deck)
    {
        List<string> lines = ["#separator:tab", "#html:false"];
        if (deck is null) lines.AddRange(["#deck column:3", "#columns:Front\tBack\tDeck"]);
        else lines.AddRange([$"#deck:{DeckName(deck)}", "#columns:Front\tBack"]);
        foreach (var card in cards)
        {
            List<string> fields = [Shown(card.Front), Shown(card.Back)];
            if (deck is null) fields.Add(DeckName(card.Subject));
            lines.Add(string.Join('\t', fields.Select(AnkiField)));
        }
        return string.Join('\n', lines) + "\n";
    }

    /// <summary>One line, and never empty: Anki would take the next best deck.</summary>
    private static string DeckName(string subject)
    {
        var name = string.Join(' ', subject.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return name.Length == 0 ? "Thambi" : name;
    }

    // A line that begins with "#" is a comment for Anki, and "#include" is a good front.
    private static string AnkiField(string text) => text.StartsWith('#') || text.AsSpan().IndexOfAny('\t', '"', '\n') >= 0 ? Quoted(text) : text;

    // ---------------------------------------------------------------- spreadsheet

    /// <summary>
    /// A CSV file for Excel, Numbers and Google Sheets. It starts with the mark that tells Excel the
    /// text is UTF-8; without it Tamil and "é" come out as other letters. Write it as UTF-8 without
    /// adding that mark a second time (File.WriteAllText does that).
    /// </summary>
    public static string Csv(IEnumerable<StudyCard> cards, TimeZoneInfo? timeZone = null)
    {
        var text = new StringBuilder("\uFEFFFront,Back,Subject,Due\r\n");
        foreach (var card in cards)
        {
            var due = StudyDay.Key(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(card.Due, timeZone ?? TimeZoneInfo.Local).DateTime));
            string[] cells = [Shown(card.Front), Shown(card.Back), card.Subject, due];
            text.AppendJoin(',', cells.Select(CsvCell)).Append("\r\n");
        }
        return text.ToString();
    }

    /// <summary>
    /// A spreadsheet runs a cell that begins like a formula. Cards can come from a friend or a
    /// textbook, so an apostrophe in front makes it plain text.
    /// </summary>
    private static string CsvCell(string cell)
    {
        var text = WithPlainLineEnds(cell);
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\n') text = "'" + text;
        return text.AsSpan().IndexOfAny(',', '"', '\n') >= 0 ? Quoted(text) : text;
    }

    // ---------------------------------------------------------------- both

    private static string Shown(string text) => WithPlainLineEnds(StudyMath.WithInlineFormulas(text));

    private static string WithPlainLineEnds(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    private static string Quoted(string text) => "\"" + text.Replace("\"", "\"\"") + "\"";
}
