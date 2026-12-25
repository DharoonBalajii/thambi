using Thambi.Core.Audio;
using Thambi.Core.Design;
using Thambi.Core.Library;
using Thambi.Core.Privacy;
using Thambi.Core.Study;

namespace Thambi.Core.Tests;

public class WelcomePathTests
{
    private const int Now = ThambiPrivacy.CurrentVersion;

    [Theory]
    // A PC that never had Thambi, and one that left the welcome in the middle.
    [InlineData(WelcomeStep.About, 0, WelcomePath.Opening.Welcome)]
    [InlineData(WelcomeStep.Microphone, Now, WelcomePath.Opening.Welcome)]
    // Settings from before there was a welcome: only the agreement.
    [InlineData(null, 0, WelcomePath.Opening.Privacy)]
    [InlineData(null, Now, WelcomePath.Opening.None)]
    // The welcome is done, and later the policy changes.
    [InlineData(WelcomeStep.Done, Now, WelcomePath.Opening.None)]
    [InlineData(WelcomeStep.Done, Now - 1, WelcomePath.Opening.Privacy)]
    public void ItOpens_WithWhatIsMissing(WelcomeStep? saved, int accepted, WelcomePath.Opening expected) =>
        Assert.Equal(expected, WelcomePath.AtStart(saved, accepted));

    [Fact]
    public void ItComesBackToTheSameStep_ButNeverPastTheAgreement()
    {
        Assert.Equal(WelcomeStep.Shortcut, WelcomePath.ComesBackTo(WelcomeStep.Shortcut, Now));
        Assert.Equal(WelcomeStep.Privacy, WelcomePath.ComesBackTo(WelcomeStep.Shortcut, 0));
        Assert.Equal(WelcomeStep.About, WelcomePath.ComesBackTo(WelcomeStep.About, 0));
        Assert.Equal(WelcomeStep.About, WelcomePath.ComesBackTo(WelcomeStep.Done, Now));
    }

    [Fact]
    public void OnlyTheAgreement_CantBeSkipped()
    {
        Assert.Equal([WelcomeStep.Privacy], Enum.GetValues<WelcomeStep>().Where(step => !WelcomePath.MayGoOn(step, 0)));
        Assert.True(WelcomePath.MayGoOn(WelcomeStep.Privacy, Now));
        Assert.Equal(WelcomeStep.Privacy, WelcomePath.After(WelcomeStep.About));
        Assert.Equal(WelcomeStep.Done, WelcomePath.After(WelcomeStep.FirstFile));
        Assert.Equal(WelcomeStep.Done, WelcomePath.After(WelcomeStep.Done));
        Assert.Equal(WelcomeStep.About, WelcomePath.Before(WelcomeStep.About));
        Assert.Equal("Step 1 of 6", WelcomePath.Place(WelcomeStep.About));
        Assert.Equal("Step 6 of 6", WelcomePath.Place(WelcomeStep.FirstFile));
    }

    [Fact]
    public void ANewVersion_IsAskedAgain_AndSaysItChanged()
    {
        Assert.False(ThambiPrivacy.HasChanged(0));
        Assert.True(ThambiPrivacy.HasChanged(Now - 1));
        Assert.False(ThambiPrivacy.HasChanged(Now));
        DoorTables.AssertPlain(ThambiPrivacy.ChangedTitle);
        DoorTables.AssertPlain(ThambiPrivacy.ChangedText);
    }
}

public class PaletteListTests
{
    private static PaletteEntry Entry(PaletteGroup group, string title, string detail = "", string keywords = "") => new(group, title, () => { }, detail, keywords);

    private static readonly PaletteEntry[] Entries =
    [
        Entry(PaletteGroup.Actions, "Library"), Entry(PaletteGroup.Actions, "Start a quiz", keywords: "test practice"),
        Entry(PaletteGroup.Materials, "Operating systems", "OS"), Entry(PaletteGroup.Materials, "Quiz answers", "DBMS"),
        Entry(PaletteGroup.Cards, "What is a page?", "A block of memory"),
        .. Enumerable.Range(1, 8).Select(number => Entry(PaletteGroup.Notes, $"Quiz notes {number}")),
    ];

    [Fact]
    public void WithNothingTyped_ThePagesAndActionsAreThere() =>
        Assert.Equal(["Library", "Start a quiz"], PaletteList.Named("  ", Entries).Select(entry => entry.Title));

    [Fact]
    public void TheBestGroupComesFirst_WithAtMostFiveOfEach()
    {
        var found = PaletteList.Named("quiz", Entries);
        Assert.Equal([PaletteGroup.Materials, PaletteGroup.Notes, PaletteGroup.Actions], found.Select(entry => entry.Group).Distinct());
        Assert.Equal(5, found.Count(entry => entry.Group == PaletteGroup.Notes));
        Assert.Equal(["Quiz notes 1", "Quiz notes 2"], found.Where(entry => entry.Group == PaletteGroup.Notes).Take(2).Select(entry => entry.Title));
    }

    [Fact]
    public void ExtraWordsAndDetails_CountLessThanATitle()
    {
        Assert.Equal("Start a quiz", Assert.Single(PaletteList.Named("practice", Entries)).Title);
        Assert.Equal("What is a page?", Assert.Single(PaletteList.Named("memory", Entries)).Title);
        Assert.Equal(StudyPalette.Score("practice", "test practice") * 0.7, PaletteList.Score("practice", Entries[1]));
        Assert.Empty(PaletteList.Named("zebra", Entries));
    }

    [Fact]
    public void Passages_AreShownWhenTheyFit()
    {
        StudySource Passage(string text, double score) => new(1, Guid.NewGuid(), "Book", "OS", 4, text, score);
        StudySource[] sources = [Passage("Paging splits memory.", 0.9), Passage("Memory only.", 0.2)];
        Assert.Equal([sources[0]], PaletteList.Passages("paging", sources, isRelevant: true));
        Assert.Equal([sources[0]], PaletteList.Passages("PAGING memory", sources, isRelevant: false));
        Assert.Empty(PaletteList.Passages("zebra", sources, isRelevant: false));
    }

    [Fact]
    public void TheMac_StillRanksThisWay()
    {
        if (MacSource.Read("CommandPalette.swift") is not { } mac) return;
        Assert.Contains("title: item.keywords) * 0.7, StudyPalette.score(wanted, title: item.detail) * 0.4", mac);
        Assert.Contains($".prefix({PaletteList.MaximumOfAGroup})", mac);
        Assert.Contains($"wanted.count >= {PaletteList.MinimumPassageQuery}", mac);
        foreach (var group in Enum.GetValues<PaletteGroup>()) Assert.Contains($"= \"{group.Title()}\"", mac);
        if (MacSource.Read("MainWindow.swift") is { } window) Assert.Contains("found.isRelevant ? source.score > 0.3 : words.allSatisfy", window);
    }
}

public class SmallSettingsRulesTests
{
    [Fact]
    public void RecentFiles_AreTheLastFive_EachOnce()
    {
        IReadOnlyList<string> recent = [];
        foreach (var name in new[] { "a", "b", "c", "d", "e", "f", "C" }) recent = RecentFiles.With($@"C:\x\{name}.pdf", recent);
        Assert.Equal([@"C:\x\C.pdf", @"C:\x\f.pdf", @"C:\x\e.pdf", @"C:\x\d.pdf", @"C:\x\b.pdf"], recent);
        Assert.Empty(RecentFiles.Cleaned(null));
        Assert.Empty(RecentFiles.Cleaned([null!, " ", new string('x', 2000)]));
    }

    [Fact]
    public void Appearance_HasThreeChoices() =>
        Assert.Equal(["Auto", "Light", "Dark"], ThambiAppearanceRules.All.Select(appearance => appearance.Title()));
}

public class MicrophoneCheckTests
{
    [Fact]
    public void AVoice_FillsTheBar_AndIsHeard()
    {
        var check = new MicrophoneCheck();
        for (var block = 0; block < 9; block++) check.Hear(0.05);
        Assert.False(check.HasHeard);
        check.Hear(0.05);
        Assert.True(check.HasHeard);
        Assert.InRange(check.Bar, 0.3, 0.6);
        Assert.False(check.NeedsHelp(TimeSpan.FromMinutes(1)));
        check.Hear(0);
        Assert.InRange(check.Bar, 0.2, 0.5);
        check.Hear(5);
        Assert.Equal(1, check.Bar);
    }

    [Fact]
    public void ASilentMicrophone_GetsHelp_AfterAWhile()
    {
        var check = new MicrophoneCheck();
        for (var block = 0; block < 200; block++) check.Hear(0.002);
        check.Hear(double.NaN);
        Assert.False(check.HasHeard);
        Assert.False(check.NeedsHelp(TimeSpan.FromSeconds(3)));
        Assert.True(check.NeedsHelp(MicrophoneCheck.Patience));
    }
}
