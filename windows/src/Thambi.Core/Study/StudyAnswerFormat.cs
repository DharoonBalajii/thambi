using System.Globalization;
using System.Text.RegularExpressions;

namespace Thambi.Core.Study;

/// <summary>
/// How long and in what shape a written answer should be (StudyAnswerFormat.swift). Indian
/// university exams mark answers by length and structure: a 2-mark answer is a crisp definition, a
/// 10-mark answer has an introduction, headed points, a diagram and a conclusion. The student picks
/// the marks in Ask, or just writes "for 5 marks" in the question. The number is what is saved.
/// </summary>
public enum StudyAnswerFormat
{
    Normal = 0,
    TwoMarks = 2,
    FiveMarks = 5,
    TenMarks = 10,
    SixteenMarks = 16,
}

public static class StudyAnswerFormatRules
{
    /// <summary>In the order the menu shows them.</summary>
    public static readonly IReadOnlyList<StudyAnswerFormat> All = Enum.GetValues<StudyAnswerFormat>();

    public static string Title(this StudyAnswerFormat format) => format == StudyAnswerFormat.Normal ? "Normal answer" : $"{(int)format} marks";

    public static string ShortTitle(this StudyAnswerFormat format) => format == StudyAnswerFormat.Normal ? "Normal" : $"{(int)format} marks";

    /// <summary>What the model is told about the shape of the answer. Null for a normal one.</summary>
    public static string? Instruction(this StudyAnswerFormat format) => format switch
    {
        StudyAnswerFormat.TwoMarks =>
            "write this as a 2-mark university exam answer: 40 to 70 words. a precise definition or statement first, then one line of key point or example. no headings.",
        StudyAnswerFormat.FiveMarks =>
            "write this as a 5-mark university exam answer: about 150 to 250 words. a one-line definition, then 4 to 6 bullet points with the key terms in bold, one short example, and a one-line diagram description if a diagram would earn marks (\"diagram: ...\").",
        StudyAnswerFormat.TenMarks =>
            "write this as a 10-mark university exam answer: about 400 to 600 words. a short introduction, 3 to 5 headed sections (### headings) each with points, a labelled diagram described in words (\"diagram: ...\") where one earns marks, an example or worked case, advantages or limitations if relevant, and a two-line conclusion.",
        StudyAnswerFormat.SixteenMarks =>
            "write this as a 16-mark university exam answer (the long part-c question): about 700 to 1000 words. introduction, 5 to 7 headed sections (### headings) with points and sub-points, one or two labelled diagrams described in words (\"diagram: ...\"), a worked example or case study, a comparison or advantages and limitations, and a conclusion.",
        _ => null,
    };

    /// <summary>Output room for each length, so a long answer is not cut off and a short one stays short.</summary>
    public static int MaximumOutputTokens(this StudyAnswerFormat format) => format switch
    {
        StudyAnswerFormat.TwoMarks => 300,
        StudyAnswerFormat.FiveMarks => 700,
        StudyAnswerFormat.TenMarks => 1_500,
        StudyAnswerFormat.SixteenMarks => 2_300,
        _ => 1_200,
    };

    // The Mac's \b...\b. A letter with an Indian vowel sign is part of a word there but not for C#'s
    // \b, so the edges are written out: marks and joiners count as part of the word.
    private static readonly Regex MarksInQuestion = new(
        @"(?<![\w\p{M}\u200C\u200D])(\d{1,2})\s*-?\s*(marks?|m)(?![\w\p{M}\u200C\u200D])", RegexOptions.CultureInvariant);

    /// <summary>"for 5 marks", "5-mark answer", "10 marks", "16m". Null when the question names no marks.</summary>
    public static StudyAnswerFormat? Detected(string question)
    {
        var lowered = question.ToLowerInvariant();
        var match = MarksInQuestion.Match(lowered);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var marks)) return null;
        // "16m" could be sixteen metres; only count bare "m" with words like answer or question nearby.
        if (match.Groups[2].Value == "m" && !lowered.Contains("answer", StringComparison.Ordinal) && !lowered.Contains("question", StringComparison.Ordinal)) return null;
        return ClosestToMarks(marks);
    }

    /// <summary>Exams also use 3, 4, 6, 8, 12 and 13 marks; each goes to the nearest shape.</summary>
    public static StudyAnswerFormat? ClosestToMarks(int marks) => marks switch
    {
        < 1 or > 25 => null,
        <= 3 => StudyAnswerFormat.TwoMarks,
        <= 7 => StudyAnswerFormat.FiveMarks,
        <= 13 => StudyAnswerFormat.TenMarks,
        _ => StudyAnswerFormat.SixteenMarks,
    };
}
