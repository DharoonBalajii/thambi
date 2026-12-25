using Thambi.Core.Study;

namespace Thambi.Core.Tests;

/// <summary>"Revision" in Tests/study/main.swift, with the same table.</summary>
public class StudyRevisionTests
{
    private const string ThreeParts = "Osmosis is water moving through a membrane. It needs no energy.\n\nDiffusion is particles spreading out.\n\nWhy do cells swell? What stops it?";

    [Theory]
    [InlineData(ThreeParts, ThreeParts)]
    [InlineData("# Osmosis\n\n**Osmosis** is water moving.\n- It needs no energy.", "Osmosis is water moving.\n\nIt needs no energy.")]
    [InlineData("One is first. Two is second.\n\nThree is third. And then the fo", "One is first. Two is second.\n\nThree is third.")]
    [InlineData("One is first.\n\nTwo is second.\n\nand the", "One is first.\n\nTwo is second.")]
    [InlineData("A is a. B is b. C is c. D is d.", "A is a. B is b. C is c.\n\nD is d.")]
    [InlineData("", null)]
    [InlineData("   \n", null)]
    [InlineData("Only one sentence.", null)]
    [InlineData("no end of a sentence anywhere", null)]
    [InlineData("# Heading", null)]
    public void AReply_BecomesPartsToListenTo_OrNothing(string reply, string? script) => Assert.Equal(script, StudyRevision.Script(reply));

    [Fact]
    public void TheTitleOfANote_IsTheHeadingItBeginsWith()
    {
        Assert.Equal("Revision: Unit 1", StudyRevision.TitleOf("# Revision: Unit 1\n\nText."));
        Assert.Null(StudyRevision.TitleOf("Text."));
        Assert.Null(StudyRevision.TitleOf(""));
        Assert.Equal("Revision: Unit 1", StudyRevision.NoteTitle("Unit 1"));
    }

    [Fact]
    public void EverythingInANote_CanBeRead()
    {
        var parts = StudyRevision.Parts("# Title\n\nOne   here. Two\nthere.\n\n## Next\n\n$$\\frac{a}{b}$$\n\n---\n\n| x | y |\n|---|---|\n| 1 | |\n");
        Assert.Equal(["One here. Two there.", "Next", "a/b", "x, y. 1"], parts.Select(part => part.Text));
        Assert.Equal(["One here.", "Two there."], parts[0].Sentences);
    }

    private static RevisionReading Reading() => RevisionReading.Of(StudyRevision.Parts(ThreeParts))!;

    private static (int Part, int Sentence, bool IsPaused) PlaceOf(RevisionReading reading) => (reading.Part, reading.Sentence, reading.IsPaused);

    [Fact]
    public void AReading_BeginsAtTheStart()
    {
        Assert.Null(RevisionReading.Of([]));
        var reading = Reading();
        Assert.Equal("Part 1 of 3", reading.Label);
        Assert.Equal(5, reading.Left.Count);
        Assert.False(reading.IsAtLastPart);
        Assert.Equal((0, 0, false), PlaceOf(reading));
    }

    [Fact]
    public void AfterAPause_ItGoesOnWithTheSentenceItWasIn()
    {
        var paused = Reading().Reached(0, 1).Pause();
        Assert.True(paused.IsPaused);
        Assert.Equal(["It needs no energy.", "Diffusion is particles spreading out.", "Why do cells swell?", "What stops it?"], paused.Left.Select(place => place.Text));
        Assert.Equal((1, 0, true), PlaceOf(paused.Next()));
        Assert.Equal((0, 1, false), PlaceOf(paused.GoOn()));
    }

    [Fact]
    public void Skipping_GoesToTheStartOfAPart_AndNeverPastTheEnds()
    {
        var second = Reading().Next();
        Assert.Equal("Part 2 of 3", second.Label);
        Assert.Equal((0, 0, false), PlaceOf(second.Back()));
        Assert.Equal((0, 0, false), PlaceOf(Reading().Reached(0, 1).Back()));
        var last = second.Next().Reached(2, 1);
        Assert.True(last.IsAtLastPart);
        Assert.Equal((2, 1, false), PlaceOf(last.Next()));
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(1, 9)]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    public void APlaceThatDoesNotExist_IsIgnored(int part, int sentence) =>
        Assert.Equal((2, 1, false), PlaceOf(Reading().Reached(2, 1).Reached(part, sentence)));

    // ---- Which note is the revision of which file ----

    private static readonly Guid FileA = Guid.NewGuid(), FileB = Guid.NewGuid(), NoteA = Guid.NewGuid(), NoteB = Guid.NewGuid();

    private static SavedRevision Saved(Guid material, Guid note, string file) => new(material, note, file, 12, 30, 9_000, DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData(12, 30, 9_000, true)]
    [InlineData(13, 30, 9_000, false)]
    [InlineData(12, 31, 9_000, false)]
    [InlineData(12, 30, 9_001, false)]
    public void ARevision_IsCurrentWhileTheFileIsAsItWas(int pages, int passages, int characters, bool isCurrent) =>
        Assert.Equal(isCurrent, Saved(FileA, NoteA, "a.md").IsCurrent(pages, passages, characters));

    [Fact]
    public void AFileHasOneRevision_AndANoteBelongsToOneFile()
    {
        var first = Saved(FileA, NoteA, "Revision- Unit 1.md");
        var again = Saved(FileA, NoteB, "Revision- Unit 1 2.md");
        Assert.Equal([again], SavedRevision.Adding([first], again, new HashSet<Guid> { NoteA, NoteB }));

        // The name of a deleted note belongs to the new one; a note that was only renamed keeps its revision.
        var sameName = Saved(FileB, NoteB, "Revision- Unit 1.md");
        Assert.Equal([sameName], SavedRevision.Adding([first], sameName, new HashSet<Guid> { NoteB }));
        Assert.Equal([first, sameName], SavedRevision.Adding([first], sameName, new HashSet<Guid> { NoteA, NoteB }));
    }

    [Fact]
    public void TheInstructions_AreTheMacs()
    {
        if (MacSource.LongText("StudyRevision.swift", "instructions") is { } text) Assert.Equal(text, StudyRevision.Instructions);
        if (MacSource.Read("StudyRevision.swift") is { } source) Assert.Contains(MacSource.Quoted(StudyRevision.Unreadable), source);
        Assert.Equal("write the spoken revision of \"Unit 1\" from these passages.", StudyRevision.Prompt("Unit 1"));
    }
}
