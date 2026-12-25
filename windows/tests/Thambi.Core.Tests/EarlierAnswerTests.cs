using System.Text.Json;
using Thambi.Core.Library;
using Thambi.Core.Study;

namespace Thambi.Core.Tests;

/// <summary>The same typed question again: when the answer the student already has is shown. The table is
/// the Mac's too (Tests/study/earlier.swift).</summary>
public class EarlierAnswerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    private sealed record Asked(string Question, string? Subject, StudyAnswerFormat Format, AskedWith With)
    {
        /// <summary>The usual question, with what a row changes.</summary>
        public static Asked Row(JsonElement? changes = null)
        {
            JsonElement Value(string key) => changes is { } row && row.TryGetProperty(key, out var changed) ? changed : LocalAnswers.Part("earlierUsual").GetProperty(key);
            string Words(string key) => Value(key).GetString() ?? "";
            var format = StudyAnswerFormatRules.All.Single(one => (int)one == Value("marks").GetInt32());
            return new Asked(Words("question"), Value("subject").GetString(), format,
                new AskedWith(Now.AddDays(-Value("daysAgo").GetDouble()), Words("mode"), Words("language"), Words("materials")));
        }

        public ConversationMessage? In(params SavedConversation[] conversations) => EarlierAnswer.Find(Question, Subject, Format, With, conversations);
    }

    private static SavedConversation Conversation(Asked kept, string answer, bool isMarked = true) => new()
    {
        Id = Guid.NewGuid(),
        CreatedAt = kept.With.At,
        UpdatedAt = kept.With.At,
        Messages =
        [
            new ConversationMessage { IsStudent = true, Text = kept.Question, Subject = kept.Subject },
            new ConversationMessage { IsStudent = false, Text = answer, Subject = kept.Subject, Format = kept.Format, AskedWith = isMarked ? kept.With : null },
        ],
    };

    [Fact]
    public void AnAnswerIsShownAgain_OnlyWhenNothingItDependedOnHasChanged()
    {
        foreach (var row in LocalAnswers.Rows("earlier", 15))
        {
            var changes = row.GetProperty("kept");
            var isMarked = !changes.TryGetProperty("isMarked", out var marked) || marked.GetBoolean();
            var kept = Conversation(Asked.Row(changes), "It waits.", isMarked);
            var found = Asked.Row(row.GetProperty("now")).In(kept);
            Assert.True(row.GetProperty("found").GetBoolean() == (found?.Text == "It waits."), LocalAnswers.Text(row, "why"));
        }
    }

    [Fact]
    public void TheNewestOneIsShown_WhereverItStands()
    {
        var older = Conversation(Asked.Row() with { With = Asked.Row().With with { At = Now.AddDays(-5) } }, "Older.");
        var newer = Conversation(Asked.Row() with { With = Asked.Row().With with { At = Now.AddDays(-2) } }, "Newer.");
        Assert.Equal("Newer.", Asked.Row().In(older, newer)?.Text);
        Assert.Equal("Newer.", Asked.Row().In(newer, older)?.Text);
        Assert.Null(Asked.Row().In());
    }

    [Fact]
    public void TheMaterials_InAFewLetters_AsOnTheMac()
    {
        foreach (var row in LocalAnswers.Rows("fingerprints", 5))
        {
            var materials = row.GetProperty("materials").EnumerateArray().Select(one => (Guid.Parse(one[0].GetString() ?? ""), one[1].GetInt32()));
            Assert.Equal(LocalAnswers.Text(row, "is"), EarlierAnswer.Fingerprint(materials));
        }
    }

    [Fact]
    public void WhatAnAnswerWasAskedWith_HasTheMacsNames()
    {
        var asked = AskedWith.Now(Now, StudyMode.Restricted, StudyLanguage.SameAsQuestion, []);
        Assert.Equal(new AskedWith(Now, "restricted", "sameAsQuestion", "cbf29ce484222325"), asked);
    }

    [Fact]
    public void TheLineUnderIt_NamesTheDay()
    {
        foreach (var row in LocalAnswers.Rows("earlierLines", 1))
            Assert.Equal(LocalAnswers.Text(row, "is"), EarlierAnswer.Line(row.GetProperty("at").GetDateTimeOffset(), TimeZoneInfo.Utc));
    }
}
