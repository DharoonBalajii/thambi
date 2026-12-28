using System.Text.RegularExpressions;

namespace Thambi.Core.Practice;

public enum ExplanationLevel { Adaptive, Foundations, Advanced, Guided }
public enum AnswerLanguage { Automatic, English, Tamil, Hindi, TamilEnglish, HindiEnglish }

public static class Coaching
{
    public static string Instructions(ExplanationLevel level, AnswerLanguage language)
    {
        var depth = level switch
        {
            ExplanationLevel.Foundations => "Start with a familiar example and define new vocabulary.",
            ExplanationLevel.Advanced => "Assume the basics, show the reasoning and discuss one important exception.",
            ExplanationLevel.Guided => "Teach one step at a time. Give one hint and ask the student to try the next step before continuing.",
            _ => ""
        };
        var style = language switch
        {
            AnswerLanguage.English => "English",
            AnswerLanguage.Tamil => "Tamil",
            AnswerLanguage.Hindi => "Hindi",
            AnswerLanguage.TamilEnglish => "conversational Tamil mixed with English technical terms",
            AnswerLanguage.HindiEnglish => "conversational Hindi mixed with English technical terms",
            _ => ""
        };
        return (depth.Length == 0 ? "" : "\n" + depth) + (style.Length == 0 ? "" :
            $"\nUse {style} for the explanation. Keep code, quoted UI labels, citations and machine-readable tags unchanged.");
    }

    // A revision cue, never an automatic grade. Synonyms and equivalent maths may use different words.
    public static string Compare(string explanation, string answer)
    {
        static IEnumerable<string> Words(string input) => Regex.Matches(input, @"[\p{L}\p{M}\p{N}]+")
            .Select(m => m.Value).Where(w => w.Length >= 4 || w.All(char.IsDigit));
        var said = Words(explanation).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missed = Words(answer).Distinct(StringComparer.OrdinalIgnoreCase).Where(w => !said.Contains(w))
            .OrderByDescending(w => w.Length).Take(4).ToArray();
        return missed.Length == 0 ? "Check your reasoning against the answer before rating yourself."
            : "Terms to compare with your explanation  ·  " + string.Join(", ", missed);
    }
}
