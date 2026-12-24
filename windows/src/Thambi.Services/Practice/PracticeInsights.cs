using Thambi.Core.Practice;

namespace Thambi.Services.Practice;

/// <summary>One answered question, as the practice store hands it on.</summary>
public sealed record PracticeAttempt
{
    public required string Subject { get; init; }
    public required string Question { get; init; }
    public required string Expected { get; init; }
    /// <summary>Empty when the student wrote nothing.</summary>
    public required string StudentAnswer { get; init; }
    public required AnswerVerdict Verdict { get; init; }
    /// <summary>The topic when no unit of the study plan fits: the topic a mistake had before, else the material the question came from.</summary>
    public string? MaterialTitle { get; init; }
    public string? SourceLabel { get; init; }
    /// <summary>The student said "I'm sure" before checking.</summary>
    public bool WasSure { get; init; }
}

/// <summary>An open mistake out of the notebook, to be asked again.</summary>
public sealed record MissedQuestion(Guid Id, string Subject, string Topic, string Question, string Expected, string? SourceLabel);

/// <summary>
/// Where answered questions go for the weak-topic map and the mistake notebook. The practice store
/// needs no more of them than this. Called from any thread, and must not throw: a full disk is no
/// reason to lose the quiz.
/// </summary>
public interface IPracticeInsights
{
    void Record(PracticeAttempt attempt);
    /// <summary>A mistake was answered correctly and leaves the notebook.</summary>
    void Resolve(Guid mistakeId);
}
