using Thambi.Core.Privacy;

namespace Thambi.Services.Storage;

/// <summary>Whether a cloud service copies the folder Thambi keeps its data in, for the "What
/// leaves this PC" page. Reads folder names and links only. Following links can wait for a slow
/// disk, so not on the window's thread.</summary>
public static class DataFolder
{
    /// <summary>The service's name, or null when nobody copies it, or when that can't be told.</summary>
    public static string? ServiceCopying(string folder)
    {
        try
        {
            // Where Windows says OneDrive is: at home, and at school or work.
            var oneDrive = new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }
                .Select(name => Environment.GetEnvironmentVariable(name))
                .Select(place => string.IsNullOrWhiteSpace(place) ? null : WithoutLinks(place))
                .ToList();
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return CloudFolder.ServiceCopying(WithoutLinks(folder), home.Length == 0 ? "" : WithoutLinks(home), oneDrive);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>The path with every link and junction in it followed, also when only a folder further out is one.</summary>
    internal static string WithoutLinks(string path)
    {
        var real = Path.GetFullPath(path);
        for (var followed = 0; followed < 20; followed++)   // links that lead round in a ring end too
        {
            string? next = null;
            for (var outer = new DirectoryInfo(real); outer is not null && next is null; outer = outer.Parent)
                if (outer.LinkTarget is not null && outer.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                    next = Path.GetFullPath(Path.Combine(target.FullName, Path.GetRelativePath(outer.FullName, real)));
            if (next is null) return real;
            real = next;
        }
        return real;
    }
}
