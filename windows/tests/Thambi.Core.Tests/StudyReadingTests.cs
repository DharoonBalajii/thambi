using Thambi.Core.Practice;
using Thambi.Core.Study;

namespace Thambi.Core.Tests;

/// <summary>The "Reading pages with AI" part of Tests/study/main.swift.</summary>
public class StudyPageReadingTests
{
    private static string Repeated(string text) => string.Concat(Enumerable.Repeat(text, 5));

    [Theory]
    [InlineData("NOTHING.")]
    [InlineData("nothing")]
    [InlineData("  ")]
    [InlineData("```\n```")]
    public void NothingReadable(string reply) => Assert.Null(StudyPageReading.TextFromReply(reply));

    [Theory]
    [InlineData("```\n# இயக்க முறைமை\nசெயல்முறை\n```", "# இயக்க முறைமை\nசெயல்முறை")]
    [InlineData("```markdown\r\nசெயல்முறை\r\n```", "செயல்முறை")]
    [InlineData("செயல்முறை என்பது\n\nENGLISH: process, scheduling", "செயல்முறை என்பது\n(process, scheduling)")]
    [InlineData("செயல்முறை\nENGLISH:", "செயல்முறை")]
    [InlineData("plain english page", "plain english page")]
    public void TheTextOfAReply(string reply, string expected) => Assert.Equal(expected, StudyPageReading.TextFromReply(reply));

    [Fact]
    public void CostIsSaidBeforehand() => Assert.InRange(StudyPageReading.EstimatedRupees(10), 0.3, 1.5);

    [Fact]
    public void OldTamilFontsAreSpottedAndRealTextIsNot()
    {
        Assert.False(StudyPageReading.LooksGarbled(Repeated("A process is a program being run by the operating system today ")));
        Assert.True(StudyPageReading.LooksGarbled(Repeated("jkpo; ehL; kf;fs; ,e;jpa m[r; jpl;lk; nghJ kw;Wk; gw;wp njhlh; ")));
        Assert.False(StudyPageReading.LooksGarbled(Repeated("செயல்முறை என்பது இயங்கும் நிரல் ஆகும் இயக்க முறைமை அதை நிர்வகிக்கிறது ")));
        Assert.False(StudyPageReading.LooksGarbled(Repeated("def merge(a, b): return sorted(a + b) # O(n log n) for xs in list ")));
        Assert.False(StudyPageReading.LooksGarbled(""));
    }

    [Fact]
    public void ALongScanIsReadInParts()
    {
        Assert.Equal([3, 4], StudyPageReading.StillToRead([1, 2, 3, 4], [1, 2]));
        // All read once already: the student wants them read again.
        Assert.Equal([1, 2], StudyPageReading.StillToRead([1, 2], [1, 2, 3]));
        Assert.Empty(StudyPageReading.StillToRead([], [1]));
        Assert.True(StudyPageReading.IsPictureOfPage(" 12 \n") && !StudyPageReading.IsPictureOfPage("A page with a sentence of its own."));
    }

    [Fact]
    public void PromptsAreTheMacsOwn()
    {
        Assert.Equal("page 3 of \"Notes\"", StudyPageReading.Prompt(3, "Notes"));
        if (MacSource.LongText("StudyPageReading.swift", "systemPrompt") is { } prompt) Assert.Equal(prompt, StudyPageReading.SystemPrompt);
    }
}

/// <summary>The "Lecture to notes" part of Tests/study/main.swift.</summary>
public class LectureTextTests
{
    private static double CutAt(LectureChunker chunker, Func<int, double> level)
    {
        for (var step = 1; step <= 700; step++)
            if (chunker.Add(0.1, level(step))) return step / 10.0;
        return 0;
    }

    [Fact]
    public void APieceEndsAtAPauseOrAtTheLimit()
    {
        Assert.Equal(45, CutAt(new LectureChunker(), step => step == 450 ? 0.001 : 0.1));
        // A pause before forty seconds is not where a piece ends.
        var chunker = new LectureChunker();
        Assert.InRange(CutAt(chunker, step => step == 200 ? 0.001 : 0.1), 57.8, 58.2);
        chunker.StartNextPiece();
        Assert.False(chunker.Add(1, 0.001));
        Assert.Equal(1, chunker.Seconds);
    }

    [Fact]
    public void ARecogniserThatStartedOverIsNoticed()
    {
        Assert.True(LectureText.StartedOver("today we will look at deadlock and its four conditions", "mutual exclusion"));
        Assert.False(LectureText.StartedOver("today we will look at deadlock", "today we will look at deadlock and"));
        Assert.False(LectureText.StartedOver("today", "so"));
        Assert.False(LectureText.StartedOver("today we will look at deadlock now", "today we"));
        Assert.Equal("a b", LectureText.Joined(" a", "b\n"));
        Assert.Equal("b", LectureText.Joined("", "b"));
    }

    [Theory]
    [InlineData(65, "1:05")]
    [InlineData(3_750, "1:02:30")]
    [InlineData(-4, "0:00")]
    [InlineData(double.NaN, "0:00")]
    public void TheClock(double seconds, string expected) => Assert.Equal(expected, LectureText.Clock(seconds));

    [Fact]
    public void ALongLectureIsCutBetweenPieces()
    {
        var words = string.Concat(Enumerable.Repeat("word ", 200));
        var lecture = Enumerable.Range(0, 60).Select(i => new LectureSegment(i * 50, words)).ToArray();
        var parts = LectureText.Parts(lecture);
        Assert.Equal(2, parts.Count);
        Assert.All(parts, part => Assert.True(part.Length <= 41_000));
        Assert.StartsWith("[", parts[1]);
        // Nothing is lost at the cut.
        Assert.Equal(LectureText.Transcript(lecture), string.Join("\n\n", parts));
        Assert.Equal(12_000, LectureText.WordCount(lecture));
        Assert.InRange(LectureText.EstimatedRupees(lecture), 0.2, 1);
        Assert.Empty(LectureText.Parts([]));
    }

    [Fact]
    public void TheNoteAlwaysHoldsTheTranscript()
    {
        LectureSegment[] segments = [new(0, "hello")];
        Assert.Equal("# OS 4\n\n## Deadlock (0:00)\n\n## Transcript\n\n[0:00] hello\n", LectureText.Document("OS 4", "## Deadlock (0:00)", segments));
        Assert.Equal("# OS 4\n\n## Transcript\n\n[0:00] hello\n", LectureText.Document("OS 4", null, segments));
    }

    [Fact]
    public void PromptsAreTheMacsOwn()
    {
        Assert.Equal("lecture: OS\nwrite the notes.", LectureText.NotesPrompt("OS", 1, 1));
        Assert.Equal("lecture: OS\nthis is part 2 of 3.\nwrite the notes.", LectureText.NotesPrompt("OS", 2, 3));
        if (MacSource.LongText("LectureText.swift", "notesSystemPrompt") is { } prompt) Assert.Equal(prompt, LectureText.NotesSystemPrompt);
    }
}

/// <summary>The "Teach-back" part of Tests/study/main.swift.</summary>
public class TeachBackRulesTests
{
    [Fact]
    public void PointsAndFollowUpsAreRead()
    {
        const string reply = "RIGHT: You said a deadlock is a set of processes waiting on each other.\n"
            + "- **MISSING:** Hold and wait, one of the four\nconditions.\nWRONG: none\n"
            + "ASK: Why does ordering resources help? || It breaks circular wait.\nASK: broken question\n"
            + "ASK: What if one process releases? || The cycle breaks.\nASK: third? || ignored";
        var review = TeachBackRules.Parse(reply);
        Assert.NotNull(review);
        Assert.Single(review.GotRight);
        Assert.Equal(["Hold and wait, one of the four conditions."], review.Missing);
        Assert.Empty(review.Wrong);
        Assert.Equal(["It breaks circular wait.", "The cycle breaks."], review.FollowUps.Select(followUp => followUp.Answer));
        Assert.Equal(AnswerVerdict.Partly, review.Verdict);
        // The same reply with Windows line ends.
        Assert.Equal(review.Missing, TeachBackRules.Parse(reply.Replace("\n", "\r\n"))?.Missing);
    }

    [Fact]
    public void AReplyWithoutPointsIsUnreadable()
    {
        Assert.Null(TeachBackRules.Parse("I think it is fine."));
        Assert.Null(TeachBackRules.Parse(""));
        Assert.Null(TeachBackRules.Parse("RIGHT: none\nWRONG: n/a"));
    }

    [Fact]
    public void TheVerdictFollowsThePoints()
    {
        static TeachBackRules.Review Review(int right, int missing, int wrong) =>
            new(Enumerable.Repeat("a", right).ToArray(), Enumerable.Repeat("a", missing).ToArray(), Enumerable.Repeat("a", wrong).ToArray(), []);
        Assert.Equal(AnswerVerdict.Correct, Review(1, 0, 0).Verdict);
        Assert.Equal(AnswerVerdict.Wrong, Review(0, 0, 1).Verdict);
        Assert.Equal(AnswerVerdict.Wrong, Review(1, 0, 2).Verdict);
        Assert.Equal(AnswerVerdict.Partly, Review(2, 1, 1).Verdict);
    }

    [Fact]
    public void AnExplanationIsChecked()
    {
        Assert.True(TeachBackRules.Prompt("t", new string('x', 9_000)).Length < 4_200);
        Assert.Equal("Name the topic first.", TeachBackRules.Problem(" ", "A long enough explanation of it."));
        Assert.NotNull(TeachBackRules.Problem("deadlock", "too short"));
        Assert.Null(TeachBackRules.Problem("deadlock", "Processes wait on each other in a circle."));
    }

    [Fact]
    public void ThePromptIsTheMacsOwn()
    {
        if (MacSource.LongText("StudyInsights.swift", "systemPrompt") is { } prompt) Assert.Equal(prompt, TeachBackRules.SystemPrompt);
        if (MacSource.Read("StudyLanguage.swift") is { } swift) Assert.Contains(MacSource.Quoted(AnswerLanguage.SameAsQuestion), swift);
    }
}
