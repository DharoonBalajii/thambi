using System.Text;
using Thambi.Core.Library;

namespace Thambi.Services.Library;

/// <summary>
/// The text of a source for the page that shows it: of the file itself, or, when that is gone or
/// has only pictures, what the library kept of it.
/// </summary>
public static class SourceText
{
    /// <summary>The text of slides, a document, a note or a text file, one for each slide. Throws when the file can't be read.</summary>
    public static async Task<IReadOnlyList<string>> OfFileAsync(StudyMaterial material, CancellationToken cancellationToken) =>
        (await new MaterialReader().ReadAsync(material.SourcePath, material.Kind, cancellationToken).ConfigureAwait(false)).PageTexts;

    /// <summary>What the library kept of one page, or of all of it. Empty when it has nothing.</summary>
    /// <param name="page">From 1. Null for everything, and for a material without pages.</param>
    public static string Kept(StudyLibraryStore library, Guid materialId, int? page)
    {
        var passages = library.Passages(null, materialId).Select(found => found.Passage).ToArray();
        var wanted = page is null || passages.All(passage => passage.Page is null) ? passages : passages.Where(passage => passage.Page == page).ToArray();
        var text = new StringBuilder();
        var before = "";
        foreach (var passage in wanted)
        {
            // Passages repeat the end of the one before, so that a search finds both. A reader needs it once.
            var repeated = Repeated(before, passage.Text);
            if (repeated == 0 && text.Length > 0) text.Append("\n\n");
            text.Append(passage.Text, repeated, passage.Text.Length - repeated);
            before = passage.Text;
        }
        return text.ToString();
    }

    /// <summary>How many characters at the start of a passage are the end of the one before.</summary>
    private static int Repeated(string before, string next)
    {
        for (var length = Math.Min(Math.Min(before.Length, next.Length), StudyLibrary.PassageOverlapCharacters); length >= 12; length--)
            if (string.CompareOrdinal(before, before.Length - length, next, 0, length) == 0) return length;
        return 0;
    }
}
