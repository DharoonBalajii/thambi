namespace Thambi.Core.Study;

/// <summary>
/// What Thambi is told about the language of an answer when the student has not chosen one: "Same as
/// my question" in StudyLanguage.swift. The stores use it until they are given the chosen language.
/// </summary>
public static class AnswerLanguage
{
    public const string SameAsQuestion = "\n- reply in the language and script the student wrote in (tamil, hindi, tanglish, english or any other). keep technical terms in english, the way exams write them.";

    /// <summary>Added to a system prompt. Nothing for material Thambi makes on its own (quiz questions,
    /// cards), where there is no question whose language could be followed.</summary>
    public static string Instruction(bool answeringStudent) => answeringStudent ? SameAsQuestion : "";
}
