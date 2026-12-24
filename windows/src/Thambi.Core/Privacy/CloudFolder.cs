namespace Thambi.Core.Privacy;

/// <summary>
/// Whether a cloud service copies the folder Thambi keeps its data in (CloudFolder.swift on the
/// Mac). The usual folder, in AppData, is not copied by anyone, so "What leaves this PC" says
/// something only when the folder has been moved or linked into one that is. Only paths are looked
/// at here, so it can be tested on its own.
/// </summary>
public static class CloudFolder
{
    /// <param name="Service">The service's name, as the student knows it.</param>
    public sealed record Place(string Service, string Folder);

    /// <summary>
    /// The service that copies what is in <paramref name="path"/>, or null. Both must be whole paths
    /// with links already followed. Folder names are compared whole ("OneDrive" is not "OneDrive
    /// notes") and without regard to capitals, as Windows does.
    /// </summary>
    public static string? ServiceCopying(string path, IEnumerable<Place> places)
    {
        var parts = Folders(path);
        return places.FirstOrDefault(place => Folders(place.Folder) is { Count: > 0 } outer && IsInside(parts, outer))?.Service;
    }

    /// <summary>The same for a PC's own folders.</summary>
    /// <param name="home">The student's own folder, such as C:\Users\asha.</param>
    /// <param name="oneDrive">Where Windows says OneDrive is (a student can move it). There can be one for school and one at home.</param>
    public static string? ServiceCopying(string path, string home, IEnumerable<string?> oneDrive)
    {
        var places = oneDrive.Where(folder => !string.IsNullOrWhiteSpace(folder)).Select(folder => new Place("OneDrive", folder!)).ToList();
        var inHome = Folders(home);
        var parts = Folders(path);
        // The usual places. A school's OneDrive is "OneDrive - name of the school"; the name is not shown.
        if (inHome.Count > 0 && parts.Count > inHome.Count && IsInside(parts, inHome) && ServiceName(parts[inHome.Count]) is { } service)
            places.Add(new Place(service, string.Join('\\', parts.Take(inHome.Count + 1))));
        // Google Drive can also show itself as a drive of its own, "G:\My Drive".
        if (parts.Count > 1 && parts[0].EndsWith(':') && parts[1].Equals("My Drive", StringComparison.OrdinalIgnoreCase))
            places.Add(new Place("Google Drive", string.Join('\\', parts.Take(2))));
        return ServiceCopying(path, places);
    }

    private static string? ServiceName(string folder) => folder.ToLowerInvariant() switch
    {
        "onedrive" => "OneDrive",
        "dropbox" => "Dropbox",
        "google drive" or "my drive" => "Google Drive",
        "iclouddrive" => "iCloud Drive",
        "box" => "Box",
        var name when name.StartsWith("onedrive - ", StringComparison.Ordinal) => "OneDrive",
        var name when name.StartsWith("dropbox (", StringComparison.Ordinal) => "Dropbox",
        _ => null,
    };

    private static bool IsInside(IReadOnlyList<string> parts, IReadOnlyList<string> outer) =>
        parts.Count >= outer.Count && !outer.Where((name, i) => !string.Equals(name, parts[i], StringComparison.OrdinalIgnoreCase)).Any();

    /// <summary>The names in a path. A long path can start with "\\?\", which names no folder.</summary>
    private static IReadOnlyList<string> Folders(string path)
    {
        var plain = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
        return plain.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public static string Warning(string service) =>
        $"Thambi's data folder is inside a folder that {service} copies, so your notes and materials go there too. Move it out of that folder if you don't want that.";
}
