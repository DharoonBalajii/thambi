using Thambi.Core.Drawing;
using Thambi.Core.Memory;
using Thambi.Core.Notes;
using Thambi.Core.Routing;
using Thambi.Core.Speech;

namespace Thambi.Core.Tests;

/// <summary>Ports of Tests/core/main.swift (memory, dictionary, notes, speech, routing).</summary>
public class MemoryTests
{
    [Fact]
    public void Gates_OnlyTheUsersWordsChangeMemory()
    {
        Assert.True(MemoryRules.UserAskedToRemember("remember that I'm in second year CSE"));
        Assert.False(MemoryRules.UserAskedToRemember("what is a memory leak"));
        Assert.True(MemoryRules.UserAskedToForget("forget that I like short answers"));
    }

    [Fact]
    public void Tags_AreExtractedAndRemoved()
    {
        var tags = MemoryRules.ExtractTags("sure. [REMEMBER: keep answers short] done [FORGET: old thing]");
        Assert.Equal(["keep answers short"], tags.Remember);
        Assert.Equal(["old thing"], tags.Forget);
        Assert.DoesNotContain("[", tags.Text);
    }

    [Theory]
    [InlineData("my password is hunter22")]
    [InlineData("my number is 98765 43210")]
    [InlineData("key sk-or-v1-abcdef123456")]
    public void Secrets_AreNeverSaved(string entry) => Assert.Null(MemoryRules.SanitizedEntry(entry));

    [Fact]
    public void Entries_AreDedupedCappedAndForgotten()
    {
        Assert.Equal("keep answers short", MemoryRules.SanitizedEntry("- keep answers short"));
        var file = MemoryRules.Adding(["keep answers short", "keep answers short", "I study DBMS"], "");
        Assert.Equal(["keep answers short", "I study DBMS"], MemoryRules.Entries(file));
        file = MemoryRules.Removing(["DBMS"], file);
        Assert.Equal(["keep answers short"], MemoryRules.Entries(file));
        Assert.Equal("", MemoryRules.PromptSection(""));
        var many = MemoryRules.Adding(Enumerable.Range(1, 40).Select(n => $"preference number {n} here"), "");
        Assert.Equal(MemoryRules.MaximumEntries, MemoryRules.Entries(many).Count);
        Assert.Empty(MemoryRules.Entries(MemoryRules.Removing(["all"], many)));
    }
}

public class DictionaryTests
{
    private const string File = "# header\nKerberos\ncare boss -> Kerberos\nIPsec\n";

    [Fact]
    public void Applying_FixesWholeWordsAndCapitals()
    {
        Assert.Contains("Kerberos", DictionaryRules.Parse(File).Terms);
        Assert.Equal("the Kerberos protocol and IPsec", DictionaryRules.Applying(File, "the care boss protocol and ipsec"));
        Assert.Equal("carebossing", DictionaryRules.Applying(File, "carebossing"));
    }

    [Fact]
    public void Corrections_NeedTheUsersWords()
    {
        var learned = DictionaryRules.Adding(["Diffie Hellman", "dif e -> Diffie"], "", allowCorrections: false);
        Assert.Empty(DictionaryRules.Parse(learned).Corrections);
        Assert.Equal(["Diffie Hellman"], DictionaryRules.Parse(learned).Terms);
        Assert.Null(DictionaryRules.SanitizedTerm("this is far too many words to be one term"));
        Assert.True(DictionaryRules.UserAskedToTeach("add kerberos to my dictionary"));
    }

    [Fact]
    public void Tags_AndKeyterms()
    {
        var tags = DictionaryRules.ExtractTags("got it. [LEARN: Kerberos]");
        Assert.Equal(["Kerberos"], tags.Learn);
        Assert.Equal("got it.", tags.Text);
        Assert.Equal(["Kerberos", "IPsec"], DictionaryRules.Keyterms(File));
    }
}

public class NotesTests
{
    [Theory]
    [InlineData("write down the key points", true)]
    [InlineData("what is write-ahead logging", false)]
    [InlineData("explain read/write locks", false)]
    [InlineData("what is a write back cache", false)]
    [InlineData("write a short note on deadlock", true)]
    [InlineData("make short notes on paging", true)]
    [InlineData("Write down the steps", true)]
    public void WriteGate(string transcript, bool expected) => Assert.Equal(expected, NotesRules.UserAskedToWrite(transcript));

    [Fact]
    public void Notes_AreExtractedCleanedAndNeverSpoken()
    {
        var (spoken, notes) = NotesRules.ExtractNotes("here you go [NOTES]\nSure, here are the key points:\n- one — two\n- three [POINT:1,2:x]\nHope this helps!\n[/NOTES]");
        Assert.Equal("here you go", spoken);
        Assert.Equal("- one, two\n- three", notes);
        Assert.True(NotesRules.UserAskedToDraft("draft a reply to this email"));
    }
}

public class SpeechTests
{
    [Fact]
    public void Acronyms_AreSpelled()
    {
        Assert.Contains("E S P", AcronymSpeller.SpelledOut("ESP and IKE use TCP"));
        Assert.Equal("Hello World", AcronymSpeller.SpelledOut("Hello World"));
        Assert.Equal("the T C P and P O P3 parts", AcronymSpeller.SpelledOut("the tcp and pop3 parts"));
        Assert.Equal("I P v6 and A C Ks", AcronymSpeller.SpelledOut("IPv6 and ACKs"));
        Assert.Equal("AND OR NOT", AcronymSpeller.SpelledOut("AND OR NOT"));
        Assert.Equal("on iOS", AcronymSpeller.SpelledOut("on iOS"));
    }

    [Fact]
    public void Sentences_SplitInLowercaseButNotOnDecimalsOrAbbreviations()
    {
        Assert.Equal(3, SentenceSplitter.Sentences("First one. Second one? Third!").Count);
        Assert.Single(SentenceSplitter.Sentences("Use e.g. this and Dr. Rao's 3.5 rule."));
        Assert.Equal(["the title.", "then the graph."], SentenceSplitter.Sentences("the title. then the graph."));
        Assert.Equal(["he said \"stop.\"", "ok."], SentenceSplitter.Sentences("he said \"stop.\" ok."));
    }

    [Fact]
    public void Chunks_CarryActionsAndGaps()
    {
        var fired = new List<string>();
        var chunks = SpeechChunker.MakeChunks([
            new SpokenSegment("", () => fired.Add("early")),
            new SpokenSegment("one sentence. two sentence.", () => fired.Add("a")),
            new SpokenSegment("three.", () => fired.Add("b")),
        ]);
        Assert.Equal(3, chunks.Count);
        chunks[0].OnStartedSpeaking!();
        Assert.Equal(["early", "a"], fired); // an empty segment's action rides on the next chunk
        Assert.Null(chunks[1].OnStartedSpeaking);
        Assert.Equal(SpeechChunker.GapAfterSentenceSeconds, chunks[0].GapAfterSeconds);
        Assert.Equal(0, chunks[^1].GapAfterSeconds);
    }

    [Fact]
    public void Chunks_SplitALongFirstSentenceAtAComma()
    {
        var sentence = "this slide is about how email travels between two people, and why the servers in the middle matter.";
        var chunks = SpeechChunker.MakeChunks([new SpokenSegment(sentence)]);
        Assert.Equal(2, chunks.Count);
        Assert.EndsWith(",", chunks[0].DisplayText);
        Assert.Equal(SpeechChunker.GapAfterPhraseSeconds, chunks[0].GapAfterSeconds);
    }
}

public class RoutingAndDrawingTests
{
    [Theory]
    [InlineData("what is this", ModelRouter.HaikuModelId)]
    [InlineData("solve this step by step", ModelRouter.SonnetModelId)]
    [InlineData("that's wrong, try again", ModelRouter.SonnetModelId)]
    [InlineData("how can i improve this", ModelRouter.HaikuModelId)] // "prove" inside "improve" does not count
    public void Auto_PicksTheModel(string transcript, string expected) =>
        Assert.Equal(expected, ModelRouter.ChooseModel(transcript, ModelRouter.AutoModeIdentifier).ModelId);

    [Fact]
    public void FixedChoice_IsRespected()
    {
        Assert.Equal(ModelRouter.SonnetModelId, ModelRouter.ChooseModel("anything", ModelRouter.SonnetModelId).ModelId);
        var longQuestion = string.Join(" ", Enumerable.Repeat("word", 41));
        Assert.Equal(ModelRouter.SonnetModelId, ModelRouter.ChooseModel(longQuestion, ModelRouter.AutoModeIdentifier).ModelId);
    }

    [Fact]
    public void Drawing_GateAndExtraction()
    {
        Assert.True(DrawingRules.UserAskedToDraw("draw the tcp handshake"));
        Assert.True(DrawingRules.UserAskedToDraw("show me a human heart"));
        Assert.False(DrawingRules.UserAskedToDraw("what does this slide say"));
        var (spoken, source) = DrawingRules.ExtractDrawing("here it is. [DRAW]\ntype: flow\n[/DRAW] enjoy");
        Assert.Equal("here it is. enjoy", spoken);
        Assert.Equal("type: flow", source);
        Assert.Equal("solar-system", DrawingRules.ModelNamed("show me the planets"));
        Assert.Equal("mitochondria", DrawingRules.MatchedPart("the Mitochondrion", DrawingRules.ModelEntryFor("cell")!));
    }
}
