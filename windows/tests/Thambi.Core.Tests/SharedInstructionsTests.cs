using Thambi.Core.Ask;
using Thambi.Core.Drawing;
using Thambi.Core.Library;
using Thambi.Core.Tags;

namespace Thambi.Core.Tests;

/// <summary>
/// The instructions every student's question begins with are the Mac's, letter for letter. The AI service
/// keeps one copy of them for everyone; with one different letter it would keep, and charge for, two.
/// The parts about marks are compared in <see cref="MarkTests"/>, the typed questions' in
/// <see cref="StudyChatTests"/>.
/// </summary>
public class SharedInstructionsTests
{
    [Fact]
    public void TheVoiceInstructions_AreTheMacs()
    {
        if (MacSource.LongText("CompanionManager+Answers.swift", "companionVoiceResponseSystemPrompt") is not { } mac) return;
        Assert.Equal(mac, Prompts.VoiceSystemPrompt);
        Assert.Contains("let commonInstructions = Self.companionVoiceResponseSystemPrompt + SpeechTimedTags.markPromptSection\n", MacSource.Read("CompanionManager+Answers.swift"));
    }

    [Fact]
    public void TheDrawingInstructions_AreTheMacs()
    {
        if (MacSource.LongText("ThambiDrawing.swift", "promptOpening") is not { } opening) return;
        Assert.StartsWith(opening, DrawingRules.PromptSection, StringComparison.Ordinal);
        Assert.EndsWith(MacSource.LongText("ThambiDrawing.swift", "promptRest")!, DrawingRules.PromptSection, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhatDiffersBetweenStudents_StandsApart()
    {
        Fakes one = new(), other = new();
        one.Memory.Contents = "- likes short answers";
        other.Settings.StudyMode = StudyMode.Read;
        await one.Pipeline.AskAsync("what is this");
        await other.Pipeline.AskAsync("explain the graph");
        Assert.Equal(Prompts.VoiceSystemPrompt + TimedTags.MarkPromptSection, one.Model.Requests[0].SystemPrompt);
        Assert.Equal(one.Model.Requests[0].SystemPrompt, other.Model.Requests[0].SystemPrompt);
        Assert.StartsWith(Prompts.WindowsFacts, one.Model.Requests[0].PersonalInstructions);
        Assert.Contains("likes short answers", one.Model.Requests[0].PersonalInstructions);
    }
}
