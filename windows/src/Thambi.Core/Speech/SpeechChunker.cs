namespace Thambi.Core.Speech;

/// <summary>A piece of the spoken answer, with an optional action fired when the voice starts saying it.</summary>
public sealed record SpokenSegment(string Text, Action? OnStartedSpeaking = null);

/// <summary>
/// One unit of audio: a sentence (or the first phrase of a long first sentence).
/// <see cref="Text"/> is what the voice says (abbreviations spelled out); <see cref="DisplayText"/>
/// is the sentence as written, for captions.
/// </summary>
public sealed record SpeechChunk(string Text, string DisplayText, double GapAfterSeconds, Action? OnStartedSpeaking);

/// <summary>Port of SystemSpeechTTSClient.makeSpeechChunks (Mac).</summary>
public static class SpeechChunker
{
    public const double GapAfterSentenceSeconds = 0.28;
    public const double GapAfterPhraseSeconds = 0.12;
    /// <summary>A first sentence longer than this is cut at its first comma so audio starts sooner.</summary>
    public const int LongFirstSentenceCharacterThreshold = 80;
    public const int EarliestFirstSentenceSplitCharacterOffset = 28;

    /// <summary>
    /// Turns segments into speakable chunks. Each segment's action rides on its first chunk; a
    /// segment with no text carries its action over to the next chunk so it still fires.
    /// </summary>
    /// <param name="isFirstPart">False for the rest of an answer that is being spoken already.</param>
    /// <param name="isLastPart">False while more of the answer is still to come.</param>
    public static IReadOnlyList<SpeechChunk> MakeChunks(IReadOnlyList<SpokenSegment> segments, bool isFirstPart = true, bool isLastPart = true)
    {
        var chunks = new List<SpeechChunk>();
        var carried = new List<Action>();

        for (var segmentIndex = 0; segmentIndex < segments.Count; segmentIndex++)
        {
            var segment = segments[segmentIndex];
            if (segment.OnStartedSpeaking is { } action) carried.Add(action);

            var segmentChunks = SplitIntoChunks(segment.Text, splitLongFirstSentence: isFirstPart && segmentIndex == 0);
            if (segmentChunks.Count == 0) continue;

            if (carried.Count > 0)
            {
                var toFire = carried.ToArray();
                carried.Clear();
                segmentChunks[0] = segmentChunks[0] with { OnStartedSpeaking = () => { foreach (var fire in toFire) fire(); } };
            }
            chunks.AddRange(segmentChunks);
        }

        // Pause between segments like between sentences; nothing after the very last chunk.
        for (var i = 0; i < chunks.Count; i++)
        {
            if (isLastPart && i == chunks.Count - 1) chunks[i] = chunks[i] with { GapAfterSeconds = 0 };
            else if (chunks[i].GapAfterSeconds == 0) chunks[i] = chunks[i] with { GapAfterSeconds = GapAfterSentenceSeconds };
        }
        return chunks;
    }

    private static List<SpeechChunk> SplitIntoChunks(string text, bool splitLongFirstSentence)
    {
        static SpeechChunk Chunk(string written, double gap) => new(AcronymSpeller.SpelledOut(written), written, gap, null);

        var sentences = SentenceSplitter.Sentences(text);
        var chunks = new List<SpeechChunk>();
        for (var i = 0; i < sentences.Count; i++)
        {
            var sentence = sentences[i];
            if (splitLongFirstSentence && i == 0 && sentence.Length > LongFirstSentenceCharacterThreshold
                && sentence.Length > EarliestFirstSentenceSplitCharacterOffset)
            {
                var commaIndex = sentence.IndexOf(',', EarliestFirstSentenceSplitCharacterOffset);
                if (commaIndex >= 0)
                {
                    var leading = sentence[..(commaIndex + 1)].Trim();
                    var trailing = sentence[(commaIndex + 1)..].Trim();
                    if (leading.Length > 0 && trailing.Length > 0)
                    {
                        chunks.Add(Chunk(leading, GapAfterPhraseSeconds));
                        chunks.Add(Chunk(trailing, GapAfterSentenceSeconds));
                        continue;
                    }
                }
            }
            chunks.Add(Chunk(sentence, GapAfterSentenceSeconds));
        }
        return chunks;
    }
}
