using System.Text;
using System.Text.RegularExpressions;

namespace Thambi.Core.Study;

/// <summary>How a sign in a formula is written: a letter that stands for a number leans, a word or a number does not.</summary>
public enum MathStyle { Variable, Upright, Bold, Symbol }

/// <summary>A formula as a tree (MathNode in StudyMath.swift).</summary>
public abstract record MathNode
{
    private MathNode() { }

    public sealed record Text(string Value, MathStyle Style) : MathNode;

    public sealed record Row(IReadOnlyList<MathNode> Nodes) : MathNode
    {
        public bool Equals(Row? other) => other is not null && Nodes.SequenceEqual(other.Nodes);
        public override int GetHashCode() => Hash(Nodes);
    }

    public sealed record Fraction(MathNode Top, MathNode Bottom) : MathNode;
    public sealed record Binomial(MathNode Top, MathNode Bottom) : MathNode;
    public sealed record Root(MathNode Body, MathNode? Index) : MathNode;

    /// <summary><see cref="IsStacked"/>: sub and sup go under and over (sums, limits) instead of beside.</summary>
    public sealed record Script(MathNode Base, MathNode? Sub, MathNode? Sup, bool IsStacked) : MathNode;

    public sealed record Accent(MathNode Base, string Mark) : MathNode;
    public sealed record Delimited(string Left, MathNode Body, string Right) : MathNode;

    public sealed record Matrix(IReadOnlyList<IReadOnlyList<MathNode>> Rows, string Left, string Right) : MathNode
    {
        public bool Equals(Matrix? other) =>
            other is not null && Left == other.Left && Right == other.Right && Rows.Count == other.Rows.Count
            && Rows.Zip(other.Rows).All(pair => pair.First.SequenceEqual(pair.Second));

        public override int GetHashCode() => HashCode.Combine(Left, Right, Hash(Rows.SelectMany(row => row)));
    }

    /// <summary>Width in ems.</summary>
    public sealed record Space(double Width) : MathNode;

    private static int Hash(IEnumerable<MathNode> nodes)
    {
        var hash = new HashCode();
        foreach (var node in nodes) hash.Add(node);
        return hash.ToHashCode();
    }
}

/// <summary>A part of an answer. <see cref="Text"/> is what to show as it is, or the LaTeX of a formula on its own.</summary>
public sealed record MathPiece(string Text, bool IsFormula);

/// <summary>
/// Reads the part of LaTeX that college answers use, so formulas are drawn as formulas instead of
/// shown as code (StudyMath.swift). Anything it doesn't know is left readable rather than lost.
/// The examples in Tests/fixtures/study/formulas.json are checked on both platforms.
/// </summary>
public static class StudyMath
{
    /// <summary>
    /// Commands inside commands go no deeper than this. A real formula has five or six levels; without
    /// a limit a damaged one could use up the stack, which ends the whole app on Windows.
    /// </summary>
    public const int MaximumNesting = 60;

    /// <summary>An answer is at most a few thousand characters; anything longer is not a formula.</summary>
    public const int MaximumCharacters = 4_000;

    private static readonly MathNode Nothing = new MathNode.Row([]);

    // ---------------------------------------------------------------- finding formulas in an answer

    private static readonly Regex OwnLineFormula = new(@"\$\$([\s\S]+?)\$\$|\\\[([\s\S]+?)\\\]", RegexOptions.CultureInvariant);

    // Code in backticks comes first, so it is passed over whole. \w on the Mac also takes vowel signs
    // (Tamil, Hindi) and joiners; .NET's leaves them out, so they are named here.
    private static readonly Regex InlineFormula = new(
        @"`[^`\n]*`|\\\(([^\n]+?)\\\)|(?<![\\$\w\p{M}\p{Nl}\u200c\u200d])\$(?![\s$])([^$\n]{1,300}?)(?<![\s\\])\$(?![\d$])",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// Splits an answer at formulas on their own ($$…$$ or \[…\]); formulas inside a line become
    /// readable Unicode in the text.
    /// </summary>
    public static IReadOnlyList<MathPiece> Pieces(string answer)
    {
        if (!answer.Contains('$') && !answer.Contains(@"\(") && !answer.Contains(@"\[")) return [new MathPiece(answer, IsFormula: false)];
        var pieces = new List<MathPiece>();
        var position = 0;
        void AddText(string text)
        {
            if (text.Trim().Length > 0) pieces.Add(new MathPiece(WithInlineFormulas(text), IsFormula: false));
        }
        foreach (Match match in OwnLineFormula.Matches(answer))
        {
            var body = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            AddText(answer[position..match.Index]);
            pieces.Add(new MathPiece(body.Trim(), IsFormula: true));
            position = match.Index + match.Length;
        }
        AddText(answer[position..]);
        return pieces;
    }

    /// <summary>The whole answer with every formula in readable Unicode, for copying and for voices.</summary>
    public static string Readable(string answer) =>
        string.Concat(Pieces(answer).Select(piece => piece.IsFormula ? $"\n{Linear(Parse(piece.Text))}\n" : piece.Text));

    /// <summary>"$x^2$ and \(y_1\)" → "x² and y₁". Money ("$5 to $10") and code stay as they are.</summary>
    public static string WithInlineFormulas(string text)
    {
        if (!text.Contains('$') && !text.Contains(@"\(")) return text;
        return InlineFormula.Replace(text, match =>
            match.Groups[1].Success ? Linear(Parse(match.Groups[1].Value))
            : match.Groups[2].Success && LooksLikeMath(match.Groups[2].Value) ? Linear(Parse(match.Groups[2].Value))
            : match.Value);
    }

    private static bool LooksLikeMath(string body)
    {
        if (body.AsSpan().IndexOfAny(@"\^_=<>+") >= 0) return true;
        // "$n$", "$O(n)$", "$2x$", but not "$5-", "$10 per month" or a sentence between two prices.
        return SwiftText.Characters(body).Any(SwiftText.IsLetter) && !body.Contains(' ') && SwiftText.Count(body) <= 24;
    }

    // ---------------------------------------------------------------- reading LaTeX

    public static MathNode Parse(string latex) => new Parser(SwiftText.Characters(latex, MaximumCharacters)).Row(stop: null);

    private sealed class Parser(List<string> latex)
    {
        private int _position;
        private int _depth;
        private int _nesting;

        private string? Current => _position < latex.Count ? latex[_position] : null;

        private void SkipSpaces()
        {
            while (Current is { } character && SwiftText.IsWhiteSpace(character)) _position++;
        }

        private bool IsNext(string text)
        {
            if (_position + text.Length > latex.Count) return false;
            for (var i = 0; i < text.Length; i++)
            {
                var character = latex[_position + i];
                if (character.Length != 1 || character[0] != text[i]) return false;
            }
            return true;
        }

        /// <summary>The whole command: \right, but not \rightarrow.</summary>
        private bool StartsCommand(string name)
        {
            if (!IsNext(@"\" + name)) return false;
            var next = _position + 1 + name.Length;
            return next == latex.Count || !IsAsciiLetter(latex[next]);
        }

        private static bool IsAsciiLetter(string character) => character.Length == 1 && char.IsAsciiLetter(character[0]);

        /// <summary>Reads until <paramref name="stop"/> (which it consumes), the end, or something that belongs to whoever called.</summary>
        public MathNode Row(string? stop)
        {
            _depth++;
            var nodes = new List<MathNode>();
            while (_position < latex.Count)
            {
                SkipSpaces();
                if (_position >= latex.Count) break;
                if (stop is not null && IsNext(stop)) { _position += stop.Length; break; }
                if (stop != "}" && IsNext("}")) { _position++; continue; }
                if (StartsCommand("right") || StartsCommand("end") || IsNext("&") || IsNext(@"\\"))
                {
                    if (stop is not null || _depth != 1) break;
                    // Stray at the top level: an aligned formula without its wrapper.
                    if (IsNext("&"))
                    {
                        _position++;
                    }
                    else if (IsNext(@"\\"))
                    {
                        _position += 2;
                        nodes.Add(new MathNode.Space(1));
                    }
                    else
                    {
                        Command();
                        Group();
                    }
                    continue;
                }
                if (Atom() is { } node) nodes.Add(Scripts(node));
            }
            _depth--;
            return nodes.Count == 1 ? nodes[0] : new MathNode.Row(nodes);
        }

        /// <summary>Attaches _ and ^ to what came before.</summary>
        private MathNode Scripts(MathNode node)
        {
            MathNode? sub = null, sup = null;
            var stacked = StacksLimits(node);
            while (true)
            {
                SkipSpaces();
                if (IsNext(@"\limits")) { _position += 7; stacked = true; continue; }
                if (IsNext(@"\nolimits")) { _position += 9; stacked = false; continue; }
                if (Current == "_" && sub is null) { _position++; sub = Argument(); continue; }
                if (Current == "^" && sup is null) { _position++; sup = Argument(); continue; }
                if (Current == "'")
                {
                    var primes = "";
                    while (Current == "'") { primes += "′"; _position++; }
                    var mark = new MathNode.Text(primes, MathStyle.Symbol);
                    sup = sup is null ? mark : new MathNode.Row([mark, sup]);
                    continue;
                }
                break;
            }
            return sub is null && sup is null ? node : new MathNode.Script(node, sub, sup, stacked);
        }

        /// <summary>One thing: a group, a command, or a single character.</summary>
        private MathNode Argument()
        {
            SkipSpaces();
            if (Current is not { } character) return Nothing;
            if (character == "{") return Group();
            if (character == @"\") return Atom() ?? Nothing;
            _position++;
            return Character(character);
        }

        private MathNode Group()
        {
            SkipSpaces();
            if (Current != "{") return Nothing;
            _position++;
            // Nested deeper than any real formula: skip the brace, keep going.
            return _depth < 40 ? Row(stop: "}") : Nothing;
        }

        /// <summary>The raw text inside braces, for \text{…} and environment names.</summary>
        private string RawGroup()
        {
            SkipSpaces();
            if (Current != "{") return "";
            _position++;
            var level = 1;
            var text = new StringBuilder();
            while (Current is { } character)
            {
                _position++;
                if (character == "{") level++;
                else if (character == "}" && --level == 0) break;
                text.Append(character);
            }
            return text.ToString();
        }

        private string Command()
        {
            _position++;
            if (Current is not { } first) return "";
            if (!SwiftText.IsLetter(first)) { _position++; return first; }
            var name = new StringBuilder();
            while (Current is { } character && IsAsciiLetter(character)) { name.Append(character); _position++; }
            return name.ToString();
        }

        private string Delimiter()
        {
            SkipSpaces();
            if (Current is not { } character) return "";
            if (character != @"\")
            {
                _position++;
                return character == "." ? "" : character;
            }
            return Command() switch
            {
                "{" or "lbrace" => "{",
                "}" or "rbrace" => "}",
                "|" or "Vert" => "‖",
                "vert" => "|",
                "langle" => "⟨",
                "rangle" => "⟩",
                "lfloor" => "⌊",
                "rfloor" => "⌋",
                "lceil" => "⌈",
                "rceil" => "⌉",
                _ => "",
            };
        }

        /// <summary>One sign, number, group or command, or null for a backslash with nothing after it.</summary>
        private MathNode? Atom()
        {
            if (Current is not { } character) return null;
            _nesting++;
            var node = _nesting > MaximumNesting ? Plain(character) : Atom(character);
            _nesting--;
            return node;
        }

        /// <summary>Too deep to be a formula: the name or the sign as it is, with nothing inside it.</summary>
        private MathNode Plain(string character)
        {
            if (character == @"\") return new MathNode.Text(Command(), MathStyle.Upright);
            _position++;
            return Character(character);
        }

        private MathNode? Atom(string character)
        {
            if (character == "{") return Group();
            if (character != @"\")
            {
                // A number stays together, so a superscript goes on all of it.
                if (SwiftText.IsNumber(character)) return new MathNode.Text(Number(), MathStyle.Upright);
                _position++;
                return character == "~" ? new MathNode.Space(0.33) : Character(character);
            }
            var name = Command();
            switch (name)
            {
                case "":
                    return null;
                case "frac" or "dfrac" or "tfrac" or "cfrac":
                {
                    var top = Argument();
                    return new MathNode.Fraction(top, Argument());
                }
                case "binom" or "dbinom" or "tbinom":
                {
                    var top = Argument();
                    return new MathNode.Binomial(top, Argument());
                }
                case "sqrt":
                {
                    SkipSpaces();
                    MathNode? index = null;
                    if (Current == "[")
                    {
                        _position++;
                        index = Row(stop: "]");
                    }
                    return new MathNode.Root(Argument(), index);
                }
                case "text" or "textrm" or "mathrm" or "operatorname" or "textit" or "textsf" or "mathsf" or "texttt" or "mathtt" or "mbox":
                    if (Current == "*") _position++;
                    return new MathNode.Text(RawGroup().Replace(@"\", ""), MathStyle.Upright);
                case "textbf" or "mathbf" or "boldsymbol" or "bm" or "pmb":
                    return new MathNode.Text(Linear(Argument()), MathStyle.Bold);
                case "mathbb":
                    return new MathNode.Text(string.Concat(SwiftText.Characters(RawGroup()).Select(letter => DoubleStruck.GetValueOrDefault(letter, letter))), MathStyle.Upright);
                case "mathcal" or "mathscr":
                    return new MathNode.Text(string.Concat(SwiftText.Characters(RawGroup()).Select(letter => ScriptLetters.GetValueOrDefault(letter, letter))), MathStyle.Upright);
                case "mathit":
                    return Argument();
                case "displaystyle" or "textstyle" or "scriptstyle" or "nonumber" or "notag"
                    or "big" or "Big" or "bigg" or "Bigg" or "bigl" or "bigr" or "Bigl" or "Bigr":
                    return Nothing;
                case "hat" or "widehat":
                    return new MathNode.Accent(Argument(), "^");
                case "bar" or "overline":
                    return new MathNode.Accent(Argument(), "‾");
                case "vec" or "overrightarrow":
                    return new MathNode.Accent(Argument(), "→");
                case "dot":
                    return new MathNode.Accent(Argument(), "˙");
                case "ddot":
                    return new MathNode.Accent(Argument(), "¨");
                case "tilde" or "widetilde":
                    return new MathNode.Accent(Argument(), "~");
                case "color":
                    RawGroup();
                    return Nothing;
                case "textcolor":
                    RawGroup();
                    return Argument();
                case "underline" or "boxed" or "cancel" or "phantom" or "underbrace" or "overbrace" or "hphantom" or "vphantom":
                    return Argument();
                case "left":
                {
                    var opening = Delimiter();
                    var body = Row(stop: null);
                    var closing = "";
                    if (StartsCommand("right"))
                    {
                        _position += 6;
                        closing = Delimiter();
                    }
                    return new MathNode.Delimited(opening, body, closing);
                }
                case "begin":
                    return Table(RawGroup());
                case "," or ":" or ">":
                    return new MathNode.Space(0.2);
                case ";" or " ":
                    return new MathNode.Space(0.3);
                case "!":
                    return Nothing;
                case "quad":
                    return new MathNode.Space(1);
                case "qquad":
                    return new MathNode.Space(2);
                case "tag" or "label":
                    RawGroup();
                    return Nothing;
                case "overset" or "stackrel":
                {
                    var top = Argument();
                    return new MathNode.Script(Argument(), Sub: null, Sup: top, IsStacked: true);
                }
                case "underset":
                {
                    var bottom = Argument();
                    return new MathNode.Script(Argument(), Sub: bottom, Sup: null, IsStacked: true);
                }
                case "pmod":
                    return new MathNode.Row([new MathNode.Space(0.3), new MathNode.Text("(mod ", MathStyle.Upright), Argument(), new MathNode.Text(")", MathStyle.Upright)]);
                case "not":
                {
                    // As one line "=" has a space on each side, so it is looked up without them.
                    var next = SwiftText.TrimSpaces(Linear(Argument()));
                    var sign = next switch { "=" => "≠", "∈" => "∉", "⊂" => "⊄", "≡" => "≢", _ => "¬" + next };
                    return new MathNode.Text(sign, MathStyle.Symbol);
                }
            }
            if (Symbols.TryGetValue(name, out var symbol)) return new MathNode.Text(symbol, GreekLower.Contains(name) ? MathStyle.Variable : MathStyle.Symbol);
            if (Functions.Contains(name)) return new MathNode.Text(name, MathStyle.Upright);
            if (!SwiftText.IsLetter(name)) return Character(name);
            // Unknown: shown by its name rather than dropped.
            return new MathNode.Text(name, MathStyle.Upright);
        }

        private string Number()
        {
            var number = new StringBuilder();
            while (Current is { } next && (SwiftText.IsNumber(next) || (next == "." && _position + 1 < latex.Count && SwiftText.IsNumber(latex[_position + 1]))))
            {
                number.Append(next);
                _position++;
            }
            return number.ToString();
        }

        /// <summary>A matrix, cases or aligned lines: \begin{name} … \end{name}.</summary>
        private MathNode Table(string name)
        {
            if (name.StartsWith("array", StringComparison.Ordinal) || name.StartsWith("alignat", StringComparison.Ordinal)) RawGroup();
            var rows = new List<List<MathNode>> { new() };
            for (var step = 0; step < 600 && _position < latex.Count; step++)
            {
                SkipSpaces();
                if (StartsCommand("end")) { _position += 4; RawGroup(); break; }
                if (IsNext(@"\\")) { _position += 2; rows.Add([]); continue; }
                if (IsNext(@"\hline")) { _position += 6; continue; }
                if (IsNext("&"))
                {
                    _position++;
                    // An empty cell before or between separators keeps its place.
                    SkipSpaces();
                    if (rows[^1].Count == 0) rows[^1].Add(Nothing);
                    if (IsNext("&") || IsNext(@"\\")) rows[^1].Add(Nothing);
                    continue;
                }
                if (StartsCommand("right")) { _position += 6; Delimiter(); continue; }
                var before = _position;
                rows[^1].Add(Row(stop: null));
                if (_position == before) _position++;
            }
            rows.RemoveAll(row => row.Count == 0);
            var columns = Math.Min(12, rows.Select(row => row.Count).DefaultIfEmpty(0).Max());
            var cells = new List<IReadOnlyList<MathNode>>();
            foreach (var row in rows.Take(30))
            {
                while (row.Count < columns) row.Add(Nothing);
                cells.Add(row.Take(columns).ToArray());
            }
            return name.Replace("*", "") switch
            {
                "pmatrix" => new MathNode.Matrix(cells, "(", ")"),
                "bmatrix" => new MathNode.Matrix(cells, "[", "]"),
                "Bmatrix" => new MathNode.Matrix(cells, "{", "}"),
                "vmatrix" => new MathNode.Matrix(cells, "|", "|"),
                "Vmatrix" => new MathNode.Matrix(cells, "‖", "‖"),
                "cases" => new MathNode.Matrix(cells, "{", ""),
                _ => new MathNode.Matrix(cells, "", ""),
            };
        }
    }

    private static MathNode Character(string character) => character switch
    {
        "*" => new MathNode.Text("∗", MathStyle.Symbol),
        "-" => new MathNode.Text("−", MathStyle.Symbol),
        "+" or "=" or "<" or ">" or "/" or ":" or "|" or "!" or "," or ";" or "(" or ")" or "[" or "]" or "." => new MathNode.Text(character, MathStyle.Symbol),
        _ => new MathNode.Text(character, SwiftText.IsLetter(character) ? MathStyle.Variable : MathStyle.Upright),
    };

    /// <summary>Signs and names whose limits go under and over them.</summary>
    public static bool StacksLimits(MathNode node) =>
        node is MathNode.Text { Value: "∑" or "∏" or "⋃" or "⋂" or "lim" or "max" or "min" or "sup" or "inf" or "argmax" or "argmin" };

    // ---------------------------------------------------------------- as one line of text

    public static string Linear(MathNode node)
    {
        switch (node)
        {
            case MathNode.Text text:
                if (text.Style != MathStyle.Symbol) return text.Value;
                if (IsSpaced(text.Value)) return $" {text.Value} ";
                return text.Value == "," ? ", " : text.Value;
            case MathNode.Row row:
                return LinearRow(row.Nodes);
            case MathNode.Fraction fraction:
                return $"{Wrapped(fraction.Top)}/{Wrapped(fraction.Bottom)}";
            case MathNode.Binomial binomial:
                return $"C({Linear(binomial.Top)}, {Linear(binomial.Bottom)})";
            case MathNode.Root root:
                return RootSign(root.Index) + Wrapped(root.Body);
            case MathNode.Script script:
                return (IsSimple(script.Base) ? Linear(script.Base) : $"({Linear(script.Base)})")
                    + (script.Sub is null ? "" : Lowered(Linear(script.Sub)))
                    + (script.Sup is null ? "" : Raised(Linear(script.Sup)));
            case MathNode.Accent accent:
                return Accented(Linear(accent.Base), accent.Mark);
            case MathNode.Delimited delimited:
                return delimited.Left + Linear(delimited.Body) + delimited.Right;
            case MathNode.Matrix matrix:
            {
                var separator = matrix.Left.Length == 0 && matrix.Right.Length == 0 ? " " : ", ";
                var rows = matrix.Rows.Select(cells => string.Join(separator, cells.Select(Linear).Where(cell => cell.Length > 0)));
                return matrix.Left + string.Join("; ", rows) + matrix.Right;
            }
            case MathNode.Space space:
                return space.Width >= 1 ? "  " : " ";
            default:
                return "";
        }
    }

    private static bool IsSpaced(string sign) =>
        sign is "=" or "<" or ">" or "≤" or "≥" or "≠" or "≈" or "→" or "⇒" or "⇔" or "∈" or "+" or "−" or "×" or "·" or "∗" or "∝" or "≡" or "±" or "⊂" or "⊆" or "∪" or "∩" or "∧" or "∨";

    /// <summary>After one of these a minus belongs to what follows ("(−b", "= −1"), so it gets no space of its own.</summary>
    public static bool OpensTerm(MathNode node) =>
        node is MathNode.Text { Style: MathStyle.Symbol, Value: "(" or "[" or "=" or "<" or ">" or "≤" or "≥" or "," };

    private static string LinearRow(IReadOnlyList<MathNode> nodes)
    {
        var line = new StringBuilder();
        for (var i = 0; i < nodes.Count; i++) line.Append(LinearPart(nodes, i));
        return SwiftText.TrimSpaces(Regex.Replace(line.ToString(), " {2,}", " "));
    }

    private static string LinearPart(IReadOnlyList<MathNode> nodes, int index)
    {
        // A minus at the start, or after a bracket, belongs to what follows.
        if (nodes[index] is MathNode.Text { Style: MathStyle.Symbol, Value: "−" or "+" or "±" } sign && (index == 0 || OpensTerm(nodes[index - 1]))) return sign.Value;
        // "sin x", not "sinx".
        if (nodes[index] is MathNode.Text { Style: MathStyle.Upright } name && Functions.Contains(name.Value) && index + 1 < nodes.Count)
            return nodes[index + 1] is MathNode.Text { Style: MathStyle.Symbol, Value: "(" } ? name.Value : name.Value + " ";
        return Linear(nodes[index]);
    }

    private static string RootSign(MathNode? index)
    {
        if (index is null) return "√";
        // Worked out once: an index can hold a root with an index of its own.
        var degree = Linear(index);
        return degree switch { "3" => "∛", "4" => "∜", _ => Raised(degree) + "√" };
    }

    private static string Accented(string text, string mark)
    {
        var combining = mark switch { "^" => "\u0302", "‾" => "\u0304", "→" => "\u20D7", "˙" => "\u0307", "¨" => "\u0308", "~" => "\u0303", _ => "" };
        var characters = SwiftText.Characters(text);
        if (characters.Count == 1) return text + combining;
        // Over several letters only a bar reads well; the others would put a mark on each of them.
        return mark == "‾" ? string.Concat(characters.Select(character => character + combining)) : text;
    }

    private static bool IsSimple(MathNode node) => node switch
    {
        MathNode.Row row => row.Nodes.Count <= 1,
        MathNode.Fraction or MathNode.Space => false,
        _ => true,
    };

    private static string Wrapped(MathNode node)
    {
        var text = Linear(node);
        if (IsSimple(node)) return text;
        var characters = SwiftText.Characters(text);
        return characters.Count <= 3 && characters.All(character => SwiftText.IsNumber(character) || SwiftText.IsLetter(character)) ? text : $"({text})";
    }

    private static readonly Dictionary<char, char> Superscripts = "0123456789+−-=()nioabcdefghjklmprstuvwxyzTNAB′∗"
        .Zip("⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁻⁼⁽⁾ⁿⁱᵒᵃᵇᶜᵈᵉᶠᵍʰʲᵏˡᵐᵖʳˢᵗᵘᵛʷˣʸᶻᵀᴺᴬᴮ′*").ToDictionary(pair => pair.First, pair => pair.Second);

    private static readonly Dictionary<char, char> Subscripts = "0123456789+−-=()aeijhklmnoprstuvxβγρφχ"
        .Zip("₀₁₂₃₄₅₆₇₈₉₊₋₋₌₍₎ₐₑᵢⱼₕₖₗₘₙₒₚᵣₛₜᵤᵥₓᵦᵧᵨᵩᵪ").ToDictionary(pair => pair.First, pair => pair.Second);

    public static string Raised(string text)
    {
        var tight = text.Replace(" ", "");
        if (tight == "∘") return "°";
        if (tight.All(Superscripts.ContainsKey)) return string.Concat(tight.Select(character => Superscripts[character]));
        return SwiftText.Count(tight) == 1 ? "^" + tight : $"^({text})";
    }

    public static string Lowered(string text)
    {
        var tight = text.Replace(" ", "");
        if (tight.All(Subscripts.ContainsKey)) return string.Concat(tight.Select(character => Subscripts[character]));
        var characters = SwiftText.Characters(tight);
        return characters.Count == 1 || characters.All(SwiftText.IsLetter) ? "_" + tight : $"_({text})";
    }

    // ---------------------------------------------------------------- names

    /// <summary>Names of functions: upright, with a space before what they are taken of.</summary>
    public static IReadOnlySet<string> Functions { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "sin", "cos", "tan", "cot", "sec", "csc", "arcsin", "arccos", "arctan", "sinh", "cosh", "tanh", "log", "ln", "lg", "exp", "lim", "max", "min", "sup",
        "inf", "det", "dim", "ker", "gcd", "lcm", "deg", "arg", "argmax", "argmin", "Pr", "mod", "rank", "tr", "sgn",
    };

    private static readonly HashSet<string> GreekLower = new(StringComparer.Ordinal)
    {
        "alpha", "beta", "gamma", "delta", "epsilon", "varepsilon", "zeta", "eta", "theta", "vartheta", "iota", "kappa", "lambda", "mu", "nu", "xi", "pi", "rho",
        "sigma", "tau", "upsilon", "phi", "varphi", "chi", "psi", "omega",
    };

    private static readonly Dictionary<string, string> Symbols = new(StringComparer.Ordinal)
    {
        ["alpha"] = "α", ["beta"] = "β", ["gamma"] = "γ", ["delta"] = "δ", ["epsilon"] = "ε", ["varepsilon"] = "ε", ["zeta"] = "ζ", ["eta"] = "η",
        ["theta"] = "θ", ["vartheta"] = "ϑ", ["iota"] = "ι", ["kappa"] = "κ", ["lambda"] = "λ", ["mu"] = "μ", ["nu"] = "ν", ["xi"] = "ξ", ["pi"] = "π",
        ["rho"] = "ρ", ["sigma"] = "σ", ["tau"] = "τ", ["upsilon"] = "υ", ["phi"] = "φ", ["varphi"] = "φ", ["chi"] = "χ", ["psi"] = "ψ", ["omega"] = "ω",
        ["Gamma"] = "Γ", ["Delta"] = "Δ", ["Theta"] = "Θ", ["Lambda"] = "Λ", ["Xi"] = "Ξ", ["Pi"] = "Π", ["Sigma"] = "Σ", ["Phi"] = "Φ", ["Psi"] = "Ψ", ["Omega"] = "Ω",
        ["times"] = "×", ["cdot"] = "·", ["div"] = "÷", ["pm"] = "±", ["mp"] = "∓", ["ast"] = "∗", ["star"] = "⋆", ["circ"] = "∘", ["bullet"] = "•",
        ["oplus"] = "⊕", ["otimes"] = "⊗", ["odot"] = "⊙",
        ["le"] = "≤", ["leq"] = "≤", ["ge"] = "≥", ["geq"] = "≥", ["ne"] = "≠", ["neq"] = "≠", ["approx"] = "≈", ["equiv"] = "≡", ["sim"] = "∼",
        ["simeq"] = "≃", ["cong"] = "≅", ["propto"] = "∝", ["ll"] = "≪", ["gg"] = "≫", ["doteq"] = "≐",
        ["to"] = "→", ["rightarrow"] = "→", ["leftarrow"] = "←", ["leftrightarrow"] = "↔", ["Rightarrow"] = "⇒", ["Leftarrow"] = "⇐", ["Leftrightarrow"] = "⇔",
        ["implies"] = "⇒", ["iff"] = "⇔", ["mapsto"] = "↦", ["longrightarrow"] = "⟶", ["uparrow"] = "↑", ["downarrow"] = "↓", ["rightleftharpoons"] = "⇌",
        ["hookrightarrow"] = "↪",
        ["sum"] = "∑", ["prod"] = "∏", ["int"] = "∫", ["iint"] = "∬", ["iiint"] = "∭", ["oint"] = "∮", ["bigcup"] = "⋃", ["bigcap"] = "⋂",
        ["partial"] = "∂", ["nabla"] = "∇", ["infty"] = "∞",
        ["in"] = "∈", ["notin"] = "∉", ["ni"] = "∋", ["subset"] = "⊂", ["subseteq"] = "⊆", ["supset"] = "⊃", ["supseteq"] = "⊇", ["cup"] = "∪", ["cap"] = "∩",
        ["setminus"] = "∖", ["emptyset"] = "∅", ["varnothing"] = "∅",
        ["forall"] = "∀", ["exists"] = "∃", ["nexists"] = "∄", ["neg"] = "¬", ["lnot"] = "¬", ["land"] = "∧", ["wedge"] = "∧", ["lor"] = "∨", ["vee"] = "∨",
        ["top"] = "⊤", ["bot"] = "⊥", ["vdash"] = "⊢", ["models"] = "⊨", ["therefore"] = "∴", ["because"] = "∵",
        ["ldots"] = "…", ["dots"] = "…", ["cdots"] = "⋯", ["vdots"] = "⋮", ["ddots"] = "⋱", ["prime"] = "′", ["angle"] = "∠", ["perp"] = "⊥", ["parallel"] = "∥",
        ["mid"] = "∣", ["triangle"] = "△", ["degree"] = "°", ["hbar"] = "ħ", ["ell"] = "ℓ", ["Re"] = "ℜ", ["Im"] = "ℑ", ["aleph"] = "ℵ",
        ["langle"] = "⟨", ["rangle"] = "⟩", ["lfloor"] = "⌊", ["rfloor"] = "⌋", ["lceil"] = "⌈", ["rceil"] = "⌉", ["lbrace"] = "{", ["rbrace"] = "}",
        ["vert"] = "|", ["Vert"] = "‖", ["{"] = "{", ["}"] = "}", ["%"] = "%", ["$"] = "$", ["#"] = "#", ["&"] = "&", ["_"] = "_", ["|"] = "‖",
        ["backslash"] = "∖", ["bowtie"] = "⋈", ["ltimes"] = "⋉", ["rtimes"] = "⋊",
    };

    private static readonly Dictionary<string, string> DoubleStruck = new(StringComparer.Ordinal)
    {
        ["R"] = "ℝ", ["N"] = "ℕ", ["Z"] = "ℤ", ["Q"] = "ℚ", ["C"] = "ℂ", ["P"] = "ℙ", ["E"] = "𝔼", ["H"] = "ℍ", ["F"] = "𝔽",
    };

    private static readonly Dictionary<string, string> ScriptLetters = new(StringComparer.Ordinal)
    {
        ["L"] = "ℒ", ["F"] = "ℱ", ["H"] = "ℋ", ["O"] = "𝒪", ["N"] = "𝒩", ["D"] = "𝒟", ["B"] = "ℬ", ["R"] = "ℛ", ["S"] = "𝒮", ["T"] = "𝒯", ["P"] = "𝒫",
        ["M"] = "ℳ", ["E"] = "ℰ", ["G"] = "𝒢", ["C"] = "𝒞", ["A"] = "𝒜", ["X"] = "𝒳", ["Y"] = "𝒴",
    };
}
