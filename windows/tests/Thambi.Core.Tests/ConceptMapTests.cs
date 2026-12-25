using Thambi.Core.Drawing;
using Thambi.Core.Study;

namespace Thambi.Core.Tests;

/// <summary>"Concept map" in Tests/study/main.swift, with the same table.</summary>
public class ConceptMapTests
{
    private const string Reply = """
        [DRAW]
        type: flow
        title: Cells
        box cell "Cell"
        box nucleus "Nucleus"
        arrow cell -> nucleus "has a"
        step
        box dna "DNA"
        arrow nucleus -> dna "holds"
        [/DRAW]
        """;

    private static string Boxes(int count, bool arrows = true) => string.Join('\n', Enumerable.Range(1, count)
        .Select(number => $"box b{number} \"Idea {number}\"" + (arrows && number > 1 ? $"\narrow b1 -> b{number} \"needs\"" : "")));

    [Fact]
    public void AMap_IsReadFromAReply_AndReadAgainFromWhatIsKept()
    {
        var drawing = ConceptMap.Read(Reply);
        Assert.NotNull(drawing);
        Assert.Equal((2, "Cells"), (drawing.StepCount, drawing.Title));
        Assert.NotNull(drawing.Source);
        Assert.DoesNotContain("[", drawing.Source);
        Assert.NotNull(ConceptMap.FromKept(drawing.Source));
    }

    [Fact]
    public void AMap_IsReadHoweverTheReplyIsWrapped()
    {
        Assert.NotNull(ConceptMap.Read("Here it is.\n" + Reply));
        Assert.NotNull(ConceptMap.Read("type: flow\n" + Boxes(3)));
        Assert.NotNull(ConceptMap.Read("[DRAW]\ntype: flow\n" + Boxes(20) + "\n[/DRAW]"));
    }

    public static TheoryData<string> NoMaps => new()
    {
        "I can't draw that.",
        "",
        "[DRAW]\ntype: flow\n" + Boxes(3, arrows: false) + "\n[/DRAW]",
        "[DRAW]\ntype: flow\nbox a \"Alone\"\n[/DRAW]",
        "[DRAW]\ntype: plot\nplot x from 0 to 1 \"x\"\n[/DRAW]",
        "[DRAW]\ntype: model\nmodel: heart\n[/DRAW]",
    };

    [Theory, MemberData(nameof(NoMaps))]
    public void AnythingElse_IsNoMap(string reply) => Assert.Null(ConceptMap.Read(reply));

    [Fact]
    public void AKeptMapThatHasGrownTooLong_IsNotRead()
    {
        Assert.NotNull(ConceptMap.FromKept("type: flow\n" + Boxes(3)));
        Assert.Null(ConceptMap.FromKept("type: flow\n" + Boxes(3) + new string(' ', ConceptMap.MaximumSourceCharacters)));
    }

    [Fact]
    public void TheFileOfASubject_IsTheSameOnTheMac_AndNeverAPath()
    {
        Assert.Equal("349096910d3c474b61ec0cc7.json", ConceptMap.FileName("Physics"));
        Assert.NotEqual(ConceptMap.FileName("a/b"), ConceptMap.FileName("../a/b"));
        Assert.DoesNotContain("/", ConceptMap.FileName("../a/b"));
    }

    [Fact]
    public void TheInstructions_AreTheMacs_WithTheDrawingLanguageAfterThem()
    {
        Assert.StartsWith("you draw a concept map", ConceptMap.SystemPrompt);
        Assert.Contains("\n\ndrawing:\n", ConceptMap.SystemPrompt);
        Assert.EndsWith(DrawingRules.PromptSection, ConceptMap.SystemPrompt);
        if (MacSource.LongText("ConceptMap.swift", "instructions") is { } text) Assert.Equal(text, ConceptMap.Instructions);
        if (MacSource.Read("ConceptMap.swift") is not { } source) return;
        Assert.Contains(MacSource.Quoted(ConceptMap.Unreadable), source);
        Assert.Contains("\"draw the concept map of \\(subject) from these passages.\"", source);
        Assert.Equal("draw the concept map of Physics from these passages.", ConceptMap.Prompt("Physics"));
    }
}
