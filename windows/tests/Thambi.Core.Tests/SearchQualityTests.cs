using System.Text.Json;
using Thambi.Core.Library;
using Xunit.Abstractions;

namespace Thambi.Core.Tests;

/// <summary>
/// How often the word search brings up the right passage: the same 60 questions about the same
/// made-up notes as on the Mac (Tests/library/search.swift), with the same floor.
/// </summary>
public class SearchQualityTests(ITestOutputHelper output)
{
    private static readonly JsonElement Table = Fixture.Json("search", "library.json");

    [Fact]
    public void TheRightPassage_ComesUp()
    {
        var ids = new List<string>();
        var passages = new List<StudyPassage>();
        foreach (var subject in Table.GetProperty("subjects").EnumerateArray())
        {
            var material = Guid.NewGuid();
            foreach (var passage in subject.GetProperty("passages").EnumerateArray())
            {
                ids.Add(passage.GetProperty("id").GetString()!);
                passages.Add(new StudyPassage(material, ids.Count, passage.GetProperty("text").GetString()!));
            }
        }
        var index = new StudyLibrary.SearchIndex(passages);
        var questions = Table.GetProperty("questions").EnumerateArray().ToList();
        Assert.Equal(60, questions.Count);

        int first = 0, firstThree = 0, leftAlone = 0;
        foreach (var question in questions)
        {
            var ask = question.GetProperty("ask").GetString()!;
            var expected = question.GetProperty("expect").EnumerateArray().Select(id => id.GetString()!).ToHashSet();
            // Four at most, as for a spoken question.
            var matches = StudyLibrary.Search(ask, [], index, limit: 4);
            var found = matches.Select(match => ids[match.PassageIndex]).ToList();
            var place = found.FindIndex(expected.Contains);
            if (place == 0) first++;
            if (place is >= 0 and < 3) firstThree++;
            if (expected.Count == 0 && !StudyLibrary.MatchesAreRelevant(matches)) leftAlone++;
            if (place != 0 && expected.Count > 0) output.WriteLine($"{ask}: {string.Join(", ", found)}");
        }
        output.WriteLine($"Right passage first: {first}, among the first three: {firstThree}, left alone when the notes don't answer: {leftAlone}");
        var floor = Table.GetProperty("floor");
        Assert.True(first >= floor.GetProperty("first").GetInt32(), $"right passage first: {first}");
        Assert.True(firstThree >= floor.GetProperty("firstThree").GetInt32(), $"right passage in the first three: {firstThree}");
        Assert.True(leftAlone >= floor.GetProperty("leftAlone").GetInt32(), $"no passages for what the notes don't answer: {leftAlone}");
    }

    /// <summary>Their vowel signs are marks, not letters. Words were cut at them once.</summary>
    [Fact]
    public void TamilAndHindiWords_AreWhole() =>
        Assert.Equal(["மின்னோட்டம்", "node", "க்குள்", "बिजली", "5"], StudyLibrary.SearchWords("கா மின்னோட்டம், node-க்குள் बिजली 5"));
}
