using System.Globalization;
using System.Text;

namespace Thambi.Core.Ask;

/// <summary>
/// Sums that are worked out on this PC (LocalSum.swift on the Mac): "what is 12 times 8", "20% of 150",
/// "square root of 144". Free, at once, and without the internet.
///
/// Never a guess: the whole text must be a sum. One letter too many ("solve 3x + 5 = 20"), a date, a
/// page range or a phone number, and the question goes to the AI as it always did. So does what can be
/// read in two ways, like "square root of 16 + 9".
///
/// Both apps are held to the same table, Tests/fixtures/local-answers.json.
/// </summary>
/// <param name="Page">For the Ask page: "12 × 8 = 96".</param>
/// <param name="Voice">For the voice: "12 times 8 is 96."</param>
public sealed record LocalSum(string Page, string Voice)
{
    public const string DividesByZero = "You can't divide by zero.";

    public const int MaximumCharacters = 200;
    public const int MaximumNumbers = 12;
    public const int MaximumBrackets = 6;
    public const int MaximumExponent = 1_000;
    /// <summary>Digits a typed number may have. Results are given to four decimals.</summary>
    public const int MaximumDigits = 15;
    public const int MaximumDecimals = 10;
    /// <summary>10 to the power of 15: nothing on the way to the result may be larger.</summary>
    public const decimal Largest = 1_000_000_000_000_000m;

    private static readonly string[] Openings = ["what is", "what's", "whats", "what does", "how much is", "calculate", "compute", "work out"];
    private static readonly string[] Closings = ["equals to", "equal to", "equals", "equal", "="];
    /// <summary>Looks like a sum and is a name.</summary>
    private static readonly HashSet<string> Names = ["24/7", "9/11", "26/11", "50/50", "80/20"];

    /// <summary>Null when the text is anything else than one sum.</summary>
    public static LocalSum? Parse(string text)
    {
        if (text.Length > MaximumCharacters) return null;
        // "1 + 2 + 3 ..." goes on.
        if (text.Contains("..", StringComparison.Ordinal) || text.Contains('…')) return null;
        // An exclamation mark at the end may be a factorial: it stays in the text, where nothing knows it.
        var rest = LocalReply.WithoutPoliteWords(text, ",.?");
        var opening = Openings.FirstOrDefault(words => rest.StartsWith(words + " ", StringComparison.Ordinal));
        if (opening is not null) rest = rest[(opening.Length + 1)..];
        if (Closings.FirstOrDefault(words => rest.EndsWith(words, StringComparison.Ordinal)) is { } closing)
            rest = LocalReply.Trimmed(rest[..^closing.Length], "?");
        if (Names.Contains(rest) || TokensOf(rest, opening is not null) is not { } tokens) return null;
        try
        {
            var sum = new Reader(tokens);
            if (sum.WholeSum() is not { } value) return null;
            if (sum.DividesByZero) return new LocalSum(DividesByZero, DividesByZero);
            return Worded(tokens, sum.IsExact ? value : Rounded(value, 12));
        }
        catch (OverflowException) { return null; }
    }

    // ---- The pieces of a sum ----

    private enum Sign { Number, Plus, Minus, Times, Divided, Power, Squared, Cubed, PercentOf, SquareRoot, CubeRoot, Open, Close }

    /// <param name="Written">A number as it was typed, with its commas.</param>
    /// <param name="IsPlain">A number of digits only.</param>
    private readonly record struct Token(Sign Sign, decimal Value = 0, string Written = "", bool IsPlain = false);

    private enum Part { Word, Digits, Symbol }

    /// <param name="IsTight">A symbol between two digits without spaces.</param>
    private readonly record struct Lexeme(Part Part, string Text, bool IsTight = false);

    /// <summary>Null when there is anything a sum does not have.</summary>
    private static List<Lexeme>? LexemesOf(string text)
    {
        var found = new List<Lexeme>();
        var index = 0;
        char At(int place) => place >= 0 && place < text.Length ? text[place] : ' ';
        while (index < text.Length)
        {
            var character = text[index];
            var start = index;
            if (character == ' ')
            {
                index++;
            }
            else if (char.IsAsciiDigit(character) || (character == '.' && char.IsAsciiDigit(At(index + 1))))
            {
                while (char.IsAsciiDigit(At(index)) || (At(index) is '.' or ',' && char.IsAsciiDigit(At(index + 1)))) index++;
                found.Add(new Lexeme(Part.Digits, text[start..index]));
            }
            else if (char.IsAsciiLetterLower(character))
            {
                while (char.IsAsciiLetterLower(At(index))) index++;
                found.Add(new Lexeme(Part.Word, text[start..index]));
                // "twenty-one"
                if (At(index) == '-' && char.IsAsciiLetterLower(At(index + 1))) index++;
            }
            else
            {
                var plain = character switch
                {
                    '+' or '*' or '/' or '^' or '(' or ')' or '%' or '-' => character,
                    '×' => '*',
                    '÷' => '/',
                    '−' or '–' => '-',
                    _ => ' ',
                };
                if (plain == ' ') return null;
                // "5 - -3" is a sum. "5 -- 3" is something from a program.
                if (plain == '-' && found.Count > 0 && found[^1] is { Part: Part.Symbol, Text: "-" } && At(index - 1) != ' ') return null;
                found.Add(new Lexeme(Part.Symbol, plain.ToString(), char.IsAsciiDigit(At(index - 1)) && char.IsAsciiDigit(At(index + 1))));
                index++;
            }
        }
        return found;
    }

    private static List<Token>? TokensOf(string text, bool hasOpening)
    {
        if (LexemesOf(text) is not { } lexemes || LooksLikeADate(lexemes)) return null;
        var tokens = new List<Token>();
        // Where a slash or a dash stands between two numbers without spaces, and where an "x" stands.
        var tight = new List<int>();
        var crosses = new List<int>();
        var index = 0;
        while (index < lexemes.Count)
        {
            var lexeme = lexemes[index];
            if (lexeme.Part == Part.Digits)
            {
                if (NumberOf(lexeme.Text) is not { } number) return null;
                tokens.Add(number);
                index++;
            }
            else if (lexeme.Part == Part.Symbol)
            {
                if (lexeme.IsTight && lexeme.Text is ("/" or "-")) tight.Add(tokens.Count);
                index++;
                if (lexeme.Text == "%")
                {
                    if (index >= lexemes.Count || lexemes[index] is not { Part: Part.Word, Text: "of" }) return null;
                    index++;
                }
                tokens.Add(new Token(lexeme.Text switch
                {
                    "+" => Sign.Plus,
                    "-" => Sign.Minus,
                    "*" => Sign.Times,
                    "/" => Sign.Divided,
                    "^" => Sign.Power,
                    "(" => Sign.Open,
                    ")" => Sign.Close,
                    _ => Sign.PercentOf,
                }));
            }
            else
            {
                // The words from here on, up to the next number or sign.
                var said = lexemes.Skip(index).TakeWhile(l => l.Part == Part.Word).Select(l => l.Text).ToArray();
                if (LocalNumbers.Read(said) is { } number)
                {
                    tokens.Add(new Token(Sign.Number, number.Value, number.Value.ToString(CultureInfo.InvariantCulture), IsPlain: true));
                    index += number.Count;
                    continue;
                }
                var known = Array.FindIndex(Signs, sign => said.Take(sign.Words.Length).SequenceEqual(sign.Words));
                if (known < 0) return null;
                if (said[0] == "x") crosses.Add(tokens.Count);
                tokens.Add(new Token(Signs[known].Sign));
                index += Signs[known].Words.Length;
            }
        }
        bool IsBetween(int place, Func<Token, bool> fits) => place > 0 && place + 1 < tokens.Count && fits(tokens[place - 1]) && fits(tokens[place + 1]);
        if (!crosses.All(place => IsBetween(place, token => token.Sign == Sign.Number))) return null;
        // "12-15" are pages and "3/4" may be a date, unless the student asked what it is.
        return !hasOpening && tight.Any(place => IsBetween(place, token => token.IsPlain)) ? null : tokens;
    }

    /// <summary>Longer ones first.</summary>
    private static readonly (string[] Words, Sign Sign)[] Signs =
    [
        (["to", "the", "power", "of"], Sign.Power), (["to", "the", "power"], Sign.Power),
        (["the", "square", "root", "of"], Sign.SquareRoot), (["square", "root", "of"], Sign.SquareRoot),
        (["the", "cube", "root", "of"], Sign.CubeRoot), (["cube", "root", "of"], Sign.CubeRoot),
        (["per", "cent", "of"], Sign.PercentOf), (["percent", "of"], Sign.PercentOf),
        (["multiplied", "by"], Sign.Times), (["divided", "by"], Sign.Divided),
        (["plus"], Sign.Plus), (["minus"], Sign.Minus), (["times"], Sign.Times), (["into"], Sign.Times), (["x"], Sign.Times), (["over"], Sign.Divided),
        (["squared"], Sign.Squared), (["cubed"], Sign.Cubed),
    ];

    /// <summary>12/05/2026, 12-05-26 or 2026-05-12, also after "what is".</summary>
    private static bool LooksLikeADate(List<Lexeme> lexemes)
    {
        for (var start = 0; start + 4 < lexemes.Count; start++)
        {
            var (first, one, second, two, third) = (lexemes[start], lexemes[start + 1], lexemes[start + 2], lexemes[start + 3], lexemes[start + 4]);
            if (first.Part != Part.Digits || second.Part != Part.Digits || third.Part != Part.Digits) continue;
            if (!one.IsTight || !two.IsTight || one.Text != two.Text || one.Text is not ("/" or "-")) continue;
            if (second.Text.Length <= 2
                && ((first.Text.Length <= 2 && third.Text.Length is 2 or 4) || (first.Text.Length == 4 && third.Text.Length <= 2))) return true;
        }
        return false;
    }

    /// <summary>Digits with a decimal point, and commas the Western way (1,234,567) or the Indian way
    /// (12,34,567). Not "007" or "05": those are codes and dates.</summary>
    private static Token? NumberOf(string written)
    {
        var parts = written.Split('.');
        if (parts.Length > 2) return null;
        var whole = parts[0];
        var decimals = parts.Length == 2 ? parts[1] : "";
        if (decimals.Contains(',') || decimals.Length > MaximumDecimals || (whole.Contains(',') && !IsWestern(whole) && !IsIndian(whole))) return null;
        var digits = whole.Replace(",", "", StringComparison.Ordinal);
        if (digits.Length > MaximumDigits || (digits.Length > 1 && digits[0] == '0')) return null;
        var start = digits.Length == 0 ? "0" : digits;
        if (!decimal.TryParse(decimals.Length == 0 ? start : $"{start}.{decimals}", NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)) return null;
        return new Token(Sign.Number, value, whole.Length == 0 ? "0" + written : written, IsPlain: digits == written);
    }

    private static int[] CommaGroups(string whole) => whole.Split(',').Select(group => group.Length).ToArray();

    private static bool IsWestern(string whole) => CommaGroups(whole) is [>= 1 and <= 3, _, ..] groups && groups.Skip(1).All(length => length == 3);

    private static bool IsIndian(string whole) => CommaGroups(whole) is [>= 1 and <= 2, .., 3] groups && groups.Skip(1).SkipLast(1).All(length => length == 2);

    // ---- Working it out ----

    /// <summary>Reads the pieces in the usual order: brackets, powers and roots, "% of", times and divided,
    /// plus and minus. Every step gives null when this is not a sum, or not one to answer here.</summary>
    private sealed class Reader(List<Token> tokens)
    {
        /// <summary>Below this a power keeps too few of its digits.</summary>
        private const decimal Smallest = 0.000_000_000_000_001m;

        private int _place;
        private int _numbers;
        private int _signs;
        private int _brackets;

        public bool DividesByZero { get; private set; }
        /// <summary>Until something is divided or a root is taken.</summary>
        public bool IsExact { get; private set; } = true;

        private Sign? Next => _place < tokens.Count ? tokens[_place].Sign : null;

        private bool Accept(Sign sign)
        {
            if (Next != sign) return false;
            _place++;
            return true;
        }

        private static decimal? Fitting(decimal value) => Math.Abs(value) > Largest ? null : value;

        public decimal? WholeSum() =>
            Terms() is { } value && _place == tokens.Count && _signs > 0 && _numbers <= MaximumNumbers ? value : null;

        private decimal? Terms()
        {
            if (Factors() is not { } value) return null;
            while (Next is Sign.Plus or Sign.Minus)
            {
                var isPlus = Next == Sign.Plus;
                _place++;
                _signs++;
                if (Factors() is not { } other || Fitting(isPlus ? value + other : value - other) is not { } result) return null;
                value = result;
            }
            return value;
        }

        private decimal? Factors()
        {
            if (Signed() is not { } value) return null;
            while (Next is Sign.Times or Sign.Divided)
            {
                var isTimes = Next == Sign.Times;
                _place++;
                _signs++;
                if (Signed() is not { } other || (isTimes ? Fitting(value * other) : Quotient(value, other)) is not { } result) return null;
                value = result;
            }
            return value;
        }

        private decimal? Quotient(decimal value, decimal other)
        {
            if (other == 0)
            {
                DividesByZero = true;
                return 0;
            }
            IsExact = false;
            return Fitting(value / other);
        }

        private decimal? Signed()
        {
            if (!Accept(Sign.Minus)) return Share();
            // One minus in front of a number, not two.
            return Next == Sign.Minus ? null : -Share();
        }

        /// <summary>"20% of 150". It holds together: 100 ÷ 20% of 50 is 100 ÷ 10.</summary>
        private decimal? Share()
        {
            if (Raised() is not { } value) return null;
            if (!Accept(Sign.PercentOf)) return value;
            _signs++;
            return Signed() is { } whole && Fitting(value * whole) is { } product ? product / 100 : null;
        }

        /// <summary>One power only: 2^3^2 is read in two ways.</summary>
        private decimal? Raised()
        {
            if (Operand() is not { } value) return null;
            if (Accept(Sign.Squared))
            {
                _signs++;
                return Fitting(value * value);
            }
            if (Accept(Sign.Cubed))
            {
                _signs++;
                return Fitting(value * value) is { } square ? Fitting(square * value) : null;
            }
            if (!Accept(Sign.Power)) return value;
            _signs++;
            var isNegative = Accept(Sign.Minus);
            if (Next is not (Sign.Number or Sign.Open) || Operand() is not { } exponent) return null;
            return Power(value, isNegative ? -exponent : exponent);
        }

        private decimal? Power(decimal value, decimal exponent)
        {
            if (Math.Abs(exponent) > MaximumExponent || Rounded(exponent, 0) != exponent || (value == 0 && exponent <= 0)) return null;
            var result = 1m;
            for (var i = 0; i < (int)Math.Abs(exponent); i++)
            {
                if (Fitting(result * value) is not { } larger || (larger != 0 && Math.Abs(larger) <= Smallest)) return null;
                result = larger;
            }
            return exponent < 0 ? Quotient(1, result) : result;
        }

        private decimal? Operand()
        {
            if (Next is not { } sign) return null;
            var token = tokens[_place++];
            switch (sign)
            {
                case Sign.Number:
                    _numbers++;
                    return token.Value;
                case Sign.Open:
                    if (++_brackets > MaximumBrackets || Terms() is not { } inside || !Accept(Sign.Close)) return null;
                    _brackets--;
                    return inside;
                case Sign.SquareRoot or Sign.CubeRoot:
                    _signs++;
                    var hasBrackets = Next == Sign.Open;
                    if ((!hasBrackets && Next != Sign.Number) || Operand() is not { } value || value < 0) return null;
                    // "Square root of 16 + 9" is 13 to one student and 5 to another.
                    if (!hasBrackets && Next is not (null or Sign.Close)) return null;
                    return Root(value, sign == Sign.SquareRoot);
                default:
                    return null;
            }
        }

        private decimal? Root(decimal value, bool isSquare)
        {
            if (value == 0) return 0;
            IsExact = false;
            var root = (decimal)(isSquare ? Math.Sqrt((double)value) : Math.Cbrt((double)value));
            // Newton's steps: from the 15 digits of a double to all of them.
            for (var i = 0; i < 4; i++)
            {
                if (root <= 0) return null;
                root = isSquare ? (root + value / root) / 2 : (root * 2 + value / (root * root)) / 3;
            }
            return Fitting(root);
        }
    }

    // ---- Saying it ----

    /// <summary>Half away from zero, on both computers.</summary>
    private static decimal Rounded(decimal value, int places) => Math.Round(value, places, MidpointRounding.AwayFromZero);

    /// <summary>Null when four decimals would say nothing.</summary>
    private static LocalSum? Worded(List<Token> tokens, decimal value)
    {
        var shown = Rounded(value, 4);
        if (shown == 0 && value != 0) return null;
        var about = shown == value ? "" : "about ";
        var digits = Math.Abs(shown).ToString("0.####", CultureInfo.InvariantCulture);
        var isNegative = shown < 0;
        var page = $"{Written(tokens)} = {about}{(isNegative ? "−" : "")}{Grouped(digits, tokens)}";
        var result = $"{about}{(isNegative ? "minus " : "")}{digits}.";
        return new LocalSum(page, Spoken(tokens) is { } said ? $"{char.ToUpperInvariant(said[0])}{said[1..]} is {result}" : "That is " + result);
    }

    /// <summary>A minus with nothing in front of it to take away from.</summary>
    private static bool IsNegation(int place, List<Token> tokens) =>
        place == 0 || tokens[place - 1].Sign is not (Sign.Number or Sign.Close or Sign.Squared or Sign.Cubed);

    private static string Written(List<Token> tokens) => string.Concat(tokens.Select((token, place) => token.Sign switch
    {
        Sign.Plus => " + ",
        Sign.Minus => IsNegation(place, tokens) ? "−" : " − ",
        Sign.Times => " × ",
        Sign.Divided => " ÷ ",
        Sign.Power => "^",
        Sign.Squared => "²",
        Sign.Cubed => "³",
        Sign.PercentOf => "% of ",
        Sign.SquareRoot => "√",
        Sign.CubeRoot => "∛",
        Sign.Open => "(",
        Sign.Close => ")",
        _ => token.Written,
    }));

    /// <summary>Null with brackets: nobody hears where they are.</summary>
    private static string? Spoken(List<Token> tokens) => tokens.Exists(token => token.Sign == Sign.Open) ? null : string.Concat(tokens.Select((token, place) => token.Sign switch
    {
        Sign.Plus => " plus ",
        Sign.Minus => IsNegation(place, tokens) ? "minus " : " minus ",
        Sign.Times => " times ",
        Sign.Divided => " divided by ",
        Sign.Power => " to the power of ",
        Sign.Squared => " squared",
        Sign.Cubed => " cubed",
        Sign.PercentOf => " percent of ",
        Sign.SquareRoot => "the square root of ",
        Sign.CubeRoot => "the cube root of ",
        _ => token.Written.Replace(",", "", StringComparison.Ordinal),
    }));

    /// <summary>Commas in the result when the student wrote commas, in the same way. "50,000" is both, and
    /// then it is the Indian way.</summary>
    private static string Grouped(string digits, List<Token> tokens)
    {
        var wholes = tokens.Where(token => token.Written.Contains(',')).Select(token => token.Written.Split('.')[0]).ToArray();
        if (wholes.Length == 0) return digits;
        var isWesternOnly = wholes.Any(whole => !IsIndian(whole)) && wholes.All(IsWestern);
        var parts = digits.Split('.');
        var result = new StringBuilder(parts[0]);
        for (var place = parts[0].Length - 3; place > 0; place -= isWesternOnly ? 3 : 2) result.Insert(place, ',');
        return parts.Length == 2 ? $"{result}.{parts[1]}" : result.ToString();
    }
}

/// <summary>Numbers written as words, up to nine hundred and ninety-nine thousand (and what comes after it).</summary>
public static class LocalNumbers
{
    private static readonly string[] Units =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
    ];
    private static readonly string[] Tens = ["twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    /// <summary>The number the words from <paramref name="start"/> on say, and how many of them it took. Null when they say none.</summary>
    public static (int Value, int Count)? Read(IReadOnlyList<string> words, int start = 0)
    {
        if (BelowThousand(words, start) is not { } first) return null;
        if (first.Value == 0 || WordAt(words, start + first.Count) != "thousand") return first;
        return Adding(BelowThousand, (first.Value * 1_000, first.Count + 1), words, start);
    }

    private static string WordAt(IReadOnlyList<string> words, int place) => place < words.Count ? words[place] : "";

    private static (int Value, int Count)? BelowThousand(IReadOnlyList<string> words, int start)
    {
        if (BelowHundred(words, start) is not { } first) return null;
        if (first.Value is < 1 or > 9 || WordAt(words, start + 1) != "hundred") return first;
        return Adding(BelowHundred, (first.Value * 100, 2), words, start);
    }

    private static (int Value, int Count)? BelowHundred(IReadOnlyList<string> words, int start)
    {
        var word = WordAt(words, start);
        var unit = Array.IndexOf(Units, word);
        if (unit >= 0) return (unit, 1);
        var ten = Array.IndexOf(Tens, word);
        if (ten < 0) return null;
        var value = 20 + ten * 10;
        var next = Array.IndexOf(Units, WordAt(words, start + 1));
        return next is >= 1 and <= 9 ? (value + next, 2) : (value, 1);
    }

    /// <summary>"... and eighty", or only "... eighty".</summary>
    private static (int Value, int Count) Adding(Func<IReadOnlyList<string>, int, (int Value, int Count)?> smaller, (int Value, int Count) number,
        IReadOnlyList<string> words, int start)
    {
        var and = WordAt(words, start + number.Count) == "and" ? 1 : 0;
        return smaller(words, start + number.Count + and) is { Value: > 0 } more ? (number.Value + more.Value, number.Count + and + more.Count) : number;
    }
}
