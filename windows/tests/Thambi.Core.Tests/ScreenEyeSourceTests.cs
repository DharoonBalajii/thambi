using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Thambi.Core.Tests;

/// <summary>
/// Reads Thambi's own source: only one class may look at the screen, and only a click may change the
/// switch "Thambi can see my screen". The Mac's tests do the same (Tests/core/main.swift).
/// If one of these fails because of a new file, that file should go through WindowsScreenCapturer or
/// leave the switch alone. Add it to a list here only after thinking about it.
/// </summary>
public class ScreenEyeSourceTests
{
    private sealed record SourceFile(string Name, string Folder, string Code);

    private static readonly IReadOnlyList<SourceFile> Sources = ReadSources();

    private static IReadOnlyList<SourceFile> ReadSources([CallerFilePath] string thisFile = "")
    {
        var root = RootAbove(AppContext.BaseDirectory) ?? RootAbove(Path.GetDirectoryName(thisFile));
        if (root is null) return [];
        var source = Path.Combine(root, "src");
        var files = new List<SourceFile>();
        foreach (var path in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories))
        {
            var folder = Path.GetRelativePath(source, Path.GetDirectoryName(path)!).Replace('\\', '/');
            var parts = folder.Split('/');
            if (parts[0].StartsWith("ThirdParty", StringComparison.Ordinal) || parts.Contains("bin") || parts.Contains("obj")) continue;
            // Without comments, which may well name these things.
            var code = Regex.Replace(File.ReadAllText(path), @"(^|\s)//.*$", "", RegexOptions.Multiline);
            files.Add(new SourceFile(Path.GetFileName(path), folder, code));
        }
        return files;
    }

    /// <summary>The "windows" folder: the first one above with the solution in it.</summary>
    private static string? RootAbove(string? folder)
    {
        for (var here = folder; !string.IsNullOrEmpty(here); here = Path.GetDirectoryName(here))
            if (File.Exists(Path.Combine(here, "Thambi.sln"))) return here;
        return null;
    }

    private static List<string> FilesUsing(string pattern) =>
        Sources.Where(file => Regex.IsMatch(file.Code, pattern)).Select(file => file.Name).Distinct().Order(StringComparer.Ordinal).ToList();

    private static string CodeOf(string name) => Sources.Single(file => file.Name == name).Code;

    [Fact]
    public void TheSource_IsThereToRead() =>
        Assert.True(Sources.Count > 100, $"Found {Sources.Count} source files. Run these tests from the source folder.");

    [Fact]
    public void OnlyOneClass_LooksAtTheScreen() =>
        // The other two only say how Windows is asked, and nobody else uses that part of them.
        Assert.Equal(["GraphicsCaptureInterop.cs", "NativeMethods.cs", "WindowsScreenCapturer.cs"],
            FilesUsing(@"GraphicsCapture(Item|Session|Picker|Access|Interop)|Direct3D11CaptureFramePool|DuplicateOutput|CopyFromScreen|\b(BitBlt|StretchBlt|PrintWindow)\s*\("));

    [Fact]
    public void OnlyTheStudentsClick_ChangesTheSwitch()
    {
        string[] places = ["ScreenEyeControl.cs", "ScreenEyeTrayLines.cs", "SettingsPage.xaml.cs"];
        // Private mode closes the eye with the same calls, from a switch of its own.
        var allowed = places.Append("PrivateModeParts.cs");
        var found = FilesUsing(@"\bStudentTurned(On|Off)\b");
        Assert.Empty(found.Except(allowed));
        Assert.Empty(places.Except(found));
    }

    [Fact]
    public void OnlyItsOwnStorage_TouchesTheSavedSwitch() =>
        Assert.Equal(["CredentialManagerSecretStore.cs", "ScreenEyeStorage.cs"], FilesUsing(@"\bSecretKind\.ScreenEye\b"));

    [Fact]
    public void WhateverAnswers_CanAskTheSwitchButNotReachIt()
    {
        string[] answering = ["Thambi.Core/Ask", "Thambi.Core/Ai", "Thambi.Core/ComputerControl", "Thambi.Services/Ai"];
        var files = Sources.Where(file => answering.Contains(file.Folder)).ToList();
        Assert.True(files.Count >= answering.Length);
        Assert.DoesNotContain(files, file => Regex.IsMatch(file.Code, @"\b(ScreenEyeControl|IScreenEyeStorage|ScreenEyeStorage)\b"));
    }

    [Fact]
    public void TheCapturer_AsksTheSwitchBeforeItLooks()
    {
        var code = CodeOf("WindowsScreenCapturer.cs");
        var asks = code.IndexOf("_eye.RequireOpen()", StringComparison.Ordinal);
        Assert.True(asks > 0);
        foreach (var look in new[] { "Monitors.", "PrivateWindows.Find(", "CaptureMonitorAsync(", "GraphicsCaptureSession.", "BitBlt(" })
        {
            var looks = code.IndexOf(look, StringComparison.Ordinal);
            Assert.True(looks > asks, $"{look} comes before the switch is asked, or is gone");
        }
        // The second way of taking a picture starts up to two seconds after the first: it asks again.
        var secondWay = code.IndexOf("return CaptureWithBitBlt(", StringComparison.Ordinal);
        var firstWay = code.IndexOf("return await CaptureWithGraphicsCaptureAsync(", StringComparison.Ordinal);
        Assert.True(firstWay > 0 && secondWay > firstWay);
        Assert.Contains("_eye.RequireOpen()", code[firstWay..secondWay]);
    }
}
