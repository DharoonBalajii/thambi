using Thambi.Core.Privacy;
using Xunit;

namespace Thambi.Core.Tests;

public class PrivacyTests
{
    private static readonly PrivacyRules Rules = new(["Notion"], true);

    [Theory]
    [InlineData(@"C:\Program Files\KeePass\KeePass.EXE", "keepass.exe")]
    [InlineData("Notion", "notion.exe")]
    [InlineData("  \"slack.exe\" ", "slack.exe")]
    [InlineData("", null)]
    [InlineData("a*b", null)]
    public void AppNames_AreNormalised(string raw, string? expected) => Assert.Equal(expected, ScreenPrivacy.NormalizedAppName(raw));

    [Fact]
    public void PasswordManagersAndTheList_AreLeftOut()
    {
        Assert.True(ScreenPrivacy.IsLeftOut("1Password.exe", []));
        Assert.True(ScreenPrivacy.IsLeftOut("notion.exe", Rules.NeverCapture));
        Assert.False(ScreenPrivacy.IsLeftOut("code.exe", Rules.NeverCapture));
        Assert.False(ScreenPrivacy.IsLeftOut(null, Rules.NeverCapture));
    }

    [Theory]
    [InlineData("chrome.exe", "New Tab - Google Chrome (Incognito)", true)]
    [InlineData("msedge.exe", "[InPrivate] Bing - Microsoft Edge", true)]
    [InlineData("firefox.exe", "Mozilla Firefox Private Browsing", true)]
    [InlineData("chrome.exe", "Exam timetable - Google Chrome", false)]
    [InlineData("winword.exe", "Private notes - Word", false)]   // only browsers
    public void PrivateBrowserWindows(string exe, string title, bool expected) => Assert.Equal(expected, ScreenPrivacy.IsPrivateBrowserWindow(exe, title));

    [Fact]
    public void ALeftOutWindow_IsHiddenOnlyWhereItShows()
    {
        var windows = new[]
        {
            new ScreenWindow(1, "chrome.exe", "Notes - Google Chrome", new RectD(0, 0, 100, 100), Covers: true),
            new ScreenWindow(2, "keepass.exe", "Database", new RectD(50, 0, 100, 100), Covers: true),
        };
        var hidden = ScreenPrivacy.AreasToHide(windows, Rules, passwordProcess: null);
        var pieces = Assert.Single(hidden);
        Assert.Equal(new RectD(100, 0, 50, 100), Assert.Single(pieces));
    }

    [Fact]
    public void SeeThroughWindows_NeverCover()
    {
        var windows = new[]
        {
            new ScreenWindow(1, "overlay.exe", "", new RectD(0, 0, 1000, 1000), Covers: false),
            new ScreenWindow(2, "keepass.exe", "Database", new RectD(50, 0, 100, 100), Covers: true),
        };
        Assert.Equal(new RectD(50, 0, 100, 100), Assert.Single(Assert.Single(ScreenPrivacy.AreasToHide(windows, Rules, null))));
    }

    [Fact]
    public void ABuriedWindow_IsNotCounted()
    {
        var windows = new[]
        {
            new ScreenWindow(1, "code.exe", "Editor", new RectD(0, 0, 1000, 1000), Covers: true),
            new ScreenWindow(2, "keepass.exe", "Database", new RectD(50, 0, 100, 100), Covers: true),
        };
        Assert.Empty(ScreenPrivacy.AreasToHide(windows, Rules, null));
    }

    [Fact]
    public void TheProgramWithAPasswordField_IsHidden_AndPrivateWindowsCanBeAllowed()
    {
        var windows = new[]
        {
            new ScreenWindow(7, "chrome.exe", "Sign in - Google Chrome", new RectD(0, 0, 100, 100), Covers: true),
            new ScreenWindow(8, "msedge.exe", "[InPrivate] News", new RectD(200, 0, 100, 100), Covers: true),
        };
        Assert.Equal(2, ScreenPrivacy.AreasToHide(windows, Rules, passwordProcess: 7).Count);
        Assert.Empty(ScreenPrivacy.AreasToHide(windows, Rules with { LeaveOutPrivateWindows = false }, null));
    }

    [Fact]
    public void Subtract_LeavesTheUncoveredParts()
    {
        var parts = ScreenPrivacy.Subtract(new RectD(0, 0, 100, 100), [new RectD(25, 25, 50, 50)]);
        Assert.Equal(4, parts.Count);
        Assert.Equal(100 * 100 - 50 * 50, parts.Sum(p => p.Width * p.Height));
        Assert.Empty(ScreenPrivacy.Subtract(new RectD(10, 10, 10, 10), [new RectD(0, 0, 100, 100)]));
    }

    [Fact]
    public void Paint_CoversTheAreaOnTheRightMonitorAndScale()
    {
        // A 200 x 100 monitor at x = 1000, pictured at half size.
        var monitor = new RectD(1000, 0, 200, 100);
        var pixels = new byte[100 * 50 * 4];
        var painted = ScreenPrivacy.Paint(pixels, 100, 50, 400, monitor, [new RectD(900, 0, 200, 20), new RectD(0, 0, 50, 50)]);
        Assert.Equal(50 * 10, painted);   // only x 1000..1100 (pixels 0..50), y 0..20 (pixels 0..10)
        Assert.Equal(0xFF, pixels[3]);
        Assert.Equal(0, pixels[(10 * 100) * 4 + 3]);   // row 10 untouched
        Assert.Equal(0, pixels[60 * 4 + 3]);           // column 60 untouched
    }

    [Fact]
    public void LeftOutNote_Reads()
    {
        Assert.Equal("", ScreenPrivacy.LeftOutNote(0));
        Assert.Equal(" (1 private window was left out of this picture)", ScreenPrivacy.LeftOutNote(1));
        Assert.Equal(" (2 private windows were left out of this picture)", ScreenPrivacy.LeftOutNote(2));
    }
}
