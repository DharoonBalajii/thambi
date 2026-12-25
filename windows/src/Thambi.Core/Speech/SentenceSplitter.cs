namespace Thambi.Core.Speech;

/// <summary>
/// Port of SpeechSentenceSplitter.swift. Splits a spoken answer into sentences.
/// Answers are written in lowercase ("...the title. then the graph."), and ordinary sentence
/// splitters do not treat ". t" as a break, so this one splits at ". " / "! " / "? " regardless of
/// capitalisation. Decimals ("3.5"), abbreviations ("e.g.") and ellipses do not split.
/// </summary>
public static class SentenceSplitter
{
    private static readonly HashSet<char> SentenceEndingCharacters = ['.', '!', '?', '…'];
    private static readonly HashSet<char> ClosingCharactersThatStayWithSentence = ['"', '\'', ')', ']', '”', '’'];
    private static readonly HashSet<string> AbbreviationsThatDoNotEndASentence =
    [
        "e.g.", "i.e.", "vs.", "etc.", "dr.", "mr.", "mrs.", "ms.", "fig.", "eq.", "approx.", "no.", "st.",
    ];

    public static IReadOnlyList<string> Sentences(string text)
    {
        var sentences = new List<string>();
        var current = new System.Text.StringBuilder();
        var index = 0;

        void FinishCurrentSentence()
        {
            var trimmed = current.ToString().Trim();
            if (trimmed.Length > 0) sentences.Add(trimmed);
            current.Clear();
        }

        while (index < text.Length)
        {
            var character = text[index];
            current.Append(character);
            if (!SentenceEndingCharacters.Contains(character))
            {
                index++;
                continue;
            }

            // Keep closing quotes and brackets attached to the sentence they close.
            var nextIndex = index + 1;
            while (nextIndex < text.Length && ClosingCharactersThatStayWithSentence.Contains(text[nextIndex]))
            {
                current.Append(text[nextIndex]);
                nextIndex++;
            }

            var isEndOfText = nextIndex >= text.Length;
            var isFollowedByWhitespace = nextIndex < text.Length && char.IsWhiteSpace(text[nextIndex]);
            if ((isEndOfText || isFollowedByWhitespace) && !EndsWithAbbreviation(current.ToString()))
            {
                FinishCurrentSentence();
                while (nextIndex < text.Length && char.IsWhiteSpace(text[nextIndex])) nextIndex++;
            }
            index = nextIndex;
        }
        FinishCurrentSentence();
        return sentences;
    }

    /// <summary>True when a sentence from <see cref="Sentences"/> ends as one does, not only because the text ended.</summary>
    public static bool IsFinished(string sentence)
    {
        var end = sentence.Length - 1;
        while (end >= 0 && ClosingCharactersThatStayWithSentence.Contains(sentence[end])) end--;
        return end >= 0 && SentenceEndingCharacters.Contains(sentence[end]) && !EndsWithAbbreviation(sentence);
    }

    private static bool EndsWithAbbreviation(string sentenceSoFar)
    {
        var words = sentenceSoFar.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 0 && AbbreviationsThatDoNotEndASentence.Contains(words[^1].ToLowerInvariant());
    }
}
