using Thambi.Core.Library;

namespace Thambi.Core.Tests;

public class PassageFinderTests
{
    // The same page and passages as in Tests/study/main.swift ("Passage on its page").
    private const string Page = "Unit 3\nTransactions\n\nA transaction is a unit\nof work that is atomic, consistent,\n  isolated and durable. Logs make recovery possible.";
    private const string Passage = "A transaction is a unit of work that is atomic, consistent, isolated and durable.";

    private static string? Found(string passage, string text) =>
        PassageFinder.Find(passage, text) is { } found ? text.Substring(found.Start, found.Length) : null;

    [Fact]
    public void Passage_IsFoundAcrossLineBreaks()
    {
        var found = Found(Passage, Page)!;
        Assert.StartsWith("A transaction", found);
        Assert.EndsWith("durable.", found);
        Assert.Equal(found, Found(Passage.ToUpperInvariant(), Page));
        // Passages overlap a little, so the start can be from somewhere else.
        Assert.Equal(found, Found("Earlier text joined on. " + Passage, Page));
    }

    [Theory]
    [InlineData("short", Page)]
    [InlineData(Passage, "")]
    [InlineData("", Page)]
    [InlineData("Kirchhoff current law says the currents into a node add to zero.", Page)]
    [InlineData("The transaction of a unit that is not on this page, isolated from it.", Page)]
    [InlineData("... --- ... --- ... --- ...", "... --- ... --- ... --- ...")]
    public void WhatIsNotThere_IsNotMarked(string passage, string text) => Assert.Null(PassageFinder.Find(passage, text));

    [Theory]
    [InlineData("The electromagnetic field carries energy.", "The electro-\nmagnetic field carries energy.")]
    [InlineData("The first definition of efficiency", "The \uFB01rst de\uFB01nition of e\uFB03ciency")]
    [InlineData("Normal  forms remove redundancy", "N o r m a l forms remove redundancy")]
    [InlineData("The caf\u00E9 problem in queueing", "The cafe\u0301 problem in queueing")]
    [InlineData("பக்கம் நினைவகத்தில் இல்லை என்றால்", "முன்: பக்கம் நினைவகத்தில்\nஇல்லை என்றால் பிழை")]
    public void HyphensLigaturesAndSpacing_DoNotMatter(string passage, string text) => Assert.NotNull(PassageFinder.Find(passage, text));

    [Fact]
    public void AStretch_IsMarkedInWholeWords()
    {
        const string text = "Before. Round robin gives each process a time slice and then moves on to the next one. After.";
        // Read from a picture, with mistakes at both ends.
        Assert.Equal("robin gives each process a time slice and then moves on to the",
            Found("Rouml robin gives each process a time slice and then moves on to the nxt onc", text));
        // A few words in common are an accident.
        Assert.Null(Found("A passage about something else in which each process a time is named", text));
    }

    /// <summary>Words of ten units a letter, twelve high, on lines fifteen apart, counted from the bottom as PDFs do.</summary>
    private static List<PageWord> Lines(params string[] lines) => lines.SelectMany((line, row) =>
    {
        var x = 0.0;
        return line.Split(' ').Select(word =>
        {
            var left = x;
            x += word.Length * 10 + 5;
            return new PageWord(word, left, 700 - row * 15, left + word.Length * 10, 688 - row * 15);
        }).ToList();
    }).ToList();

    [Fact]
    public void Boxes_OneForEachLine()
    {
        var words = Lines("Unit 3 Transactions", "Then: A transaction is a unit", "of work that is atomic, consistent,", "isolated and durable. Logs");
        var boxes = PassageFinder.Boxes(Passage, words);
        Assert.Equal(3, boxes.Count);
        Assert.Equal(new PageBox(55, 685, 265, 673), boxes[0]);
        Assert.Equal(0, boxes[1].Left);
        Assert.Equal(words.First(w => w.Text == "durable.").Right, boxes[2].Right);
        Assert.Empty(PassageFinder.Boxes("Kirchhoff current law says the currents into a node add to zero.", words));
        Assert.Empty(PassageFinder.Boxes(Passage, []));
    }

    [Fact]
    public void Boxes_DoNotBridgeTwoColumns()
    {
        PageWord[] words =
        [
            new("semaphores", 0, 100, 100, 90), new("count", 105, 100, 150, 90),
            new("resources", 300, 100, 390, 90),
        ];
        Assert.Equal([new PageBox(0, 100, 150, 90), new PageBox(300, 100, 390, 90)], PassageFinder.Boxes("semaphores count resources", words));
        // The other way up, as a screen counts.
        PageWord[] fromTheTop = [new("semaphores", 0, 90, 100, 100), new("count", 105, 91, 150, 101)];
        Assert.Equal([new PageBox(0, 90, 150, 101)], PassageFinder.Boxes("semaphores count", fromTheTop));
    }

    [Fact]
    public void Paragraphs_CarryTheMark()
    {
        var shown = PassageFinder.Paragraphs(Page.Replace("\n", "\r\n"), Passage);
        Assert.Equal(["Unit 3", "Transactions", "A transaction is a unit", "of work that is atomic, consistent,", "  isolated and durable. Logs make recovery possible."], shown.Select(p => p.Text));
        Assert.Equal([0, 0, 23, 35, 23], shown.Select(p => p.MarkLength));
        Assert.Equal("  isolated and durable.", shown[4].Text.Substring(shown[4].MarkStart, shown[4].MarkLength));
        Assert.All(PassageFinder.Paragraphs(Page, "short"), p => Assert.Equal(0, p.MarkLength));
        Assert.Empty(PassageFinder.Paragraphs(" \n ", Passage));
    }

    [Fact]
    public void AVeryLongText_IsShownAroundThePassage()
    {
        var before = string.Concat(Enumerable.Repeat("Another line of the book.\n", 2_000));
        var shown = PassageFinder.Paragraphs(before + Passage + "\n" + before, Passage, maximumCharacters: 4_000);
        Assert.InRange(shown.Sum(p => p.Text.Length), 3_000, 4_000);
        Assert.Equal(Passage, Assert.Single(shown, p => p.MarkLength > 0).Text);
        Assert.Equal("Another line of the book.", shown[0].Text);
    }
}
