using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Thambi.Core.Tags;

/// <summary>What can be drawn over the screen. The order is part of a hand-drawn shape's pattern, so
/// new kinds go at the end, on both platforms.</summary>
public enum MarkKind { Box, Underline, Circle, Highlight, Arrow, Number, Bracket, Spotlight, Tick, Cross }

public static class MarkKinds
{
    /// <summary>How many numbers its tag has.</summary>
    public static int NumberCount(this MarkKind kind) => kind switch
    {
        MarkKind.Circle => 3,
        MarkKind.Number or MarkKind.Tick or MarkKind.Cross => 2,
        _ => 4,
    };

    /// <summary>The word for it in a tag, the same on the Mac.</summary>
    public static string Word(this MarkKind kind) => kind.ToString().ToLowerInvariant();
}

/// <summary>A mark as the model wrote it, in screenshot pixels (top-left origin).</summary>
/// <param name="Numbers">A region: x1, y1, x2, y2. An arrow: from x, y, to x, y. A circle: centre x, y, radius.
/// A number, a tick and a cross: x, y.</param>
/// <param name="ScreenNumber">Which screen (1-based), or null for the screen the cursor is on.</param>
public sealed record MarkTag(MarkKind Kind, IReadOnlyList<double> Numbers, string Label, int? ScreenNumber)
{
    public bool Equals(MarkTag? other) =>
        other is not null && Kind == other.Kind && Numbers.SequenceEqual(other.Numbers) && Label == other.Label && ScreenNumber == other.ScreenNumber;

    public override int GetHashCode() => HashCode.Combine(Kind, Label, ScreenNumber, Numbers.Count);
}

public abstract record TimedEvent
{
    public sealed record RevealStep : TimedEvent;
    public sealed record Mark(MarkTag Tag) : TimedEvent;
}

/// <summary>A cut of the answer text, with the indexes of the events whose tags followed it.</summary>
public sealed record TimedPiece(string Text, IReadOnlyList<int> EventIndexes);

/// <summary>
/// Port of SpeechTimedTags.swift. Things that happen at a moment in the spoken answer besides
/// pointing:
///   [STEP]                          the next part of the drawing appears
///   [MARK:box:x1,y1,x2,y2:label]    a box is drawn around a region of the screen; the same for
///                                   underline, highlight, bracket, spotlight and arrow
///   [MARK:circle:x,y,r:label]
///   [MARK:number:x,y:label]         a numbered badge (the app counts), a tick or a cross
/// A tag is written right after the sentence it belongs to and takes effect when the voice starts
/// that sentence, exactly like [POINT].
/// </summary>
public static class TimedTags
{
    public const int MaximumMarksPerAnswer = 12;
    public const int MaximumStepsPerAnswer = 12;
    /// <summary>Labels are the model's own words. Longer ones are cut.</summary>
    public const int MaximumLabelCharacters = 40;

    // Stand-ins left where a tag was, so its place survives the other parsing. Never spoken.
    private const char Open = '⟦';   // ⟦
    private const char Close = '⟧';  // ⟧

    // The last part catches every mark tag that is no good (an unknown kind, words for numbers), so a
    // mistake is never read out. One that was never closed goes only as far as it looks like a tag:
    // the sentence after it is still spoken.
    private static readonly Regex TagPattern = new(
        @"\[STEP(?::?\s*\d*)?\]|\[MARK:(" + string.Join('|', Enum.GetValues<MarkKind>().Select(kind => kind.Word())) + @"):([0-9.,\s-]+?)(?::(?!screen\d+\])([^\]:]*?))?(?::screen(\d+))?\]"
            + @"|\[MARK\b(?:[^\[\]\r\n]{0,160}\]|[\w:.,-]*(?:\s+[0-9.,:-]+\w*)*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Replaces every [STEP] and [MARK:...] tag with a numbered stand-in and returns what each one means.</summary>
    public static (string Text, IReadOnlyList<TimedEvent> Events) Extract(string text)
    {
        var events = new List<TimedEvent>();
        var result = new StringBuilder();
        var position = 0;
        int markCount = 0, stepCount = 0;
        foreach (Match match in TagPattern.Matches(text))
        {
            result.Append(text, position, match.Index - position);
            position = match.Index + match.Length;

            TimedEvent? timedEvent = null;
            if (match.Groups[1].Success)
            {
                var kind = Enum.Parse<MarkKind>(match.Groups[1].Value, ignoreCase: true);
                var numbers = match.Groups[2].Value.Split(',')
                    .Select(part => double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? (double?)value : null)
                    .Where(value => value.HasValue).Select(value => value!.Value).ToArray();
                var label = match.Groups[3].Success ? match.Groups[3].Value.Trim() : "";
                // The app counts the badges: a number the model wrote all the same would only disagree.
                if (kind == MarkKind.Number && label.All(character => "0123456789#.) ".Contains(character))) label = "";
                int? screenNumber = match.Groups[4].Success && int.TryParse(match.Groups[4].Value, out var screen) ? screen : null;
                var isWellFormed = numbers.Length == kind.NumberCount() && numbers.All(n => double.IsFinite(n) && n >= 0 && n <= 20000);
                if (isWellFormed && markCount < MaximumMarksPerAnswer)
                {
                    markCount++;
                    timedEvent = new TimedEvent.Mark(new MarkTag(kind, numbers, Shortened(label), screenNumber));
                }
            }
            else if (stepCount < MaximumStepsPerAnswer && match.Value.StartsWith("[step", StringComparison.OrdinalIgnoreCase))
            {
                stepCount++;
                timedEvent = new TimedEvent.RevealStep();
            }
            // A tag that is dropped (malformed, or over the limit) simply disappears from the text.
            if (timedEvent is not null)
            {
                result.Append(' ').Append(Open).Append(events.Count.ToString(CultureInfo.InvariantCulture)).Append(Close).Append(' ');
                events.Add(timedEvent);
            }
        }
        result.Append(text, position, text.Length - position);
        return (result.ToString(), events);
    }

    /// <summary>A label cut to its longest length, never in the middle of a character.</summary>
    public static string Shortened(string label)
    {
        if (label.Length <= MaximumLabelCharacters) return label;
        var characters = new StringInfo(label);
        return characters.LengthInTextElements <= MaximumLabelCharacters ? label : characters.SubstringByTextElements(0, MaximumLabelCharacters);
    }

    /// <summary>The text with all stand-ins removed.</summary>
    public static string Stripped(string text)
    {
        var withoutStandIns = Regex.Replace(text, @"\s*" + Open + @"\d+" + Close + @"\s*", " ");
        var tidied = Regex.Replace(withoutStandIns, @"[ \t]{2,}", " ");
        tidied = Regex.Replace(tidied, @" ([.,!?])", "$1");
        return tidied.Trim();
    }

    /// <summary>
    /// Cuts text at its stand-ins. Each piece carries the events whose tags followed it, to fire
    /// when the voice starts that piece. Events with no sentence before them ride on the next piece.
    /// </summary>
    public static IReadOnlyList<TimedPiece> Split(string text)
    {
        var pieces = new List<(string Text, List<int> Events)>();
        var current = new StringBuilder();
        var carriedForward = new List<int>();
        for (var i = 0; i < text.Length; i++)
        {
            var character = text[i];
            if (character != Open)
            {
                current.Append(character);
                continue;
            }
            var digits = new StringBuilder();
            i++;
            while (i < text.Length && text[i] != Close) digits.Append(text[i++]);
            if (!int.TryParse(digits.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var index)) continue;

            var pieceText = current.ToString().Trim();
            if (pieceText.Length == 0)
            {
                // Stacked tags, or a tag before any words.
                if (pieces.Count == 0 || carriedForward.Count > 0) carriedForward.Add(index);
                else pieces[^1].Events.Add(index);
            }
            else
            {
                pieces.Add((pieceText, [.. carriedForward, index]));
                carriedForward = [];
            }
            current.Clear();
        }
        var trailing = current.ToString().Trim();
        if (trailing.Length > 0 || carriedForward.Count > 0) pieces.Add((trailing, carriedForward));
        return pieces.Select(piece => new TimedPiece(piece.Text, piece.Events)).ToArray();
    }

    /// <summary>Removes reasoning the model was meant to keep to itself. An unclosed block runs to the end.</summary>
    public static string WithoutLeakedReasoning(string text) =>
        Regex.Replace(text, @"<(reasoning|thinking|scratchpad)>[\s\S]*?(</\1>|$)", " ", RegexOptions.IgnoreCase).Trim();

    private static readonly string[] MarkRequests =
    [
        @"\b(?:mark|highlight|circle|underline|outline|annotate|box|put a box|point\s+out|show\s+me\s+where)\b",
        @"(?<!\b(?:the|this|that|these|those|what|which|each|every|curly|square|closing|opening)\s)\b(?:arrows?|brackets?|spotlight)\b",
        @"(?<!\b(?:the|a|an|this|that|what|which|same|right|page|phone)\s)\b(?:number|tick)\s+(?:the|these|those|them|each|every|all|my)\b",
        @"\b(?:put|add|place)\s+(?:(?:a|an|some)\s+)?(?:\w+\s+)?(?:ticks?|cross(?:es)?|numbers)\s+(?:on|over|by|beside|next\s+to|against)\b",
    ];

    private const string DrawOnScreenRequest =
        @"\bdraw(?:ing)?\s+(?:me\s+)?(?:(?:a|an|the|some|two|three)\s+)?(?:\w+\s+)?(?:box(?:es)?|circles?|rings?|rectangles?|arrows?|lines?|brackets?|ticks?|cross(?:es)?)\s+(?:(?:a?round|under(?:neath)?|over|beside|next\s+to|pointing\s+(?:to|at))\s+(?:the|this|that|these|those|my|it|them|each|every|all|what|where|line|word|step|question|paragraph|row|column)|on\s+(?:the|this|my)\s+(?:screen|slide|page|picture|photo|image))\b";

    /// <summary>
    /// True when the user's own words ask for something on the screen to be marked. Words that also
    /// name things on a page count only as something to do: "put an arrow there" does, "what does
    /// this arrow mean" and "the atomic number" do not.
    /// </summary>
    public static bool UserAskedToMark(string transcript) =>
        MarkRequests.Any(pattern => Regex.IsMatch(transcript, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) || UserAskedToDrawOnScreen(transcript);

    /// <summary>"Draw a circle around the mistake" asks for a mark on what is already on the screen, not
    /// for a new drawing in its own window, although it says "draw".</summary>
    public static bool UserAskedToDrawOnScreen(string transcript) =>
        Regex.IsMatch(transcript, DrawOnScreenRequest, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The two texts below are part of the cached instructions. The Mac sends the same bytes
    // (SpeechTimedTags.swift) and both sides' tests compare them: change them together. Git may check
    // this file out with Windows line endings, so those are put right here.

    /// <summary>Sent only when the user asked for marks, so the model uses them instead of the pointer.</summary>
    public static readonly string MarkRequestSection = """
        marking request:
        the user asked you to mark things on their screen. for every region you mention, use the [MARK:...] tag that fits it best, right after its sentence, and do not use [POINT] in this answer. a box or band must cover the whole region you mean.
        """.ReplaceLineEndings("\n");

    /// <summary>Instructions for marking, added to the long instructions.</summary>
    public static readonly string MarkPromptSection = """


        marking the screen:
        when a whole region matters rather than one spot (a paragraph, a line of code, a row of a table, one part of a diagram), mark it on the screen instead of pointing. put the tag right after the sentence about that region. coordinates work as in [POINT], and a region goes from its top-left to its bottom-right corner:
        [MARK:highlight:x1,y1,x2,y2:label] a see-through band over text.
        [MARK:underline:x1,y1,x2,y2:label] a line under text, from its left end to its right end.
        [MARK:box:x1,y1,x2,y2:label] a box around a region.
        [MARK:circle:x,y,r:label] a circle around something small, centre and radius.
        [MARK:bracket:x1,y1,x2,y2:label] a bracket beside several lines.
        [MARK:arrow:x1,y1,x2,y2:label] an arrow from the first point to the second, to connect two things.
        [MARK:number:x,y:label] a numbered badge beside something, for steps in order. the app counts by itself, so never write the number.
        [MARK:spotlight:x1,y1,x2,y2:label] dims everything else. only when asked to look at one place.
        [MARK:tick:x,y] and [MARK:cross:x,y] beside what is right or wrong, only when checking the user's own work.
        the label is one to three words and may be left out. at most eight marks in an answer. mark only what is visible in the screenshot, and never mark and point at the same thing. append :screenN as with [POINT] for another screen.
        """.ReplaceLineEndings("\n");

    /// <summary>
    /// Goes with the question when the student chose "Prefer marks to the pointer" in Settings. It is
    /// part of the user's message, so the cached instructions stay the same for everyone.
    /// </summary>
    public static readonly string PreferMarksNote = """


        (when you show something on the screen in this answer, mark its region with a [MARK:...] tag instead of pointing at it.)
        """.ReplaceLineEndings("\n");
}
