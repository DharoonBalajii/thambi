using Thambi.Core.Library;
using Thambi.Core.Practice;

namespace Thambi.Services.Practice;

/// <summary>
/// The student explains a topic in their own words and sees what they left out. Never changed in
/// place: the store puts a new one there, so a page can read it while an answer comes in.
/// </summary>
public sealed record TeachBackSession(string Topic, string? Subject)
{
    /// <summary>Tells this session from a later one about the same topic.</summary>
    internal Guid Id { get; } = Guid.NewGuid();

    public string Explanation { get; init; } = "";
    /// <summary>Null until the explanation was compared.</summary>
    public TeachBackRules.Review? Review { get; init; }
    /// <summary>The passages it was compared with, best first.</summary>
    public IReadOnlyList<StudySource> Sources { get; init; } = [];
    /// <summary>By the place of the question in <see cref="TeachBackRules.Review.FollowUps"/>.</summary>
    public IReadOnlyDictionary<int, string> FollowUpAnswers { get; init; } = new Dictionary<int, string>();
    public IReadOnlyDictionary<int, AnswerVerdict> FollowUpMarks { get; init; } = new Dictionary<int, AnswerVerdict>();
    public double CostRupees { get; init; }
}
