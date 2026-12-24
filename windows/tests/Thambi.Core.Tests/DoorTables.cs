using System.Text.Json;

namespace Thambi.Core.Tests;

/// <summary>
/// The tables in Tests/fixtures/door that the Mac's tests read too (Tests/door/main.swift), so both
/// apps let through, refuse and remember exactly the same. They are in this repository, two folders
/// above the Windows solution; a test that can't find them fails, or it would prove nothing.
/// </summary>
internal static class DoorTables
{
    public static JsonElement Read(string name)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var file = Path.Combine(folder.FullName, "Tests", "fixtures", "door", name);
            if (!File.Exists(file)) continue;
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            return document.RootElement.Clone();
        }
        throw new FileNotFoundException($"Tests/fixtures/door/{name} was not found above {AppContext.BaseDirectory}");
    }

    /// <summary>The rows of one table. An empty one would pass without checking anything.</summary>
    public static IReadOnlyList<JsonElement> Rows(JsonElement table, string key)
    {
        var rows = table.GetProperty(key).EnumerateArray().ToList();
        Assert.NotEmpty(rows);
        return rows;
    }

    /// <summary>The words of a text, or null when the key is missing or says null.</summary>
    public static string? Text(JsonElement row, string key) => row.TryGetProperty(key, out var value) ? value.GetString() : null;

    /// <summary>Plain words for a student: no shouting, no long dashes.</summary>
    public static void AssertPlain(string text)
    {
        Assert.NotEmpty(text);
        Assert.True(char.IsUpper(text[0]), text);
        foreach (var unwanted in new[] { "!", "\u2014", "\u2013", "  ", " Mac" }) Assert.DoesNotContain(unwanted, text);
    }
}
