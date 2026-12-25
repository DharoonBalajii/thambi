using System.Text.RegularExpressions;

namespace Thambi.Core.Ask;

/// <summary>A page of the study window, as students name it.</summary>
public enum LocalPage { Today, Ask, Library, Notes, Practice, Plan, Skills, Friends, Settings }

/// <summary>
/// What a student says that needs no AI (LocalReply.swift on the Mac): stop, clear the marks, open a page,
/// the focus timer, say that again, and sums. Known on this PC, so it costs nothing, uses up none of the
/// day's questions, works offline and is done at once.
///
/// One rule keeps this safe: the whole sentence must match. Never "contains", never a guess. "Stop" is a
/// command; "stop the hydraulic press at step 3, what happens?" is a question, and goes to the AI.
///
/// Both apps are held to the same table, Tests/fixtures/local-answers.json.
/// </summary>
public abstract record LocalReply
{
    private LocalReply() { }

    public sealed record Stop : LocalReply;
    public sealed record ClearMarks : LocalReply;
    public sealed record Open(LocalPage Page) : LocalReply;
    public sealed record StartFocus(int Minutes) : LocalReply;
    public sealed record StopFocus : LocalReply;
    /// <summary>The last thing Thambi said: all of it, its last two sentences, or all of it slowly.</summary>
    public sealed record Repeat(RepeatKind Kind) : LocalReply;
    public sealed record Sum(LocalSum Result) : LocalReply;

    public enum RepeatKind { All, End, Slower }

    public const int FewestFocusMinutes = 5;
    public const int MostFocusMinutes = 180;
    /// <summary>For a focus session without a number (StudyTimerRules.defaultFocusMinutes on the Mac).</summary>
    public const int UsualFocusMinutes = 25;
    /// <summary>"Say that slower": of the chosen speed.</summary>
    public const double SlowerPace = 0.8;

    /// <summary>Null for everything that is not, from its first word to its last, one of these.</summary>
    public static LocalReply? Match(string text)
    {
        if (text.Length > LocalSum.MaximumCharacters) return null;
        var said = Prepare(text);
        if (said.Length == 0) return null;
        if (Simple.TryGetValue(said, out var simple)) return simple;
        var words = said.Replace('-', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (PageIn(words) is { } page) return new Open(page);
        if (FocusIn(words) is { } focus) return focus;
        return LocalSum.Parse(text) is { } sum ? new Sum(sum) : null;
    }

    private static readonly (LocalReply Reply, string[] Sentences)[] SimpleSentences =
    [
        (new Stop(), ["stop", "stop it", "stop talking", "be quiet", "quiet", "enough", "that's enough", "that is enough", "never mind", "cancel"]),
        (new ClearMarks(), ["clear", "clear marks", "clear the marks", "clear the screen", "clear it", "remove the marks", "erase the marks", "wipe the screen"]),
        (new Repeat(RepeatKind.All), ["say that again", "say it again", "repeat that", "repeat it", "repeat", "what did you say", "come again", "once more", "one more time", "again"]),
        (new Repeat(RepeatKind.End), ["repeat the last part", "say the last part again", "what was the last part", "the last part again"]),
        (new Repeat(RepeatKind.Slower), ["slower", "say that slower", "say it slower", "say that slowly", "repeat that slowly", "repeat that slower", "a bit slower"]),
    ];
    private static readonly Dictionary<string, LocalReply> Simple =
        SimpleSentences.SelectMany(row => row.Sentences.Select(sentence => (Sentence: sentence, row.Reply))).ToDictionary(row => row.Sentence, row => row.Reply);

    // ---- Preparing what was said ----

    private const string EndPunctuation = ".,!?;:…\"'";
    private static readonly string[] PoliteStarts = ["hey", "hi", "ok", "okay", "so", "um", "thambi", "please", "can you", "could you", "will you", "i want to", "i want you to"];
    private static readonly string[] PoliteEnds = ["please", "thambi", "thanks", "thank you", "now", "for me"];
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.CultureInvariant);

    /// <summary>Small letters, straight quotes, single spaces, and without the polite words around it. Empty
    /// when polite words were all there was.</summary>
    public static string Prepare(string text) => WithoutPoliteWords(text, EndPunctuation);

    private static string Plain(string text) => Spaces.Replace(text.ToLowerInvariant()
        .Replace('\u2018', '\'').Replace('\u2019', '\'').Replace('\u02BC', '\'').Replace('\u201C', '"').Replace('\u201D', '"'), " ").Trim();

    /// <param name="punctuation">What may be dropped at both ends, and may follow a polite word.</param>
    internal static string WithoutPoliteWords(string text, string punctuation)
    {
        bool Ends(string words, int place) => place < 0 || place >= words.Length || words[place] == ' ' || punctuation.Contains(words[place]);
        var rest = Trimmed(Plain(text), punctuation);
        while (rest.Length > 0)
        {
            if (PoliteStarts.FirstOrDefault(polite => rest.StartsWith(polite, StringComparison.Ordinal) && Ends(rest, polite.Length)) is { } start)
                rest = Trimmed(rest[start.Length..], punctuation);
            else if (PoliteEnds.FirstOrDefault(polite => rest.EndsWith(polite, StringComparison.Ordinal) && Ends(rest, rest.Length - polite.Length - 1)) is { } end)
                rest = Trimmed(rest[..^end.Length], punctuation);
            else
                break;
        }
        return rest;
    }

    /// <summary>Without spaces and punctuation at the ends. The point of ".5" belongs to the number.</summary>
    internal static string Trimmed(string text, string punctuation)
    {
        bool Goes(char character) => character == ' ' || punctuation.Contains(character);
        var end = text.Length;
        while (end > 0 && Goes(text[end - 1])) end--;
        var start = 0;
        while (start < end && Goes(text[start]))
        {
            if (text[start] == '.' && start + 1 < end && char.IsAsciiDigit(text[start + 1])) break;
            start++;
        }
        return text[start..end];
    }

    // ---- Longer commands ----

    private static LocalPage? PageNamed(string name) => name switch
    {
        "today" => LocalPage.Today,
        "ask" => LocalPage.Ask,
        "library" or "materials" => LocalPage.Library,
        "notes" => LocalPage.Notes,
        "practice" or "flashcards" or "cards" => LocalPage.Practice,
        "plan" or "study plan" => LocalPage.Plan,
        "skills" => LocalPage.Skills,
        "friends" => LocalPage.Friends,
        "settings" => LocalPage.Settings,
        _ => null,
    };

    /// <summary>"open my notes", "take me to the library page", "show me my cards".</summary>
    private static LocalPage? PageIn(string[] words)
    {
        var rest = words.AsSpan();
        switch (words)
        {
            case ["open", ..]: rest = rest[1..]; break;
            case ["go", "to", ..]: rest = rest[2..]; break;
            case ["take", "me", "to", ..]: rest = rest[3..]; break;
            // "Show me friends" may be about anything.
            case ["show", "me", "my", ..]: rest = rest[3..]; break;
            case ["show", "my", ..]: rest = rest[2..]; break;
            default: return null;
        }
        if (words[0] != "show" && rest is ["my" or "the", ..]) rest = rest[1..];
        if (rest is [.., "page"]) rest = rest[..^1];
        return PageNamed(string.Join(' ', rest.ToArray()));
    }

    private static LocalReply? FocusIn(string[] words)
    {
        var place = 0;
        bool Take(params string[] expected)
        {
            if (place >= words.Length || !expected.Contains(words[place])) return false;
            place++;
            return true;
        }
        int? TakeNumber()
        {
            if (place < words.Length && words[place] is { Length: <= 3 } digits && digits.All(char.IsAsciiDigit)) return int.Parse(words[place++], System.Globalization.CultureInfo.InvariantCulture);
            if (LocalNumbers.Read(words, place) is not { } number) return null;
            place += number.Count;
            return number.Value;
        }
        bool TakeUnit() => Take("minute", "minutes", "min", "mins");
        bool TakeKind() => Take("focus", "study", "pomodoro");
        bool TakeTimer() => Take("timer", "session");
        // "for 25 minutes", and nothing after it.
        LocalReply? ForItsLength() => Take("for") && TakeNumber() is { } minutes && TakeUnit() && place == words.Length ? SessionOf(minutes) : null;

        if (Take("focus")) return ForItsLength();
        if (Take("start", "begin", "set"))
        {
            if (words is ["start", "focus"]) return SessionOf(UsualFocusMinutes);
            Take("a", "an", "the", "my");
            var minutes = TakeNumber();
            if (minutes is not null) TakeUnit();
            var isNamed = TakeKind();
            if (!TakeTimer()) return null;
            if (place == words.Length) return minutes is not null || isNamed ? SessionOf(minutes ?? UsualFocusMinutes) : null;
            // "Set a timer for 25 minutes."
            return minutes is null ? ForItsLength() : null;
        }
        if (Take("stop", "end", "cancel"))
        {
            if (words is [_, "focus"]) return new StopFocus();
            Take("the", "my");
            TakeKind();
            return TakeTimer() && place == words.Length ? new StopFocus() : null;
        }
        return null;
    }

    private static StartFocus? SessionOf(int minutes) => minutes is >= FewestFocusMinutes and <= MostFocusMinutes ? new StartFocus(minutes) : null;

    // ---- What is said back ----

    public static string Started(int minutes) => $"{minutes} minutes, starting now.";
    public static string Stopped(int minutes) => minutes == 1 ? "Stopped. 1 minute counted." : $"Stopped. {minutes} minutes counted.";
    public const string NoTimer = "No timer is running.";
}
