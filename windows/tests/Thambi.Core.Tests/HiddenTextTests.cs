using System.Text.Json;
using Thambi.Core.Library;

namespace Thambi.Core.Tests;

/// <summary>The cases in Tests/fixtures/hidden-text. Tests/hidden/main.swift reads the same ones.</summary>
public class HiddenTextTests
{
    private static JsonElement Cases()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var path = Path.Combine(folder.FullName, "Tests", "fixtures", "hidden-text", "cases.json");
            if (File.Exists(path)) return JsonDocument.Parse(File.ReadAllText(path)).RootElement;
        }
        throw new FileNotFoundException("Tests/fixtures/hidden-text/cases.json");
    }

    private static JsonElement[] All(string name, int count)
    {
        var all = Cases().GetProperty(name).EnumerateArray().ToArray();
        Assert.Equal(count, all.Length);
        return all;
    }

    private static HiddenText.Area Area(JsonElement sides)
    {
        var numbers = sides.EnumerateArray().Select(side => side.GetDouble()).ToArray();
        return new HiddenText.Area(numbers[0], numbers[1], numbers[2], numbers[3]);
    }

    private static HiddenText.Area Page => Area(Cases().GetProperty("page"));
    private static string? Color(JsonElement run, string name) => run.TryGetProperty(name, out var color) ? color.GetString() : null;
    private static HiddenText.Run Run(JsonElement run) =>
        new(run.GetProperty("letters").GetInt32(), run.GetProperty("size").GetDouble(), Area(run.GetProperty("area")), Color(run, "color"), Color(run, "behind"));

    [Fact]
    public void ARun_IsHiddenBySizePlaceOrColour()
    {
        var page = Page;
        foreach (var one in All("runs", 25))
            Assert.True(HiddenText.IsHidden(Run(one), page) == one.GetProperty("hidden").GetBoolean(), one.GetProperty("name").GetString());
    }

    [Fact]
    public void MoreThanHalfOfAPage_IsNeverLeftOut()
    {
        var page = Page;
        foreach (var one in All("pages", 7))
            Assert.Equal(one.GetProperty("leftOut").EnumerateArray().Select(place => place.GetInt32()).ToArray(),
                HiddenText.LeftOut(one.GetProperty("runs").EnumerateArray().Select(Run).ToArray(), page));
    }

    [Fact]
    public void AScannedPage_IsKnownByItsPictureAndItsUnpaintedWords()
    {
        foreach (var one in All("scans", 7))
            Assert.True(HiddenText.IsScan(one.GetProperty("pictureShare").GetDouble(), one.GetProperty("unseen").GetInt32(), one.GetProperty("letters").GetInt32())
                == one.GetProperty("scan").GetBoolean(), one.GetProperty("name").GetString());
    }
}
