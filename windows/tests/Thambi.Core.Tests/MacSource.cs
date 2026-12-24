using System.Text;

namespace Thambi.Core.Tests;

/// <summary>
/// The Mac's Swift files, so a test can prove that a prompt, a text or a number copied from one is
/// still the same there. They are only there when the tests run inside the repository: a test that
/// gets null has nothing to compare and passes.
/// </summary>
internal static class MacSource
{
    /// <summary>One file of leanring-buddy with "\n" line ends, also when git wrote Windows' own.</summary>
    public static string? Read(string fileName)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var file = Path.Combine(folder.FullName, "leanring-buddy", fileName);
            if (File.Exists(file)) return File.ReadAllText(file).ReplaceLineEndings("\n");
        }
        return null;
    }

    /// <summary>
    /// The text of <c>static let name = """ ... """</c>. Fails when the file is there but the text is
    /// not, so a renamed Swift constant can't quietly turn the comparison off.
    /// </summary>
    public static string? LongText(string fileName, string name)
    {
        if (Read(fileName) is not { } source) return null;
        var opening = $"let {name} = \"\"\"\n";
        var start = source.IndexOf(opening, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{name} is no longer in {fileName}");
        var lines = new List<string>();
        foreach (var line in source[(start + opening.Length)..].Split('\n'))
        {
            if (line.Trim() == "\"\"\"")
            {
                // Swift takes the spaces before the closing quotes off every line.
                var indent = line.Length - line.TrimStart().Length;
                return Unescaped(string.Join('\n', lines.Select(l => l.Length >= indent ? l[indent..] : "")));
            }
            lines.Add(line);
        }
        Assert.Fail($"{name} in {fileName} never ends");
        return null;
    }

    /// <summary>A text as it stands between quotes in Swift.</summary>
    public static string Quoted(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";

    private static string Unescaped(string text)
    {
        var plain = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\\' || i + 1 == text.Length)
            {
                plain.Append(text[i]);
                continue;
            }
            i++;
            plain.Append(text[i] switch { 'n' => '\n', 't' => '\t', _ => text[i] });
        }
        return plain.ToString();
    }
}
