using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Thambi.Core.Tags;

public enum MarkKind { Box, Underline, Circle, Highlight, Bracket, Arrow, Compare, Curve, Dashed }

/// <summary>A mark as the model wrote it, in screenshot pixels (top-left origin).</summary>
/// <param name="Numbers">box and underline: x1, y1, x2, y2. circle: centre x, centre y, radius.</param>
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
///   [STEP]                              the next part of the drawing appears
///   [MARK:box:x1,y1,x2,y2:label]        a box around a region of the screen
///   [MARK:underline:x1,y1,x2,y2:label]
///   [MARK:circle:x,y,r:label]
/// A tag is written right after the sentence it belongs to and takes effect when the voice starts
/// that sentence, exactly like [POINT].
/// </summary>
public static class TimedTags
{
    public const int MaximumMarksPerAnswer = 6;
    public const int MaximumStepsPerAnswer = 12;

    // Stand-ins left where a tag was, so its place survives the other parsing. Never spoken.
    private const char Open = '⟦';   // ⟦
    private const char Close = '⟧';  // ⟧

    private static readonly Regex TagPattern = new(
        @"\[STEP(?::?\s*\d*)?\]|\[MARK:(box|underline|circle|highlight|bracket|arrow|compare|curve|dashed):([0-9.,\s-]+?)(?::([^\]:]*?))?(?::screen(\d+))?\]",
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
                int? screenNumber = match.Groups[4].Success && int.TryParse(match.Groups[4].Value, out var screen) ? screen : null;
                var isWellFormed = (kind == MarkKind.Circle ? numbers.Length == 3 : numbers.Length == 4)
                    && numbers.All(n => double.IsFinite(n) && n >= 0 && n <= 20000);
                if (isWellFormed && markCount < MaximumMarksPerAnswer)
                {
                    markCount++;
                    timedEvent = new TimedEvent.Mark(new MarkTag(kind, numbers, label.Length > 40 ? label[..40] : label, screenNumber));
                }
            }
            else if (stepCount < MaximumStepsPerAnswer)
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

    /// <summary>True when the user's own words ask for something on the screen to be marked.</summary>
    public static bool UserAskedToMark(string transcript) =>
        Regex.IsMatch(transcript, @"\b(mark|highlight|circle|underline|outline|annotate|box|bracket|draw an? (curved |dashed )?arrow|dotted path)\b", RegexOptions.IgnoreCase);

    /// <summary>Sent only when the user asked for marks, so the model uses them instead of the pointer.</summary>
    public const string MarkRequestSection = """
        marking request:
        the user asked you to mark things on their screen. use the requested mark style from the marking instructions right after its sentence, and do not use [POINT] in this answer. boxes must cover the whole region you mean.
        """;

    /// <summary>Instructions for marking, added to the long instructions.</summary>
    public const string MarkPromptSection = """


        marking the screen:
        when a whole region matters rather than one spot (a paragraph, a line of code, a row of a table, one part of a diagram), draw on the screen instead of pointing. put the tag right after the sentence about that region, same coordinates as [POINT]:
        [MARK:box:x1,y1,x2,y2:label] a box around a region, from its top-left corner to its bottom-right corner.
        [MARK:underline:x1,y1,x2,y2:label] a line under a piece of text, from its left end to its right end.
        [MARK:circle:x,y,r:label] a circle around something small, centre and radius.
        [MARK:highlight:x1,y1,x2,y2:label] a translucent highlight over text.
        [MARK:bracket:x1,y1,x2,y2:label] group a block of lines with a left bracket.
        [MARK:arrow:x1,y1,x2,y2:label] connect two items in order, from the first to the second. use compare for a two-headed comparison, curve for a curved arrow, or dashed for a dotted path.
        the label is one to three words and may be left out. at most five marks in an answer, only around things visible in the screenshot, and never mark and point at the same thing. append :screenN as with [POINT] for another screen.
        """;
}
