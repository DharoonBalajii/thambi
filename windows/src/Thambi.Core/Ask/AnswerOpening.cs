using Thambi.Core.Speech;
using Thambi.Core.Study;

namespace Thambi.Core.Ask;

/// <summary>
/// The first sentence of a spoken answer, said while the rest is still arriving (AnswerOpening.swift).
/// This decides when that may be done, how far the opening goes, and what is left to say once the whole
/// answer is there. The whole answer is read exactly as an answer without an opening; only what the
/// student has already heard is taken off the front.
///
/// Pure rules. The examples are in Tests/fixtures/ask-cost.json, which the Mac's tests read too.
/// </summary>
public static class AnswerOpening
{
    /// <summary>Off: every answer is spoken once all of it is there.</summary>
    public static readonly bool IsEnabled = true;
    /// <summary>Shorter than this the voice would be done before anything else has arrived.</summary>
    public const int Shortest = 40;
    /// <summary>A tag that is still open after this many characters is not one.</summary>
    public const int LongestTag = 200;

    /// <summary>Only a plain spoken answer to a plain question may begin early. In the other cases what
    /// comes later can change what should have been said first.</summary>
    public static bool IsAllowed(bool asksForDrawing, bool asksForWriting, bool asksForDoing, bool mayHandOver, bool leavesScreensOut, bool hasSomethingToSayFirst) =>
        IsEnabled && !asksForDrawing && !asksForWriting && !asksForDoing && !mayHandOver && !leavesScreensOut && !hasSomethingToSayFirst;

    public enum Found
    {
        /// <summary>Not enough has arrived to tell.</summary>
        NotYet,
        Opening,
        /// <summary>This answer has no opening: it is spoken once all of it is there.</summary>
        None,
    }

    /// <param name="Opening">The beginning of the answer as it was written, with the tags that belong to it.
    /// Empty unless there is one.</param>
    public readonly record struct Look(Found Found, string Opening = "");

    /// <summary>Looks at the answer so far. Asked again with every piece that arrives, until it says
    /// something else than <see cref="Found.NotYet"/>.</summary>
    public static Look LookAt(string text)
    {
        // Reasoning that leaked out, or code: neither is for the voice.
        if (text.Contains('<') || text.Contains("```", StringComparison.Ordinal)) return new Look(Found.None);
        int at = 0, heard = 0;

        void SkipSpaces() { while (at < text.Length && char.IsWhiteSpace(text[at])) at++; }
        // Something else has begun after what was read so far, and that is long enough. A "`" may turn out to be code.
        bool IsOpening() => heard >= Shortest && at < text.Length && text[at] != '[' && text.AsSpan(at).ContainsAnyExcept('`');

        SkipSpaces();
        while (at < text.Length)
        {
            var tag = text.IndexOf('[', at);
            foreach (var sentence in SentenceSplitter.Sentences(tag < 0 ? text[at..] : text[at..tag]))
            {
                at += sentence.Length;
                heard += ReadableText.Count(sentence);
                SkipSpaces();
                // The last one is still being written, unless a tag closes it.
                if (at >= text.Length) return new Look(Found.NotYet);
                if (!SentenceSplitter.IsFinished(sentence)) return new Look(Found.None);
                if (IsOpening()) return new Look(Found.Opening, text[..at]);
            }
            // Only something no sentence was made of is left: no use waiting for it.
            if (text[at] != '[') return new Look(Found.None);
            // Only a place on the screen belongs to the sentence before it.
            if (heard == 0) return new Look(Found.None);
            var rest = text[at..];
            if (!IsStartOfEither(rest, "[POINT:") && !IsStartOfEither(rest, "[MARK:")) return new Look(Found.None);
            var end = rest.IndexOf(']');
            if (end < 0) return new Look(ReadableText.Count(rest) > LongestTag ? Found.None : Found.NotYet);
            at += end + 1;
            SkipSpaces();
            if (IsOpening()) return new Look(Found.Opening, text[..at]);
        }
        return new Look(Found.NotYet);
    }

    /// <summary>One of them is how the other begins: a tag may have arrived only in part.</summary>
    private static bool IsStartOfEither(string one, string other) =>
        one.StartsWith(other, StringComparison.Ordinal) || other.StartsWith(one, StringComparison.Ordinal);

    // ---------------------------------------------------------------- what is left to say

    /// <summary>A piece of the spoken answer, with what appears on the screen as the voice begins it.
    /// Things are compared by what they are, not by their number.</summary>
    public sealed record Piece<T>(string Text, IReadOnlyList<T> Shows);

    /// <summary>
    /// What is still to be said of the whole answer, <paramref name="pieces"/>, after <paramref name="heard"/>.
    /// Something to show that belonged to words already heard comes with the next words; a last piece may
    /// have only that.
    /// </summary>
    public static IReadOnlyList<Piece<T>> Remaining<T>(IReadOnlyList<Piece<T>> heard, IReadOnlyList<Piece<T>> pieces)
    {
        var shown = heard.SelectMany(piece => piece.Shows).ToList();
        var left = new List<Piece<T>>();
        var waiting = new List<T>();

        // "text" is what is left of the piece.
        void Keep(string text, Piece<T> piece)
        {
            foreach (var thing in piece.Shows)
                if (!shown.Remove(thing)) waiting.Add(thing);
            if (text.Length == 0) return;
            left.Add(new Piece<T>(text, waiting.ToArray()));
            waiting.Clear();
        }

        var said = string.Concat(heard.Select(piece => Letters(piece.Text)));
        var all = string.Concat(pieces.Select(piece => Letters(piece.Text)));
        if (all.StartsWith(said, StringComparison.Ordinal))
        {
            var toSkip = said.Length;
            foreach (var piece in pieces)
            {
                var from = 0;
                for (; toSkip > 0 && from < piece.Text.Length; from++)
                    if (!char.IsWhiteSpace(piece.Text[from])) toSkip--;
                Keep(piece.Text[from..].Trim(), piece);
            }
        }
        else
        {
            // The answer turned out to begin differently. Sentences that were heard are left out wherever
            // they stand now.
            var saidSentences = heard.SelectMany(piece => SentenceSplitter.Sentences(piece.Text)).Select(Letters).ToList();
            foreach (var piece in pieces)
                Keep(string.Join(' ', SentenceSplitter.Sentences(piece.Text).Where(sentence => !saidSentences.Remove(Letters(sentence))).ToArray()), piece);
        }
        if (waiting.Count > 0) left.Add(new Piece<T>("", waiting.ToArray()));
        return left;
    }

    /// <summary>What appears after the last words has no words of its own to come with ("... the queue. [POINT:...]
    /// [MARK:...]"): it comes with the words before it.</summary>
    public static IReadOnlyList<Piece<T>> WithWords<T>(IReadOnlyList<Piece<T>> pieces)
    {
        var last = pieces.Count - 1;
        while (last >= 0 && pieces[last].Text.Length == 0) last--;
        if (last < 0 || last == pieces.Count - 1) return pieces;
        var result = pieces.Take(last + 1).ToArray();
        result[last] = result[last] with { Shows = pieces.Skip(last).SelectMany(piece => piece.Shows).ToArray() };
        return result;
    }

    /// <summary>Spaces and line breaks are set differently once tags are taken out.</summary>
    private static string Letters(string text) => string.Concat(text.Where(character => !char.IsWhiteSpace(character)));
}
