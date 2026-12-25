namespace Thambi.Core.Library;

/// <summary>What the Library page says about materials (LibraryPage.swift).</summary>
public static class LibraryText
{
    public static string KindName(MaterialKind kind) => kind switch
    {
        MaterialKind.Pdf => "PDF",
        MaterialKind.Slides => "Slides",
        MaterialKind.Image => "Photo",
        MaterialKind.Note => "Note",
        MaterialKind.Text => "Text",
        _ => "Document",
    };

    /// <summary>"12 materials, 340 pages. Read on this PC, nothing uploaded."</summary>
    public static string Summary(IReadOnlyList<StudyMaterial> materials)
    {
        var withAi = materials.Count(material => material.PagesReadWithAi.Count > 0);
        return $"{Counts(materials)}. " + (withAi == 0 ? "Read on this PC, nothing uploaded." : $"Read on this PC, except {withAi} you read with AI.");
    }

    /// <summary>"12 materials, 340 pages"</summary>
    public static string Counts(IReadOnlyList<StudyMaterial> materials) =>
        $"{Number(materials.Count, "material")}, {Number(materials.Sum(material => Math.Max(1, material.PageCount)), "page")}";

    /// <summary>The line below a title: "PDF, 24 pages, 3 pages read from pictures".</summary>
    public static string Detail(StudyMaterial material)
    {
        var parts = new List<string> { KindName(material.Kind) };
        if (material.Kind == MaterialKind.Pdf) parts.Add(Number(material.PageCount, "page"));
        else if (material.Kind == MaterialKind.Slides) parts.Add(Number(material.PageCount, "slide"));
        if (material.PagesReadWithAi.Count > 0) parts.Add(Number(material.PagesReadWithAi.Count, "page") + " read with AI");
        else if (material.PagesReadFromPictures > 0 && material.Kind == MaterialKind.Pdf) parts.Add(Number(material.PagesReadFromPictures, "page") + " read from pictures");
        return string.Join(", ", parts) + (material.LeftOutHiddenText ? ". Some hidden text was left out." : "");
    }

    /// <summary>What "Keep in memory" does, as it is now.</summary>
    public static string MemoryExplanation(string subject, bool isKept) => isKept
        ? $"Every question about {subject} sees all of it. It is kept cached for an hour, so follow-ups cost little."
        : "Thambi sends only the few passages that match each question.";

    /// <summary>How reading these pages uses the day's pictures. <paramref name="picturesLeft"/> is null when it isn't known.</summary>
    public static string PicturesUsed(int pages, int? picturesLeft)
    {
        var uses = $"This uses {Number(pages, "picture")} of today's limit.";
        return picturesLeft is not { } left ? uses
            : left <= 0 ? "Today's pictures are used up. Try again tomorrow."
            : left < pages ? $"Only {Number(left, "picture")} {(left == 1 ? "is" : "are")} left today, so Thambi reads that many pages and you can go on tomorrow."
            : $"{uses} {left} {(left == 1 ? "is" : "are")} left.";
    }

    private static string Number(int count, string name) => count == 1 ? $"1 {name}" : $"{count} {name}s";
}
