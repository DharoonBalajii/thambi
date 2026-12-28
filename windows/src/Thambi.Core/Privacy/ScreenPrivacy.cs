namespace Thambi.Core.Privacy;

/// <summary>What the student chose to keep out of screenshots (Settings, Privacy).</summary>
public sealed record PrivacyRules(IReadOnlyList<string> NeverCapture, bool LeaveOutPrivateWindows)
{
    public static readonly PrivacyRules Default = new([], true);
}

/// <summary>One window on screen, as the capturer sees it: its program and title, and where it shows.</summary>
public sealed record ScreenWindow(int ProcessId, string? ExeName, string Title, RectD Bounds, bool Covers);

/// <summary>
/// What is left out of every screenshot Thambi takes (ScreenPrivacy.swift on the Mac):
///  - Thambi's own windows (they are excluded from capture by Windows itself);
///  - password managers, and any program the student adds to "Never capture";
///  - browser windows that say they are private (Firefox, Edge, Chrome, Brave, Vivaldi and Opera
///    mark the window title);
///  - the whole program in front while a password field has the keyboard.
/// On Windows the left-out parts are painted over before the picture leaves the capturer.
/// </summary>
public static class ScreenPrivacy
{
    /// <summary>Password managers, by program file name: never in a screenshot, whatever the list says.</summary>
    public static readonly IReadOnlySet<string> AlwaysLeftOut = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "1password.exe", "bitwarden.exe", "keepass.exe", "keepassxc.exe", "dashlane.exe", "lastpass.exe",
        "keeperpasswordmanager.exe", "keeper.exe", "proton pass.exe", "protonpass.exe", "enpass.exe",
        "nordpass.exe", "roboform.exe", "credentialuibroker.exe",
    };

    /// <summary>Browsers that put "private" in the window title. Matched only for browser programs,
    /// so a document called "Private notes" in another program is not hidden by mistake.</summary>
    private static readonly Dictionary<string, string[]> BrowserMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["firefox.exe"] = ["Private Browsing"],
        ["msedge.exe"] = ["InPrivate"],
        ["chrome.exe"] = ["Incognito"],
        ["brave.exe"] = ["Private", "Tor"],
        ["vivaldi.exe"] = ["Private"],
        ["opera.exe"] = ["Private"],
    };

    /// <summary>"C:\Apps\KeePass.EXE" or "keepass" to "keepass.exe"; null when it can't be a program name.</summary>
    public static string? NormalizedAppName(string? raw)
    {
        var text = (raw ?? "").Trim().Trim('"');
        if (text.Length == 0) return null;
        var name = text.Replace('/', '\\');
        name = name[(name.LastIndexOf('\\') + 1)..].Trim().ToLowerInvariant();
        if (name.Length == 0 || name.Length > 120 || name.IndexOfAny([':', '*', '?', '<', '>', '|']) >= 0) return null;
        return name.EndsWith(".exe", StringComparison.Ordinal) ? name : name + ".exe";
    }

    /// <summary>True for a program whose windows never go in a screenshot.</summary>
    public static bool IsLeftOut(string? exeName, IReadOnlyList<string> userList)
    {
        if (NormalizedAppName(exeName) is not { } name) return false;
        return AlwaysLeftOut.Contains(name) || userList.Any(item => string.Equals(NormalizedAppName(item), name, StringComparison.Ordinal));
    }

    public static bool IsBrowser(string? exeName) =>
        NormalizedAppName(exeName) is { } name && BrowserMarkers.ContainsKey(name);

    public static bool IsPrivateBrowserWindow(string? exeName, string? title)
    {
        if (NormalizedAppName(exeName) is not { } name || string.IsNullOrEmpty(title) || !BrowserMarkers.TryGetValue(name, out var markers)) return false;
        return markers.Any(marker => title.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The note added to the screenshot's label, so the AI knows something was left out on purpose.</summary>
    public static string LeftOutNote(int count) =>
        count == 0 ? "" : $" ({count} private {(count == 1 ? "window was" : "windows were")} left out of this picture)";

    /// <summary>
    /// The parts of the screen to paint over, from the windows front to back. A left-out window is
    /// painted only where it shows (windows in front of it are subtracted), so a password manager
    /// behind the browser doesn't blank the browser. Windows that may be see-through never count as
    /// covering: painting too much is the safe mistake.
    /// </summary>
    /// <param name="frontToBack">Every visible top-level window, front first.</param>
    /// <param name="passwordProcess">The program whose password field has the keyboard, if any.</param>
    /// <returns>For each left-out window that shows, the pieces of it to paint over.</returns>
    public static IReadOnlyList<IReadOnlyList<RectD>> AreasToHide(IReadOnlyList<ScreenWindow> frontToBack, PrivacyRules rules, int? passwordProcess)
    {
        var areas = new List<IReadOnlyList<RectD>>();
        var covering = new List<RectD>();
        foreach (var window in frontToBack)
        {
            if (window.Bounds.IsEmpty) continue;
            var hide = IsLeftOut(window.ExeName, rules.NeverCapture)
                || (rules.LeaveOutPrivateWindows && IsPrivateBrowserWindow(window.ExeName, window.Title))
                || (passwordProcess is { } id && window.ProcessId == id);
            if (hide)
            {
                var parts = Subtract(window.Bounds, covering);
                if (parts.Count > 0) areas.Add(parts);
            }
            if (window.Covers) covering.Add(window.Bounds);
        }
        return areas;
    }

    /// <summary>The pieces that fall on one monitor, and how many windows they belong to.</summary>
    public static (IReadOnlyList<RectD> Areas, int Windows) OnMonitor(IReadOnlyList<IReadOnlyList<RectD>> hidden, RectD monitor)
    {
        var windows = hidden.Where(pieces => pieces.Any(piece => !piece.Intersect(monitor).IsEmpty)).ToList();
        return (windows.SelectMany(pieces => pieces).ToList(), windows.Count);
    }

    /// <summary>The parts of <paramref name="target"/> that none of <paramref name="cutters"/> overlap.</summary>
    public static List<RectD> Subtract(RectD target, IEnumerable<RectD> cutters)
    {
        var pieces = new List<RectD> { target };
        foreach (var cut in cutters)
        {
            var next = new List<RectD>();
            foreach (var piece in pieces)
            {
                var overlap = piece.Intersect(cut);
                if (overlap.IsEmpty) { next.Add(piece); continue; }
                // Up to four pieces around the overlap: above, below, left, right.
                Add(next, RectD.FromEdges(piece.Left, piece.Top, piece.Right, overlap.Top));
                Add(next, RectD.FromEdges(piece.Left, overlap.Bottom, piece.Right, piece.Bottom));
                Add(next, RectD.FromEdges(piece.Left, overlap.Top, overlap.Left, overlap.Bottom));
                Add(next, RectD.FromEdges(overlap.Right, overlap.Top, piece.Right, overlap.Bottom));
            }
            pieces = next;
            if (pieces.Count == 0) break;
        }
        return pieces;

        static void Add(List<RectD> list, RectD rect)
        {
            if (rect.Width >= 1 && rect.Height >= 1) list.Add(rect);
        }
    }

    /// <summary>Paints <paramref name="areas"/> (virtual-screen pixels) dark grey in a 32-bit BGRA
    /// picture of the monitor at <paramref name="monitor"/>. Returns how many pixels were painted.</summary>
    public static long Paint(Span<byte> pixels, int width, int height, int stride, RectD monitor, IEnumerable<RectD> areas)
    {
        long painted = 0;
        var scaleX = width / monitor.Width;
        var scaleY = height / monitor.Height;
        foreach (var area in areas)
        {
            var part = area.Intersect(monitor);
            if (part.IsEmpty) continue;
            var left = Math.Clamp((int)Math.Floor((part.Left - monitor.X) * scaleX), 0, width);
            var right = Math.Clamp((int)Math.Ceiling((part.Right - monitor.X) * scaleX), 0, width);
            var top = Math.Clamp((int)Math.Floor((part.Top - monitor.Y) * scaleY), 0, height);
            var bottom = Math.Clamp((int)Math.Ceiling((part.Bottom - monitor.Y) * scaleY), 0, height);
            for (var y = top; y < bottom; y++)
            {
                var row = pixels.Slice(y * stride + left * 4, (right - left) * 4);
                for (var x = 0; x < row.Length; x += 4)
                {
                    row[x] = 0x26; row[x + 1] = 0x22; row[x + 2] = 0x20; row[x + 3] = 0xFF;
                }
                painted += right - left;
            }
        }
        return painted;
    }
}
