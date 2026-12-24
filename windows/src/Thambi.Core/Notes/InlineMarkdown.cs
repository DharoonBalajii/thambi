using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Thambi.Core.Notes;

/// <summary>A stretch of a line that is written one way.</summary>
public sealed record NoteRun(string Text, bool IsBold = false, bool IsItalic = false, bool IsCode = false, bool IsStruck = false, string? Link = null);

/// <summary>
/// The marks inside one line of a note: **bold**, *italic*, `code`, ~~struck out~~, links and bare web
/// addresses. The Mac hands this to Apple's Markdown reader. That one follows the CommonMark and
/// GitHub rules, so those are the rules here, and both platforms test the same lines.
/// Only ~~two~~ tildes strike out. Apple's also takes single ones, and then loses those in "5~10 ms or 20~30 ms".
/// </summary>
internal static class InlineMarkdown
{
    /// <summary>No sentence is this long. Such a line is shown as it is, so odd text can't keep the app busy.</summary>
    private const int MaximumCharacters = 10_000;

    public static IReadOnlyList<NoteRun> Runs(string text) =>
        text.Length > MaximumCharacters ? [new NoteRun(text)] : WithoutLeftovers(WithMailLinks(Merged(new Reader(text).Read())));

    /// <summary>Text, or a run of marks that may still turn out to open or close something.</summary>
    private sealed class Piece
    {
        public required string Text { get; set; }
        public int Index { get; set; }
        public bool IsBold { get; set; }
        public bool IsItalic { get; set; }
        public bool IsCode { get; set; }
        public bool IsStruck { get; set; }
        public string? Link { get; set; }
        /// <summary>'*', '_' or '~' for a run of marks, and how many there were at first.</summary>
        public char Mark { get; init; }
        public int Length { get; init; }
        public bool CanOpen { get; init; }
        public bool CanClose { get; init; }
    }

    /// <summary>An open "[" or "![". <paramref name="FirstMark"/> is where the marks inside it begin.</summary>
    private sealed record Bracket(Piece Piece, bool IsImage, int FirstMark)
    {
        public bool CanBeLink { get; set; } = true;
    }

    private static readonly Regex Entity = new(@"\G&(?:#[0-9]{1,7}|#[xX][0-9a-fA-F]{1,6}|[A-Za-z][A-Za-z0-9]{1,31});", RegexOptions.CultureInvariant);
    private static readonly Regex AngleAddress = new(@"\G<([A-Za-z][A-Za-z0-9.+-]{1,31}:[^\x00-\x20<>]*)>", RegexOptions.CultureInvariant);
    private static readonly Regex AngleMail = new(@"\G<([A-Za-z0-9.!#$%&'*+/=?^_`{|}~-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*)>", RegexOptions.CultureInvariant);
    /// <summary>A tag stays in the text as typed, but the marks inside it are no emphasis.</summary>
    private static readonly Regex Tag = new(
        @"\G<(?:/[A-Za-z][A-Za-z0-9-]*\s*|[A-Za-z][A-Za-z0-9-]*(?>\s+[A-Za-z_:][A-Za-z0-9_.:-]*(?>\s*=\s*(?:[^\s""'=<>`]+|'[^']*'|""[^""]*""))?)*\s*/?|!--.*?--)>", RegexOptions.CultureInvariant);
    private static readonly Regex LinkTitle = new(@"\G\s+(?:""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*'|\((?:[^()\\]|\\.)*\))", RegexOptions.CultureInvariant);
    private static readonly Regex BareAddress = new(@"\G(?:[Hh][Tt][Tt][Pp][Ss]?://|[Ff][Tt][Pp]://)[A-Za-z0-9][^ \t\r\n\v\f<]*", RegexOptions.CultureInvariant);
    private static readonly Regex BareSite = new(@"\Gwww\.[^ \t\r\n\v\f<]+", RegexOptions.CultureInvariant);
    private static readonly Regex BareMail = new(@"(?<![A-Za-z0-9.+_-])[A-Za-z0-9.+_-]+@(?:[A-Za-z0-9_-]|\.(?=[A-Za-z0-9]))+", RegexOptions.CultureInvariant);

    private sealed class Reader(string text)
    {
        private readonly List<Piece> _pieces = [];
        private readonly List<Piece> _marks = [];
        private readonly List<Bracket> _brackets = [];
        private readonly StringBuilder _plain = new();
        private int _at;

        public List<Piece> Read()
        {
            while (_at < text.Length)
            {
                var next = text[_at];
                if (next == '\\') ReadEscape();
                else if (next == '`') ReadCode();
                else if (next == '&') ReadEntity();
                else if (next == '<') ReadAngle();
                else if (next is '*' or '_' or '~') ReadMarks();
                else if (next == '[') OpenBracket("[");
                else if (next == '!' && _at + 1 < text.Length && text[_at + 1] == '[') OpenBracket("![");
                else if (next == ']') CloseBracket();
                else if (!ReadAddress()) TakePlain(1);
            }
            Flush();
            PairMarks(0);
            return _pieces;
        }

        private void TakePlain(int count)
        {
            _plain.Append(text, _at, count);
            _at += count;
        }

        private void Flush()
        {
            if (_plain.Length == 0) return;
            _pieces.Add(new Piece { Text = _plain.ToString(), Index = _pieces.Count });
            _plain.Clear();
        }

        private Piece Add(Piece piece)
        {
            Flush();
            piece.Index = _pieces.Count;
            _pieces.Add(piece);
            return piece;
        }

        private void ReadEscape()
        {
            if (_at + 1 < text.Length && IsAsciiPunctuation(text[_at + 1])) _at++;
            TakePlain(1);
        }

        private void ReadCode()
        {
            var ticks = CountFrom(_at);
            var start = _at + ticks;
            for (var end = text.IndexOf('`', start); end >= 0; end = text.IndexOf('`', end))
            {
                var closing = CountFrom(end);
                if (closing == ticks)
                {
                    var code = text[start..end];
                    // The space inside each end only holds a tick: "`` ` ``".
                    if (code.Length > 1 && code[0] == ' ' && code[^1] == ' ' && code.Trim(' ').Length > 0) code = code[1..^1];
                    Add(new Piece { Text = code, IsCode = true });
                    _at = end + ticks;
                    return;
                }
                end += closing;
            }
            TakePlain(ticks);
        }

        private void ReadEntity()
        {
            var entity = Entity.Match(text, _at);
            if (entity.Success && Decoded(entity.Value) is { } character)
            {
                _plain.Append(character);
                _at += entity.Length;
            }
            else TakePlain(1);
        }

        private void ReadAngle()
        {
            if (AngleAddress.Match(text, _at) is { Success: true } address) AddLink(address.Groups[1].Value, address.Groups[1].Value, address.Length);
            else if (AngleMail.Match(text, _at) is { Success: true } mail) AddLink(mail.Groups[1].Value, "mailto:" + mail.Groups[1].Value, mail.Length);
            else if (Tag.Match(text, _at) is { Success: true } tag) TakePlain(tag.Length);
            else TakePlain(1);
        }

        private void AddLink(string label, string address, int length)
        {
            Add(new Piece { Text = label, Link = address });
            _at += length;
        }

        /// <summary>A web address nobody put in brackets. False when there is none here.</summary>
        private bool ReadAddress()
        {
            // Inside a bracket it is the label of a link, or it would run on through the bracket: "[https://a.b](https://a.b)".
            if (_brackets.Any(b => b.CanBeLink)) return false;
            var before = _at == 0 ? ' ' : text[_at - 1];
            Match found;
            if (text[_at] is 'h' or 'H' or 'f' or 'F' && !char.IsAsciiLetter(before)) found = BareAddress.Match(text, _at);
            else if (text[_at] == 'w' && (IsAsciiSpace(before) || before is '*' or '_' or '~' or '(')) found = BareSite.Match(text, _at);
            else return false;
            if (!found.Success) return false;
            var address = found.Value[..EndOfAddress(found.Value)];
            AddLink(address, text[_at] == 'w' ? "http://" + address : address, address.Length);
            return true;
        }

        private void ReadMarks()
        {
            var mark = text[_at];
            var count = CountFrom(_at);
            char before = _at == 0 ? ' ' : text[_at - 1], after = _at + count == text.Length ? ' ' : text[_at + count];
            // Marks open towards a word and close behind one. Between two letters both are possible.
            var opens = !IsSpace(after) && (!IsPunctuation(after) || IsSpace(before) || IsPunctuation(before));
            var closes = !IsSpace(before) && (!IsPunctuation(before) || IsSpace(after) || IsPunctuation(after));
            var piece = Add(new Piece
            {
                Text = new string(mark, count),
                Mark = mark,
                Length = count,
                // "snake_case_name" has no italics in it.
                CanOpen = opens && (mark != '_' || !closes || IsPunctuation(before)),
                CanClose = closes && (mark != '_' || !opens || IsPunctuation(after)),
            });
            if (mark != '~' || count == 2) _marks.Add(piece);
            _at += count;
        }

        /// <summary>Goes through the marks from this one on, and gives the text between each pair its look.</summary>
        private void PairMarks(int first)
        {
            var at = first;
            while (at < _marks.Count)
            {
                var closer = _marks[at];
                if (!closer.CanClose)
                {
                    at++;
                    continue;
                }
                var match = at - 1;
                while (match >= first && !IsPair(_marks[match], closer)) match--;
                if (match < first)
                {
                    if (closer.CanOpen) at++;
                    else _marks.RemoveAt(at);
                    continue;
                }
                var opener = _marks[match];
                var used = opener.Text.Length > 1 && closer.Text.Length > 1 ? 2 : 1;
                foreach (var piece in _pieces.GetRange(opener.Index + 1, closer.Index - opener.Index - 1))
                {
                    if (closer.Mark == '~') piece.IsStruck = true;
                    else if (used == 2) piece.IsBold = true;
                    else piece.IsItalic = true;
                }
                opener.Text = opener.Text[used..];
                closer.Text = closer.Text[used..];
                // Marks between the two can't reach out of them any more.
                _marks.RemoveRange(match + 1, at - match - 1);
                at = match + 1;
                if (closer.Text.Length == 0) _marks.RemoveAt(at);
                if (opener.Text.Length == 0)
                {
                    _marks.RemoveAt(match);
                    at--;
                }
            }
            _marks.RemoveRange(first, _marks.Count - first);
        }

        /// <summary>CommonMark's rule of three keeps "*a**b*" from pairing one star with two.</summary>
        private static bool IsPair(Piece opener, Piece closer) => opener.CanOpen && opener.Mark == closer.Mark
            && (!(closer.CanOpen || opener.CanClose) || closer.Length % 3 == 0 || (opener.Length + closer.Length) % 3 != 0);

        private void OpenBracket(string mark)
        {
            _brackets.Add(new Bracket(Add(new Piece { Text = mark }), mark.Length == 2, _marks.Count));
            _at += mark.Length;
        }

        private void CloseBracket()
        {
            var bracket = _brackets.LastOrDefault();
            if (bracket is not null) _brackets.RemoveAt(_brackets.Count - 1);
            if (bracket is not { CanBeLink: true } || ReadTarget(_at + 1) is not { } address)
            {
                TakePlain(1);
                return;
            }
            Flush();
            PairMarks(bracket.FirstMark);
            bracket.Piece.Text = "";
            // Of a picture only its description is shown.
            if (bracket.IsImage) return;
            foreach (var piece in _pieces.Skip(bracket.Piece.Index)) piece.Link = address;
            // There are no links inside links.
            foreach (var outer in _brackets.Where(b => !b.IsImage)) outer.CanBeLink = false;
        }

        /// <summary>The address in <c>(address "title")</c>, and moves behind it. Null when the label is no link.</summary>
        private string? ReadTarget(int at)
        {
            if (at >= text.Length || text[at] != '(') return null;
            at = AfterSpaces(at + 1);
            int start, end;
            if (at < text.Length && text[at] == '<')
            {
                start = end = at + 1;
                while (end < text.Length && text[end] is not '<' and not '>') end += text[end] == '\\' ? 2 : 1;
                if (end >= text.Length || text[end] != '>') return null;
                at = end + 1;
            }
            else
            {
                start = at;
                // Brackets in an address count as part of it when they come in pairs: ".../Paging_(memory)".
                for (var open = 0; at < text.Length && !IsAsciiSpace(text[at]); at++)
                {
                    if (text[at] == '\\' && at + 1 < text.Length && IsAsciiPunctuation(text[at + 1])) at++;
                    else if (text[at] == '(') open++;
                    else if (text[at] == ')' && open-- == 0) break;
                }
                end = at;
            }
            var title = LinkTitle.Match(text, at);
            var close = AfterSpaces(title.Success ? at + title.Length : at);
            if (close >= text.Length || text[close] != ')') return null;
            _at = close + 1;
            return Unescaped(text[start..end]);
        }

        private int AfterSpaces(int at)
        {
            while (at < text.Length && IsAsciiSpace(text[at])) at++;
            return at;
        }

        /// <summary>How many of the same character stand here in a row.</summary>
        private int CountFrom(int start)
        {
            var end = start;
            while (end < text.Length && text[end] == text[start]) end++;
            return end - start;
        }
    }

    private static List<NoteRun> Merged(List<Piece> pieces)
    {
        var runs = new List<NoteRun>();
        foreach (var piece in pieces.Where(p => p.Text.Length > 0))
        {
            var run = new NoteRun(piece.Text, piece.IsBold, piece.IsItalic, piece.IsCode, piece.IsStruck, SafeLink(piece.Link));
            if (runs.Count > 0 && (runs[^1] with { Text = run.Text }) == run) runs[^1] = run with { Text = runs[^1].Text + run.Text };
            else runs.Add(run);
        }
        return runs;
    }

    /// <summary>"a@b.co" without brackets. It comes last, because its underlines may have been marks.</summary>
    private static List<NoteRun> WithMailLinks(List<NoteRun> runs)
    {
        if (!runs.Any(run => run.Text.Contains('@'))) return runs;
        var result = new List<NoteRun>();
        foreach (var run in runs)
        {
            if (run.IsCode || run.Link is not null)
            {
                result.Add(run);
                continue;
            }
            var from = 0;
            foreach (Match mail in BareMail.Matches(run.Text))
            {
                var domain = mail.Value[(mail.Value.IndexOf('@') + 1)..];
                if (!domain.Contains('.') || !char.IsAsciiLetter(domain[^1])) continue;
                if (mail.Index > from) result.Add(run with { Text = run.Text[from..mail.Index] });
                result.Add(run with { Text = mail.Value, Link = "mailto:" + mail.Value });
                from = mail.Index + mail.Length;
            }
            if (from < run.Text.Length) result.Add(run with { Text = run.Text[from..] });
        }
        return result;
    }

    /// <summary>
    /// Marks that opened nothing never reach the page: they go, and so does the look of the whole
    /// line, because it can't be known which half of it was meant.
    /// </summary>
    private static IReadOnlyList<NoteRun> WithoutLeftovers(List<NoteRun> runs)
    {
        var text = string.Concat(runs.Select(run => run.Text));
        if (!text.Contains("**") && !text.Contains("__") && !Regex.IsMatch(text, @"(^|\s)\*(\S)|(\S)\*(\s|$)")) return runs;
        text = text.Replace("**", "").Replace("__", "");
        text = Regex.Replace(text, @"(^|\s)\*(?=\S)", "$1");
        text = Regex.Replace(text, @"(?<=\S)\*(?=\s|$)", "");
        return text.Length == 0 ? [] : [new NoteRun(text)];
    }

    /// <summary>"See https://example.com/a." The full stop ends the sentence, not the address.</summary>
    private static int EndOfAddress(string address)
    {
        var end = address.Length;
        while (end > 0)
        {
            var last = address[end - 1];
            if (last is '?' or '!' or '.' or ',' or ':' or '*' or '_' or '~' or '\'' or '"') end--;
            else if (last == ')' && address.AsSpan(0, end).Count(')') > address.AsSpan(0, end).Count('(')) end--;
            else if (last == ';')
            {
                // "&copy;" at the end belongs to the sentence as well.
                var letters = end - 1;
                while (letters > 0 && char.IsAsciiLetter(address[letters - 1])) letters--;
                end = letters > 0 && letters < end - 1 && address[letters - 1] == '&' ? letters - 1 : end - 1;
            }
            else break;
        }
        return end;
    }

    /// <summary>The address as something to open, or null when it goes anywhere but to a web page or e-mail.</summary>
    private static string? SafeLink(string? address)
    {
        var link = address?.Replace(" ", "%20");
        return link is not null && NotesMarkdown.IsSafeLink(link) ? link : null;
    }

    private static string Unescaped(string address)
    {
        var plain = new StringBuilder(address.Length);
        for (var at = 0; at < address.Length; at++)
        {
            if (address[at] == '\\' && at + 1 < address.Length && IsAsciiPunctuation(address[at + 1])) plain.Append(address[++at]);
            else if (address[at] == '&' && Entity.Match(address, at) is { Success: true } entity && Decoded(entity.Value) is { } character)
            {
                plain.Append(character);
                at += entity.Length - 1;
            }
            else plain.Append(address[at]);
        }
        return plain.ToString();
    }

    /// <summary>"&amp;lt;" and "&amp;#8377;" as their characters. Null for a name that is not known here (only HTML 4's are).</summary>
    private static string? Decoded(string entity)
    {
        if (entity[1] != '#')
        {
            var character = WebUtility.HtmlDecode(entity);
            return character == entity ? null : character;
        }
        var isHex = entity[2] is 'x' or 'X';
        var value = int.Parse(entity.AsSpan(isHex ? 3 : 2, entity.Length - (isHex ? 4 : 3)), isHex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture);
        return value > 0 && Rune.IsValid(value) ? new Rune(value).ToString() : "\uFFFD";
    }

    private static bool IsSpace(char character) => char.IsWhiteSpace(character);
    private static bool IsAsciiSpace(char character) => character is ' ' or (>= '\t' and <= '\r');
    private static bool IsPunctuation(char character) => IsAsciiPunctuation(character) || char.IsPunctuation(character);
    private static bool IsAsciiPunctuation(char character) =>
        character is (>= '!' and <= '/') or (>= ':' and <= '@') or (>= '[' and <= '`') or (>= '{' and <= '~');
}
