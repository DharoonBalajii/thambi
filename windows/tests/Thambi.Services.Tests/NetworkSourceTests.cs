using System.Text.RegularExpressions;
using Thambi.Core.Privacy;

namespace Thambi.Services.Tests;

/// <summary>
/// Reads Thambi's own source: a connection that does not go through the door can't be added without
/// someone writing it down here and in <see cref="NetworkDoor.KnownExceptions"/>. Where only the
/// built tests are, without the source beside them, there is nothing to read.
/// </summary>
public class NetworkSourceTests
{
    /// <summary>What opens a connection, or something that can, and the only files that may.</summary>
    private static readonly (string Pattern, string[] Files)[] Openers =
    [
        (@"new HttpClient\b|SocketsHttpHandler|HttpClientHandler|WinHttpHandler|HttpMessageInvoker|new ClientWebSocket|Windows\.Web\b", ["NetworkGate.cs"]),
        (@"\bWebRequest\b|\bWebClient\b|HttpListener|SmtpClient|FtpWebRequest|QuicConnection|\bDns\.|\bPing\(|new Socket\(", []),
        (@"TcpListener|TcpClient", ["LoopbackSignin.cs", "LanTransport.cs"]),
        (@"UdpClient", ["LanTransport.cs"]),
        (@"SentrySdk\.", ["CrashReports.cs"]),
        (@"new SpeechRecognizer\b", ["WindowsSpeechTranscriber.cs"]),
        // Opens another program: the browser for signing in, an app, a folder of Thambi's own.
        (@"UseShellExecute = true|LaunchUriAsync", ["ThambiHost.cs", "WindowsControlDevice.cs", "SettingsPage.xaml.cs"]),
        // These can fetch an address by themselves. Here they play and show what is in memory.
        (@"WebView2|UriSource|CreateFromUri|new BitmapImage\(new", []),
        (@"MediaPlayer\b", ["WindowsSpeechOutput.cs"]),
        // What is copied must stay out of the clipboard history that Windows can send to other devices.
        (@"Clipboard\.(Set|Flush)", ["ClipboardCopy.cs"]),
    ];

    private static string? SourceFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var source = Path.Combine(folder.FullName, "windows", "src");
            if (Directory.Exists(source)) return source;
        }
        return null;
    }

    private static List<(string Name, string Text)> Files(string folder, string kind) => Directory.EnumerateFiles(folder, kind, SearchOption.AllDirectories)
        .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"))
        .Select(file => (Path.GetFileName(file), File.ReadAllText(file)))
        .ToList();

    /// <summary>The code without its comments, which may name what they like.</summary>
    private static string Code(string text) => Regex.Replace(text, @"//.*", "");

    [Fact]
    public void EveryConnection_GoesThroughTheDoor()
    {
        if (SourceFolder() is not { } folder) return;
        var files = Files(folder, "*.cs");
        Assert.NotEmpty(files);
        foreach (var (pattern, allowed) in Openers)
        {
            var found = files.Where(file => Regex.IsMatch(Code(file.Text), pattern)).Select(file => file.Name).ToList();
            var extra = found.Except(allowed).ToList();
            Assert.True(extra.Count == 0, $"{pattern} is in {string.Join(", ", extra)}: use NetworkGate, or give the reason in NetworkDoor.KnownExceptions");
        }
    }

    [Fact]
    public void KnownExceptions_NameFilesThatAreThere()
    {
        if (SourceFolder() is not { } folder) return;
        var names = Files(folder, "*.cs").Select(file => file.Name).ToList();
        foreach (var file in NetworkDoor.KnownExceptions.SelectMany(exception => exception.Files))
            Assert.Contains(file, names);
    }

    [Fact]
    public void NoPage_ShowsAPictureFromTheInternet()
    {
        if (SourceFolder() is not { } folder) return;
        var found = Files(folder, "*.xaml").Where(file => Regex.IsMatch(file.Text, @"(Source|UriSource)=""https?:")).Select(file => file.Name);
        Assert.Empty(found);
    }
}
