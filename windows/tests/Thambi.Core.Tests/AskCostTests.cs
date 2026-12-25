using System.Text.Json;
using System.Text.Json.Nodes;
using Thambi.Core.Ai;
using Thambi.Core.Ask;
using Thambi.Core.Library;
using Thambi.Core.Memory;
using Thambi.Core.Study;

namespace Thambi.Core.Tests;

/// <summary>
/// The rules for what goes along with a question (AskCost.cs, AnswerOpening.cs, AnthropicRequest.cs),
/// held to the tables in Tests/fixtures/ask-cost.json. The Mac's tests (Tests/core/ask.swift) read the
/// same file, so the two apps can't drift apart.
/// </summary>
public class AskCostTests
{
    private static readonly JsonElement Tables = Fixture.Json("ask-cost.json");

    /// <summary>One table of the shared file. An empty or missing one fails: it would prove nothing.</summary>
    private static JsonElement[] Examples(string table)
    {
        var examples = Tables.GetProperty(table).EnumerateArray().ToArray();
        Assert.NotEmpty(examples);
        return examples;
    }

    private static string Text(JsonElement example, string name) => example.GetProperty(name).GetString()!;
    private static string[] Texts(JsonElement example, string name) => example.GetProperty(name).EnumerateArray().Select(text => text.GetString()!).ToArray();
    private static int Count(JsonElement example, string name) => example.GetProperty(name).GetInt32();
    private static int[] Counts(JsonElement example, string name) => example.GetProperty(name).EnumerateArray().Select(number => number.GetInt32()).ToArray();
    /// <summary>Left out means no.</summary>
    private static bool Flag(JsonElement example, string name) => example.TryGetProperty(name, out var value) && value.GetBoolean();

    // ---------------------------------------------------------------- the request

    private static HashSet<CacheMarks.Place> Places(IEnumerable<string> names) => names.Select(name => Enum.Parse<CacheMarks.Place>(name, ignoreCase: true)).ToHashSet();

    [Fact]
    public void AtMostFourMarks_AndNoneIsLostForNothing()
    {
        foreach (var example in Examples("cacheMarks"))
        {
            var kept = CacheMarks.Kept(Places(Texts(example, "wanted")));
            Assert.True(kept.SetEquals(Places(Texts(example, "kept"))), $"marks kept of {string.Join(", ", Texts(example, "wanted"))}");
        }
        // Every combination, not only the usual ones.
        var places = Enum.GetValues<CacheMarks.Place>();
        for (var bits = 0; bits < 1 << places.Length; bits++)
        {
            var wanted = places.Where((_, i) => (bits & (1 << i)) != 0).ToHashSet();
            var kept = CacheMarks.Kept(wanted);
            Assert.Equal(Math.Min(wanted.Count, CacheMarks.Most), kept.Count);
            Assert.True(kept.IsSubsetOf(wanted));
        }
    }

    /// <summary>"5m", "1h", or null for a block that is not kept.</summary>
    private static string? KeptFor(JsonNode? block) =>
        block?["cache_control"] is not { } mark ? null : mark["ttl"]?.GetValue<string>() ?? "5m";

    [Fact]
    public void Blocks_StandInTheirOrder_AndCarryTheirMarks()
    {
        foreach (var example in Examples("requestBlocks"))
        {
            var has = Texts(example, "has");
            string? Part(string name) => has.Contains(name) ? "text of " + name : null;
            var body = AnthropicRequest.Build(new AnswerRequest
            {
                Model = AnthropicRequest.DefaultModel,
                SystemPrompt = Part("common") ?? "",
                PersonalInstructions = Part("personal"),
                SubjectMemoryText = Part("subject"),
                DocumentText = Part("document"),
                ExtraInstructions = Part("extra"),
                PassagesText = Part("passages"),
                History = has.Contains("history") ? [new ConversationTurn("one", "first"), new ConversationTurn("two", "second")] : [],
                MarksEndOfHistory = true,
                UserPrompt = "three",
            });
            var system = body["system"]!.AsArray();
            Assert.Equal(Texts(example, "blocks"), system.Select(block =>
                block!["text"]!.GetValue<string>().Replace("text of ", "", StringComparison.Ordinal) + (KeptFor(block) is { } kept ? " " + kept : "")).ToArray());

            var answers = body["messages"]!.AsArray().Where(message => message!["role"]!.GetValue<string>() == "assistant").ToArray();
            var end = answers.Length == 0 ? "none" : answers[^1]!["content"] is JsonArray parts ? KeptFor(parts[0]) ?? "plain" : "plain";
            Assert.Equal(Text(example, "history"), end);
            Assert.All(answers.SkipLast(1), answer => Assert.True(answer!["content"] is JsonValue)); // only the last one can carry a mark

            var marks = system.Select(KeptFor).Append(end is "none" or "plain" ? null : end).OfType<string>().ToArray();
            Assert.True(marks.Length <= CacheMarks.Most);
            Assert.Equal(marks.Order(StringComparer.Ordinal), marks); // the hours before the minutes
        }
    }

    [Fact]
    public void TwoStudents_ShareTheFirstBlock()
    {
        JsonArray Blocks(string told) => AnthropicRequest.Build(new AnswerRequest
        {
            Model = AnthropicRequest.DefaultModel,
            SystemPrompt = "the same for everyone",
            PersonalInstructions = MemoryRules.PromptSection(MemoryRules.Adding([told], "")),
            UserPrompt = "hello",
        })["system"]!.AsArray();
        var one = Blocks("keep answers short");
        var other = Blocks("I study DBMS");
        Assert.Equal(one[0]!.ToJsonString(), other[0]!.ToJsonString());
        Assert.NotEqual(one[1]!.ToJsonString(), other[1]!.ToJsonString());
        Assert.DoesNotContain("short", one[0]!.ToJsonString());
    }

    [Fact]
    public void AnExchangeWithNothingInIt_IsLeftOut()
    {
        // The AI service refuses an empty text, and would refuse every question after it too.
        var body = AnthropicRequest.Build(new AnswerRequest
        {
            Model = AnthropicRequest.DefaultModel,
            SystemPrompt = "rules",
            History = [new ConversationTurn("one", "first"), new ConversationTurn("two", " \n"), new ConversationTurn("", "third")],
            MarksEndOfHistory = true,
            Images = [new LabeledImage([0x89, 0x50, 0x4E, 0x47, 1], "a pasted picture"), new LabeledImage([0xFF, 0xD8, 0xFF], "a screen")],
            UserPrompt = "what is \"this\" <b> தமிழ் 🙂",
        });
        var messages = body["messages"]!.AsArray();
        Assert.Equal(["user", "assistant", "user"], messages.Select(message => message!["role"]!.GetValue<string>()));
        Assert.Equal("5m", KeptFor(messages[1]!["content"]![0])); // the mark sits on the last one that is sent
        var content = messages[2]!["content"]!.AsArray();
        Assert.Equal(["image", "text", "image", "text", "text"], content.Select(part => part!["type"]!.GetValue<string>()));
        Assert.Equal("image/png", content[0]!["source"]!["media_type"]!.GetValue<string>());
        Assert.Equal("iVBORwE=", content[0]!["source"]!["data"]!.GetValue<string>());
        Assert.Equal("what is \"this\" <b> தமிழ் 🙂", content[4]!["text"]!.GetValue<string>());
    }

    // ---------------------------------------------------------------- the conversation

    [Fact]
    public void OldExchanges_AreDroppedFourAtOnce()
    {
        foreach (var example in Examples("historyWindow")) Assert.Equal(Count(example, "drop"), HistoryWindow.Trimmed(Count(example, "count")));
        // The start of the conversation stays the same for four questions in a row.
        var kept = Enumerable.Range(0, 10).ToList();
        var starts = new List<int>();
        for (var next = 10; next < 22; next++)
        {
            kept.Add(next);
            kept.RemoveRange(0, HistoryWindow.Trimmed(kept.Count));
            starts.Add(kept[0]);
            Assert.True(kept.Count <= HistoryWindow.Most);
        }
        Assert.Equal([4, 4, 4, 4, 8, 8, 8, 8, 12, 12, 12, 12], starts);
    }

    [Fact]
    public void WhatGoesAlong_DependsOnThePauseAndTheQuestion()
    {
        foreach (var example in Examples("historyPlan"))
        {
            var exchanges = example.GetProperty("exchanges").EnumerateArray()
                .Select(exchange => new HistoryPlan.Exchange(Text(exchange, "question"), Text(exchange, "answer"), exchange.GetProperty("age").GetDouble())).ToArray();
            var plan = HistoryPlan.For(Text(example, "question"), exchanges, Flag(example, "sendsPassages"));
            var expected = new HistoryPlan(Count(example, "send"), Count(example, "forget"), Flag(example, "marksTheEnd"), Flag(example, "keepsTheEnd"));
            Assert.True(expected == plan, $"{Text(example, "why")}: {plan}");
            Assert.True(plan.Send + plan.Forget <= exchanges.Length, Text(example, "why"));
        }
    }

    [Fact]
    public void GoOn_IsUnderstood()
    {
        foreach (var example in Examples("goOn")) Assert.True(Flag(example, "is") == GoOn.IsAsked(Text(example, "question")), Text(example, "question"));
        foreach (var example in Examples("goOnSearch")) Assert.Equal(Text(example, "search"), GoOn.SearchQuestion(Text(example, "question"), Texts(example, "earlier")));
        // What the button and the voice offer is understood when the student says it.
        Assert.True(GoOn.IsAsked(GoOn.Question));
        Assert.True(GoOn.IsAsked(CutOffAnswer.ButtonTitle));
        Assert.Contains($"say {GoOn.Question} ", CutOffAnswer.SpokenNote);
    }

    [Fact]
    public void ALongAnswer_GoesAlongWithItsBeginningOrItsEnd()
    {
        var answer = string.Concat(Enumerable.Range(0, 2_000).Select(i => i % 10)) + "the middle" + string.Concat(Enumerable.Range(0, 2_000).Select(i => i % 7)) + "the end";
        Assert.Equal("short", HistoryPlan.Shortened("short", keepsTheEnd: true));
        Assert.Equal("short", HistoryPlan.Shortened("short", keepsTheEnd: false));
        Assert.Equal(answer[..600] + " ... (shortened)", HistoryPlan.Shortened(answer, keepsTheEnd: false));
        Assert.Equal("(shortened) ... " + answer[^3_000..], HistoryPlan.Shortened(answer, keepsTheEnd: true));
        Assert.Equal(answer[..3_000], HistoryPlan.Shortened(answer[..3_000], keepsTheEnd: true));
        // Cut between letters as a reader sees them, never between a letter and its vowel sign.
        Assert.Equal(string.Concat(Enumerable.Repeat("கி", 600)) + " ... (shortened)", HistoryPlan.Shortened(string.Concat(Enumerable.Repeat("கி", 700)), keepsTheEnd: false));
        Assert.Equal("(shortened) ... " + string.Concat(Enumerable.Repeat("கி", 3_000)), HistoryPlan.Shortened(string.Concat(Enumerable.Repeat("கி", 3_100)), keepsTheEnd: true));
    }

    // ---------------------------------------------------------------- the screens

    private static ScreenChoice.Screen[] Screens(JsonElement example) =>
        example.GetProperty("screens").EnumerateArray().Select(screen => new ScreenChoice.Screen(Flag(screen, "pointer"), Flag(screen, "front"), Flag(screen, "drawn"))).ToArray();

    [Fact]
    public void OnlyTheScreensThatMatter_AreChosen()
    {
        foreach (var example in Examples("screenChoice"))
        {
            var choice = ScreenChoice.Choose(Text(example, "question"), Screens(example));
            Assert.True(Counts(example, "indexes").SequenceEqual(choice.Indexes) && Flag(example, "leavesSomeOut") == choice.LeavesSomeOut,
                $"{Text(example, "why")}: {string.Join(", ", choice.Indexes)}, {choice.LeavesSomeOut}");
        }
        foreach (var name in ScreenChoice.NamesOtherScreens)
            Assert.Equal([0, 1], ScreenChoice.Choose($"what is on the {name} now", [new ScreenChoice.Screen(HasPointer: true), new ScreenChoice.Screen()]).Indexes);
        foreach (var example in Examples("secondLook"))
            Assert.Equal(Counts(example, "indexes"), ScreenChoice.ForSecondLook(Screens(example), Counts(example, "shown"), Count(example, "allowed")));
        foreach (var example in Examples("screenLabels"))
            Assert.Equal(Text(example, "label"), ScreenChoice.Label(Count(example, "position"), Count(example, "count"), Flag(example, "pointer")));
    }

    [Fact]
    public void AskingForTheOtherScreens_IsHeard_AndNeverSpoken()
    {
        foreach (var example in Examples("otherScreensTag"))
        {
            Assert.True(Flag(example, "asks") == ScreenChoice.AsksForOtherScreens(Text(example, "reply")), Text(example, "reply"));
            Assert.Equal(Text(example, "rest"), ScreenChoice.WithoutTag(Text(example, "reply")));
        }
        Assert.Equal("\n\n(the student has 3 screens; only the ones that seem to matter are shown. if what they ask about is clearly on another one, reply with exactly [OTHER SCREENS] and nothing else.)", ScreenChoice.LeftOutNote(3));
    }

    [Fact]
    public void SomeQuestions_NeedNoPicture()
    {
        foreach (var example in Examples("noPicture"))
            Assert.True(Flag(example, "noPicture") == ScreenChoice.IsPlainlyNotAboutTheScreen(Text(example, "question"), Flag(example, "drawn")), Text(example, "question"));
    }

    [Fact]
    public void AWindow_IsOnTheScreenThatShowsMostOfIt()
    {
        static RectD Rect(int[] numbers) => new(numbers[0], numbers[1], numbers[2], numbers[3]);
        foreach (var example in Examples("frontScreen"))
        {
            var displays = example.GetProperty("displays").EnumerateArray().Select(display => Rect(display.EnumerateArray().Select(number => number.GetInt32()).ToArray())).ToArray();
            int? expected = example.TryGetProperty("index", out var index) && index.ValueKind == JsonValueKind.Number ? index.GetInt32() : null;
            Assert.Equal(expected, ScreenChoice.Holding(Rect(Counts(example, "window")), displays));
        }
    }

    // ---------------------------------------------------------------- the passages

    [Fact]
    public void WeakPassages_AreNotSent()
    {
        foreach (var example in Examples("weakMatches"))
        {
            var matches = example.GetProperty("scores").EnumerateArray().Select((score, i) => new StudyLibrary.Match(i, score.GetDouble(), 0, 0)).ToArray();
            Assert.Equal(matches.Take(Count(example, "keep")), StudyLibrary.WithoutWeakMatches(matches));
        }
    }

    [Fact]
    public void HeadersAndFooters_AreLeftOut_AndEveryPageKeepsItsNumber()
    {
        foreach (var example in Examples("repeatedEdges"))
        {
            var pages = Texts(example, "pages");
            var cleaned = StudyLibrary.WithoutRepeatedEdges(pages);
            Assert.True(Texts(example, "cleaned").SequenceEqual(cleaned), $"{Text(example, "why")}: {string.Join(" | ", cleaned)}");
            Assert.Equal(pages.Length, cleaned.Count);
        }
    }

    [Fact]
    public void TheSameWordsInTwoFiles_CountOnce()
    {
        Guid one = Guid.NewGuid(), two = Guid.NewGuid();
        var index = new StudyLibrary.SearchIndex(
        [
            new StudyPassage(one, 1, "Deadlock needs four conditions: mutual exclusion, hold and wait."),
            new StudyPassage(two, 7, "DEADLOCK needs four conditions,\nmutual exclusion - hold and wait"),
            new StudyPassage(two, 9, "Deadlock avoidance uses the banker's algorithm."),
            new StudyPassage(one, 3, "Paging divides memory into frames."),
        ]);
        var found = StudyLibrary.Search("deadlock conditions", [], index);
        Assert.Equal(2, found.Count);
        Assert.Contains(9, found.Select(match => index.Passages[match.PassageIndex].Page ?? 0));
    }

    // ---------------------------------------------------------------- an answer that was cut off

    [Fact]
    public void AnAnswerThatWasCutOff_EndsWithAWholeSentence()
    {
        foreach (var example in Examples("cutOff"))
        {
            var kept = CutOffAnswer.ToLastSentence(Text(example, "reply"));
            Assert.True(Text(example, "kept") == kept, $"{Text(example, "why")}: {kept}");
            Assert.Equal(kept, CutOffAnswer.ToLastSentence(kept)); // cutting again changes nothing
        }
        foreach (var example in Examples("cutOffInside"))
            Assert.True(Flag(example, "inside") == CutOffAnswer.EndsInsideNotesOrDrawing(Text(example, "reply")), Text(example, "reply"));
    }

    [Theory]
    [InlineData("""{"type":"message_delta","delta":{"stop_reason":"max_tokens","stop_sequence":null},"usage":{"output_tokens":1500}}""", true)]
    [InlineData("""{"type":"message_delta","delta":{"stop_reason":"end_turn"}}""", false)]
    [InlineData("""{"type":"message_delta","delta":{"stop_reason":null}}""", false)]
    [InlineData("""{"type":"message_delta"}""", false)]
    [InlineData("""{"type":"content_block_delta","delta":{"type":"text_delta","text":"max_tokens"}}""", false)]
    [InlineData("{}", false)]
    public void TheStream_SaysWhetherItWasCutOff(string message, bool wasCutOff)
    {
        var reader = new SseReader();
        reader.Feed("data: " + message);
        reader.Feed("""data: {"type":"message_stop"}""");
        Assert.Equal(wasCutOff, reader.WasCutOff);
    }

    // ---------------------------------------------------------------- sooner to the first word

    [Fact]
    public void WhatWasDoneAhead_IsGoodForAWhile()
    {
        foreach (var example in Examples("aheadOfTime"))
        {
            double? age = example.GetProperty("age").ValueKind == JsonValueKind.Number ? example.GetProperty("age").GetDouble() : null;
            if (age is { } known) Assert.True(Flag(example, "picturesFresh") == AheadOfTime.ArePicturesFresh(known), $"pictures after {known} s");
            Assert.True(Flag(example, "connectionDue") == AheadOfTime.IsConnectionDue(age), $"connection after {age} s");
            Assert.True(Flag(example, "speechPassDue") == AheadOfTime.IsSpeechPassDue(age), $"speech pass after {age} s");
        }
        foreach (var example in Examples("namesAPlace")) Assert.True(Flag(example, "does") == AheadOfTime.NamesAPlace(Text(example, "reply")), Text(example, "reply"));
    }

    [Fact]
    public void TheOpening_IsFoundOnce_HoweverTheAnswerArrives()
    {
        foreach (var example in Examples("answerOpening"))
        {
            string why = Text(example, "why"), text = Text(example, "text");
            var expected = Text(example, "look") switch
            {
                "wait" => new AnswerOpening.Look(AnswerOpening.Found.NotYet),
                "opening" => new AnswerOpening.Look(AnswerOpening.Found.Opening, Text(example, "opening")),
                _ => new AnswerOpening.Look(AnswerOpening.Found.None),
            };
            var look = AnswerOpening.LookAt(text);
            Assert.True(expected == look, $"{why}: {look}");
            if (expected.Found != AnswerOpening.Found.Opening) continue;
            Assert.StartsWith(expected.Opening, text, StringComparison.Ordinal);
            // Letter by letter it is the same one.
            var found = new AnswerOpening.Look(AnswerOpening.Found.NotYet);
            for (var length = 0; length <= ReadableText.Count(text) && found.Found == AnswerOpening.Found.NotYet; length++) found = AnswerOpening.LookAt(ReadableText.Prefix(text, length));
            Assert.True(expected == found, $"letter by letter, {why}: {found}");
        }
    }

    /// <summary>The Mac's sentences leave a zero width space out, and .NET's do not. Neither may look for ever.</summary>
    [Theory]
    [InlineData("\u200B")]
    [InlineData("\u200B[POINT:1,2:x]")]
    [InlineData("yes. \u200B")]
    [InlineData("yes. \u200B it is a deadlock")]
    public void ACharacterThatIsNotSeen_IsNoOpening(string text) => Assert.NotEqual(AnswerOpening.Found.Opening, AnswerOpening.LookAt(text).Found);

    [Fact]
    public void WhatComesAfterTheLastWords_AppearsWithThem()
    {
        static AnswerOpening.Piece<string> Piece(string text, params string[] shows) => new(text, shows);
        var together = Assert.Single(AnswerOpening.WithWords([Piece("a.", "point"), Piece("", "one"), Piece("", "two")]));
        Assert.Equal("a.", together.Text);
        Assert.Equal(["point", "one", "two"], together.Shows);
        // Nothing else is moved.
        AnswerOpening.Piece<string>[] early = [Piece("", "one"), Piece("a.")], silent = [Piece("", "one")];
        Assert.Same(early, AnswerOpening.WithWords(early));
        Assert.Same(silent, AnswerOpening.WithWords(silent));
        Assert.Empty(AnswerOpening.WithWords(Array.Empty<AnswerOpening.Piece<string>>()));
    }

    [Fact]
    public void WhatWasHeard_IsNotSaidAgain()
    {
        static AnswerOpening.Piece<string>[] Pieces(JsonElement example, string name) =>
            example.GetProperty(name).EnumerateArray().Select(piece => new AnswerOpening.Piece<string>(Text(piece, "text"), Texts(piece, "shows"))).ToArray();
        static string Written(IEnumerable<AnswerOpening.Piece<string>> pieces) => string.Join(" / ", pieces.Select(piece => $"{piece.Text} [{string.Join(",", piece.Shows)}]"));
        foreach (var example in Examples("answerRest"))
        {
            var rest = AnswerOpening.Remaining(Pieces(example, "heard"), Pieces(example, "pieces"));
            Assert.True(Written(Pieces(example, "rest")) == Written(rest), $"{Text(example, "why")}: {Written(rest)}");
        }
    }

    [Fact]
    public void OnlyAPlainQuestion_MayBeAnsweredEarly()
    {
        static bool IsAllowed(int exception) => AnswerOpening.IsAllowed(exception == 0, exception == 1, exception == 2, exception == 3, exception == 4, exception == 5);
        Assert.Equal(AnswerOpening.IsEnabled, IsAllowed(-1));
        for (var exception = 0; exception < 6; exception++) Assert.False(IsAllowed(exception));
    }
}
