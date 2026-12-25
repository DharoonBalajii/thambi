namespace Thambi.Core.Library;

/// <summary>The files last added to a question, for the small menu on the Ask page. Only where they are is kept, nothing of what is in them.</summary>
public static class RecentFiles
{
    public const int Maximum = 5;
    private const int MaximumPathCharacters = 1_000;

    /// <summary>The newest first, each file once. Windows takes capitals and small letters in a path for the same.</summary>
    public static IReadOnlyList<string> With(string path, IReadOnlyList<string> recent) => Cleaned([path, .. recent]);

    /// <summary>What a settings file holds can be anything.</summary>
    public static IReadOnlyList<string> Cleaned(IReadOnlyList<string>? recent) => (recent ?? [])
        .Where(path => !string.IsNullOrWhiteSpace(path) && path.Length <= MaximumPathCharacters)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Take(Maximum)
        .ToArray();
}
