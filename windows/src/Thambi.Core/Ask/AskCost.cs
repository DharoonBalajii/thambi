using System.Text;
using System.Text.RegularExpressions;
using Thambi.Core.Library;
using Thambi.Core.Speech;
using Thambi.Core.Study;

// What goes along with a question, and what does not: the rules that keep one answer cheap and quick
// (AskCost.swift on the Mac). Pure rules, no screen, no clock and no network, held to the examples in
// Tests/fixtures/ask-cost.json that the Mac's tests read too. A change here is a change there.

namespace Thambi.Core.Ask;

// ------------------------------------------------------------------ what the AI service keeps between questions

/// <summary>
/// The marks (<c>cache_control</c>) that let the AI service keep the text up to that place. A request
/// with more than four is refused, so a fifth never gets out of here.
/// </summary>
public static class CacheMarks
{
    public const int Most = 4;

    /// <summary>In the order the places stand in a request.</summary>
    public enum Place { Common, Subject, Document, Extra, History }

    /// <summary>The first of these loses its mark first: it saves the least.</summary>
    public static readonly IReadOnlyList<Place> DroppedFirst = [Place.History, Place.Extra, Place.Document];

    public static IReadOnlySet<Place> Kept(IEnumerable<Place> wanted)
    {
        var kept = wanted.ToHashSet();
        foreach (var place in DroppedFirst)
            if (kept.Count > Most) kept.Remove(place);
        return kept;
    }
}

// ------------------------------------------------------------------ words of a question

/// <summary>Compares questions word by word, so "more" is never found inside "Baltimore". A word is a run
/// of letters and digits: "it's" is the two words "it" and "s".</summary>
public static class AskWords
{
    public static IReadOnlyList<string> In(string text)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        foreach (var character in text.ToLowerInvariant())
        {
            // The vowel signs of Tamil and Hindi are marks, not letters: they belong to their word.
            var belongs = char.IsLetter(character) || char.IsNumber(character)
                || (current.Length > 0 && (ReadableText.IsMark(character) || character is '\u200C' or '\u200D'));
            if (belongs) current.Append(character);
            else Flush();
        }
        Flush();
        return words;

        void Flush()
        {
            if (current.Length > 0) words.Add(current.ToString());
            current.Clear();
        }
    }

    /// <summary>Where a phrase stands in the words, and how many of them it takes. Null when it is not there.</summary>
    public static (int Start, int Count)? PositionOf(string phrase, IReadOnlyList<string> words)
    {
        var wanted = In(phrase);
        if (wanted.Count == 0) return null;
        for (var start = 0; start + wanted.Count <= words.Count; start++)
            if (words.Skip(start).Take(wanted.Count).SequenceEqual(wanted)) return (start, wanted.Count);
        return null;
    }

    public static bool Contains(string phrase, IReadOnlyList<string> words) => PositionOf(phrase, words) is not null;
    public static bool BeginsWith(string phrase, IReadOnlyList<string> words) => words.Take(In(phrase).Count).SequenceEqual(In(phrase));

    /// <summary>The words without those from <paramref name="place"/>.</summary>
    internal static IEnumerable<string> Without((int Start, int Count) place, IReadOnlyList<string> words) =>
        words.Take(place.Start).Concat(words.Skip(place.Start + place.Count));
}

// ------------------------------------------------------------------ the conversation

/// <summary>How many exchanges of the spoken conversation are kept.</summary>
public static class HistoryWindow
{
    public const int Most = 10;
    /// <summary>Dropped together. Dropping one at a time would change the start of the conversation with
    /// every question, and what the AI service had kept of it would be lost each time.</summary>
    public const int DroppedAtOnce = 4;

    /// <summary>How many of the oldest to drop now.</summary>
    public static int Trimmed(int count) =>
        count <= Most ? 0 : Math.Min(count, (count - Most + DroppedAtOnce - 1) / DroppedAtOnce * DroppedAtOnce);
}

/// <summary>Which part of the conversation goes along with a question.</summary>
/// <param name="Send">How many of the last exchanges go along.</param>
/// <param name="Forget">How many of the oldest are forgotten for good.</param>
/// <param name="MarksTheEnd">The AI service may keep the conversation up to its end.</param>
/// <param name="KeepsTheEndOfTheLastAnswer">The student asked to go on, so the last answer goes along with
/// its end, not its beginning.</param>
public sealed record HistoryPlan(int Send, int Forget, bool MarksTheEnd, bool KeepsTheEndOfTheLastAnswer)
{
    /// <param name="AgeSeconds">Seconds since it was answered.</param>
    public sealed record Exchange(string Question, string Answer, double AgeSeconds);

    /// <summary>After this pause only the last few exchanges matter, and the rest is forgotten.</summary>
    public const double LongPauseSeconds = 600;
    public const int KeptAfterALongPause = 3;
    /// <summary>After this pause a question about something else starts afresh.</summary>
    public const double NewTopicPauseSeconds = 120;
    public const int NewTopicWords = 3;
    /// <summary>The AI service keeps a marked part this long.</summary>
    public const double KeptForSeconds = 300;

    public static readonly IReadOnlyList<string> FollowUpStarts =
    [
        "and", "but", "so", "why", "how come", "what about", "how about", "also", "then", "that", "this", "it",
        "again", "more", "go on", "continue", "explain that", "tell me more",
    ];

    /// <param name="exchanges">Oldest first.</param>
    /// <param name="sendsPassages">Passages from the library go with this question.</param>
    public static HistoryPlan For(string question, IReadOnlyList<Exchange> exchanges, bool sendsPassages)
    {
        var goesOn = GoOn.IsAsked(question);
        if (exchanges.Count == 0) return new HistoryPlan(0, 0, false, goesOn);
        // A clock that was set back must not make an exchange younger than now.
        var pause = Math.Max(0, exchanges[^1].AgeSeconds);
        int send = exchanges.Count, forget = 0;
        if (pause > LongPauseSeconds && exchanges.Count > KeptAfterALongPause)
        {
            send = KeptAfterALongPause;
            forget = exchanges.Count - KeptAfterALongPause;
        }
        if (pause > NewTopicPauseSeconds && IsNewTopic(question, exchanges.TakeLast(KeptAfterALongPause))) send = 1;
        return new HistoryPlan(send, forget, send >= 2 && pause <= KeptForSeconds && !sendsPassages, goesOn);
    }

    /// <summary>The question says enough to stand alone, and has nothing in common with what came before.</summary>
    private static bool IsNewTopic(string question, IEnumerable<Exchange> exchanges)
    {
        var words = AskWords.In(question);
        if (FollowUpStarts.Any(start => AskWords.BeginsWith(start, words))) return false;
        var topic = StudyLibrary.SearchWords(question).ToHashSet();
        return topic.Count >= NewTopicWords && exchanges.All(e => !topic.Overlaps(StudyLibrary.SearchWords(e.Question + " " + e.Answer)));
    }

    /// <summary>Longer answers go along with this much of their beginning.</summary>
    public const int MostOfAnAnswer = 600;
    /// <summary>The end of the last answer, when the student asks to go on.</summary>
    public const int MostOfAContinuedAnswer = 3000;

    /// <summary>An earlier answer as it goes along: whole when short, otherwise its beginning, or its end
    /// when the student wants it continued.</summary>
    public static string Shortened(string answer, bool keepsTheEnd)
    {
        var most = keepsTheEnd ? MostOfAContinuedAnswer : MostOfAnAnswer;
        if (answer.Length <= most || ReadableText.Count(answer) <= most) return answer;
        return keepsTheEnd ? "(shortened) ... " + ReadableText.Suffix(answer, most) : ReadableText.Prefix(answer, most) + " ... (shortened)";
    }
}

/// <summary>"Go on", "tell me more please": the question asks for nothing but the rest of the last answer.</summary>
public static class GoOn
{
    /// <summary>What the button under an answer that was cut off asks.</summary>
    public const string Question = "go on";

    private static readonly string[] Phrases = ["go on", "continue", "carry on", "keep going", "tell me more", "more", "finish it", "what else"];
    private static readonly HashSet<string> Ignored = ["please", "thambi", "and"];
    private const int MostWords = 5;
    /// <summary>May stand beside the phrase, together with the library's own words that name no topic.</summary>
    private static readonly HashSet<string> Fillers = ["ok", "okay", "yes", "yeah", "yep", "sure", "alright", "right", "now", "hey", "were", "left", "stopped"];
    private static readonly HashSet<string> Refusals = ["no", "not"];

    public static bool IsAsked(string question)
    {
        var words = AskWords.In(question).Where(word => !Ignored.Contains(word)).ToArray();
        if (words.Length is 0 or > MostWords || words.Any(Refusals.Contains)) return false;
        // "More about TCP" names a topic of its own.
        return Phrases.Any(phrase => AskWords.PositionOf(phrase, words) is { } place
            && AskWords.Without(place, words).All(word => Fillers.Contains(word) || StudyLibrary.StopWords.Contains(word)));
    }

    /// <summary>What to look for in the library: "go on" has no words to search with, so the question it
    /// continues is used.</summary>
    /// <param name="earlier">The questions before this one, oldest first.</param>
    public static string SearchQuestion(string question, IEnumerable<string> earlier) =>
        IsAsked(question) ? earlier.LastOrDefault(before => !IsAsked(before)) ?? question : question;
}

// ------------------------------------------------------------------ the screens

/// <summary>
/// Which screens go along with a question. Every picture costs, so with more than one screen only those
/// that matter are taken, and the AI may ask for the others (<see cref="Tag"/>).
///
/// The AI counts screens in the order their pictures are sent. Everything that names a screen (labels,
/// pointing, marks) uses its place in the list that was sent, never its place on the desk.
/// </summary>
/// <param name="Indexes">In the order they are sent: the one with the pointer first.</param>
public sealed partial record ScreenChoice(IReadOnlyList<int> Indexes, bool LeavesSomeOut)
{
    /// <param name="HasStudentMark">The student drew on it while asking.</param>
    public readonly record struct Screen(bool HasPointer = false, bool HasFrontWindow = false, bool HasStudentMark = false);

    /// <summary>The AI's answer when what the student means must be on a screen it was not shown.</summary>
    public const string Tag = "[OTHER SCREENS]";
    /// <summary>The most screens sent when it asks for the others.</summary>
    public const int Most = 4;

    public static readonly IReadOnlyList<string> NamesOtherScreens =
    [
        "other screen", "second screen", "both screens", "all screens", "all my screens", "every screen",
        "other monitor", "second monitor", "both monitors", "left screen", "right screen", "left monitor", "right monitor",
        "external display", "other display",
    ];

    public static ScreenChoice Choose(string question, IReadOnlyList<Screen> screens)
    {
        var order = PointerFirst(screens);
        var words = AskWords.In(question);
        if (NamesOtherScreens.Any(name => AskWords.Contains(name, words))) return new ScreenChoice(order, false);
        var matter = order.Where(i => screens[i].HasPointer || screens[i].HasFrontWindow || screens[i].HasStudentMark).ToArray();
        // Nothing is known about any of them, so none can be left out.
        return matter.Length == 0 ? new ScreenChoice(order, false) : new ScreenChoice(matter, matter.Length < screens.Count);
    }

    private static int[] PointerFirst(IReadOnlyList<Screen> screens) =>
        Enumerable.Range(0, screens.Count).OrderBy(i => screens[i].HasPointer ? 0 : 1).ToArray();

    /// <summary>The screens for the second look. When not all may go, those it has not seen come before
    /// those it has: what the student means is not on the ones it saw.</summary>
    public static IReadOnlyList<int> ForSecondLook(IReadOnlyList<Screen> screens, IReadOnlyCollection<int> shown, int allowed)
    {
        var order = PointerFirst(screens);
        var chosen = order.OrderBy(i => shown.Contains(i) ? 1 : 0).Take(Math.Max(0, Math.Min(allowed, Most))).ToHashSet();
        return order.Where(chosen.Contains).ToArray();
    }

    /// <summary>Goes at the end of the student's words when some screens were left out.</summary>
    public static string LeftOutNote(int screenCount) =>
        $"\n\n(the student has {screenCount} screens; only the ones that seem to matter are shown. if what they ask about is clearly on another one, reply with exactly {Tag} and nothing else.)";

    /// <summary>The reply is the tag and nothing else. A "nowhere to point" tag beside it says nothing.</summary>
    public static bool AsksForOtherScreens(string reply)
    {
        var rest = WithoutTag(reply);
        return rest != reply && !rest.Replace("[POINT:none]", "", StringComparison.OrdinalIgnoreCase).Any(c => char.IsLetter(c) || char.IsNumber(c));
    }

    /// <summary>The tag is never spoken, wherever it turns up.</summary>
    public static string WithoutTag(string reply) => TagPattern().Replace(reply, "");

    [GeneratedRegex(@"\[\s*OTHER\s+SCREENS?\s*\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();

    /// <summary>What the AI is told about one picture.</summary>
    /// <param name="position">Counts from 0 in the list that is sent.</param>
    public static string Label(int position, int count, bool hasPointer) =>
        count == 1 && hasPointer ? "user's screen (cursor is here)"
            : $"screen {position + 1} of {count} — " + (hasPointer ? "cursor is on this screen (primary focus)" : "secondary screen");

    /// <summary>The screen a window is on: the one that shows the most of it. Null when none does.</summary>
    public static int? Holding(RectD window, IReadOnlyList<RectD> displays)
    {
        int? holding = null;
        var most = 0.0;
        for (var i = 0; i < displays.Count; i++)
        {
            var part = displays[i].Intersect(window);
            if (part.Width * part.Height <= most) continue;
            most = part.Width * part.Height;
            holding = i;
        }
        return holding;
    }

    // ---- No picture at all ----

    private static readonly HashSet<string> PointingWords =
    [
        "this", "that", "here", "there", "these", "those", "it", "screen", "slide", "page", "window", "picture", "diagram", "graph",
        "figure", "image", "code", "error", "above", "below", "left", "right",
    ];
    private static readonly string[] Greetings =
        ["hi", "hello", "hey", "thanks", "thank you", "good morning", "good evening", "good night", "bye", "see you"];
    private const int LongestGreeting = 4;
    private static readonly string[] MemoryStarts = ["remember that", "remember i", "remember my", "from now on", "forget that", "forget my"];
    private static readonly string[] DictionaryWords = ["my dictionary", "it's spelled", "it is spelled"];

    /// <summary>The question plainly has nothing to do with the screen, so no picture is taken. Kept narrow
    /// on purpose: "what is TCP" gets its picture, because Thambi points at the slide while he explains.</summary>
    public static bool IsPlainlyNotAboutTheScreen(string question, bool somethingWasDrawn)
    {
        if (somethingWasDrawn) return false;
        var words = AskWords.In(question);
        // The "that" of "remember that" and the "it" of "it's spelled" point at nothing.
        static bool PointsAtNothing(IEnumerable<string> rest) => !rest.Any(PointingWords.Contains);

        if (IsGreeting(words)) return true;
        if (MemoryStarts.FirstOrDefault(start => AskWords.BeginsWith(start, words)) is { } begun)
            return PointsAtNothing(words.Skip(AskWords.In(begun).Count));
        foreach (var phrase in DictionaryWords)
            if (AskWords.PositionOf(phrase, words) is { } place) return PointsAtNothing(AskWords.Without(place, words));
        return false;
    }

    /// <summary>Made of greetings and "thambi", and of nothing else.</summary>
    private static bool IsGreeting(IReadOnlyList<string> words)
    {
        if (words.Count is 0 or > LongestGreeting) return false;
        var rest = words;
        var greeted = false;
        while (rest.Count > 0)
        {
            if (rest[0] == "thambi")
            {
                rest = rest.Skip(1).ToArray();
                continue;
            }
            if (Greetings.FirstOrDefault(greeting => AskWords.BeginsWith(greeting, rest)) is not { } said) return false;
            rest = rest.Skip(AskWords.In(said).Count).ToArray();
            greeted = true;
        }
        return greeted;
    }
}

// ------------------------------------------------------------------ an answer that reached its longest length

/// <summary>The AI stops in the middle of a sentence when an answer reaches the most it may write. The voice
/// must not break off there, and the student should know there is more.</summary>
public static partial class CutOffAnswer
{
    /// <summary>Said after the last whole sentence.</summary>
    public const string SpokenNote = "there's more. say go on and i'll continue.";
    /// <summary>Under a written answer, beside a button that asks to go on.</summary>
    public const string Line = "This answer reached the length limit.";
    public const string ButtonTitle = "Go on";

    /// <summary>What the AI service gives as its reason when it stopped there (<c>stop_reason</c>).</summary>
    public const string StopReason = "max_tokens";

    /// <summary>Cut in the middle of notes or of a drawing: those are shown as far as they go.</summary>
    public static bool EndsInsideNotesOrDrawing(string reply) => new[] { "NOTES", "DRAW" }.Any(name =>
    {
        var opened = reply.LastIndexOf($"[{name}]", StringComparison.OrdinalIgnoreCase);
        return opened >= 0 && reply.IndexOf($"[/{name}]", opened, StringComparison.OrdinalIgnoreCase) < 0;
    });

    /// <summary>The reply up to its last finished sentence, with the tags that belong to it. Notes and
    /// drawings before that stay whole. A reply without one finished sentence stays as it is.</summary>
    public static string ToLastSentence(string reply)
    {
        // A tag that was being written.
        var open = reply.LastIndexOf('[');
        var letters = open >= 0 && reply.IndexOf(']', open) < 0 ? reply[..open] : reply;
        // Only what comes after the last notes or drawing is cut.
        var start = BlockEnd().Matches(letters) is [.., var block] ? block.Index + block.Length : 0;

        // A full stop inside a tag ("fig. 2") ends no sentence.
        var masked = letters[start..].ToCharArray();
        var isInsideTag = false;
        for (var i = 0; i < masked.Length; i++)
        {
            var character = masked[i];
            if (character == '[') isInsideTag = true;
            if (isInsideTag) masked[i] = 'x';
            if (character == ']') isInsideTag = false;
        }
        var text = new string(masked);
        if (SentenceSplitter.Sentences(text) is not [.., var last] || SentenceSplitter.IsFinished(last)) return letters.Trim();
        var cut = start + text.LastIndexOf(last, StringComparison.Ordinal);
        if (cut <= 0) return letters.Trim();
        // Tags stand right after the sentence they belong to.
        return (letters[..cut] + TagsAtTheStart().Match(letters[cut..]).Value).Trim();
    }

    [GeneratedRegex(@"\[/(NOTES|DRAW)\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BlockEnd();

    [GeneratedRegex(@"^(\s*\[[^\[\]]*\])+", RegexOptions.CultureInvariant)]
    private static partial Regex TagsAtTheStart();
}

// ------------------------------------------------------------------ sooner to the first word

/// <summary>What is done before it is needed, and how long it is good for. Ages are in seconds, null when
/// there is nothing yet.</summary>
public static partial class AheadOfTime
{
    /// <summary>Pictures taken as the keys were let go show what the student asked about for this long.</summary>
    public const double PicturesLastSeconds = 3;
    /// <summary>The connection to the server is opened on a key press, at most this often.</summary>
    public const double ConnectionLastsSeconds = 60;
    /// <summary>A speech pass kept ready longer than this is replaced.</summary>
    public const double SpeechPassLastsSeconds = 150;

    public static bool ArePicturesFresh(double age) => age is >= 0 and < PicturesLastSeconds;
    public static bool IsConnectionDue(double? age) => IsOld(age, ConnectionLastsSeconds);
    public static bool IsSpeechPassDue(double? age) => IsOld(age, SpeechPassLastsSeconds);

    /// <summary>A clock that was set back makes an age below zero: then nothing is known, so it counts as old.</summary>
    private static bool IsOld(double? age, double limit) => age is not { } known || known < 0 || known > limit;

    /// <summary>The answer so far gives a place on the screen, so it is worth finding out where the screen is
    /// busy. Most answers name none.</summary>
    public static bool NamesAPlace(string reply) => PlacePattern().IsMatch(reply);

    [GeneratedRegex(@"\[(POINT:\s*\d|MARK:)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlacePattern();
}
