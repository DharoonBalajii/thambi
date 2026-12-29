using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Thambi.Core;
using Thambi.Core.Cloud;
using Thambi.Core.ComputerControl;
using Thambi.Core.Dictation;
using Thambi.Core.Input;
using Thambi.Core.Library;
using Thambi.Core.Routing;

namespace Thambi.Services.Storage;

/// <summary>
/// memory.txt and dictionary.txt: plain text the student can open and edit. Written atomically
/// (temp file then replace) so a crash never leaves half a file. %LOCALAPPDATA% is readable by
/// this Windows user only, which is the Windows counterpart of the Mac's 0600.
/// </summary>
public sealed class FileTextStore(string path, string header) : ITextFileStore
{
    public string Path { get; } = path;

    public string Load()
    {
        try { return File.Exists(Path) ? File.ReadAllText(Path, Encoding.UTF8) : ""; }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }

    public void Save(string contents)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        // A unique temporary name: two saves at once (memory from an answer, an edit) can't collide.
        var temporary = $"{Path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temporary, Path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) try { File.Delete(temporary); } catch (IOException) { }
        }
    }

    /// <summary>Creates the file with its explanatory header if missing, so "Edit" has something to open.</summary>
    public void CreateIfMissing()
    {
        if (!File.Exists(Path)) Save(header + "\n");
    }
}

/// <summary>Everything in Settings, saved as settings.json.</summary>
public sealed record ThambiSettings
{
    public StudyMode StudyMode { get; init; } = StudyMode.Write;
    public string SelectedModel { get; init; } = ModelRouter.AutoModeIdentifier;
    public PushToTalkShortcutOption Shortcut { get; init; } = PushToTalkShortcut.Default;
    /// <summary>0.5x to 1.5x, applied at playback.</summary>
    public double VoiceSpeed { get; init; } = 1.0;
    public string EnglishVoice { get; init; } = "calm";
    public Thambi.Core.Practice.ExplanationLevel ExplanationLevel { get; init; }
    public Thambi.Core.Practice.AnswerLanguage AnswerLanguage { get; init; }
    public bool CaptionsEnabled { get; init; }
    /// <summary>The buddy next to the mouse pointer. Off still shows it while it points at something.</summary>
    public bool SnapToControls { get; init; }
    // Unset opens setup on the first chord. An explicit off leaves the keys to the browser.
    public bool? BrowserAsk { get; init; }
    public bool NumberSteps { get; init; }
    public bool LowPower { get; init; }
    public bool ShowBuddy { get; init; } = true;
    /// <summary>While the talk keys are held, a mouse drag marks part of the screen (Draw while talking).</summary>
    public bool DrawWhileTalking { get; init; } = true;
    /// <summary>Turn spoken questions into text on this PC (free) instead of AssemblyAI (billed by the minute, more accurate).</summary>
    public bool QuestionSpeechOnDevice { get; init; }
    /// <summary>Subjects whose whole text rides along with every question about them (cached for an hour).</summary>
    public IReadOnlyList<string> MemorySubjects { get; init; } = [];

    /// <summary>The keys held to type by voice into any app. Off until chosen.</summary>
    public DictationShortcutOption DictationShortcut { get; init; } = DictationShortcutOption.Off;
    public DictationCleanupMode DictationCleanup { get; init; } = DictationCleanupMode.Simple;
    /// <summary>"Do it for me": open, click and type when asked. Off until switched on.</summary>
    public bool ControlEnabled { get; init; }
    public ControlApprovalMode ControlApprovalMode { get; init; } = ControlApprovalMode.EveryStep;
    public bool ControlLongTasks { get; init; }
    /// <summary>Show the card for every step, not only the ones that wait.</summary>
    public bool ControlStepsVisible { get; init; } = true;
    /// <summary>Study with friends on the local network. Off until the student turns it on.</summary>
    public bool FriendsEnabled { get; init; }
    /// <summary>The Thambi server's address (the token is in Credential Manager). Empty means the built-in one.</summary>
    public string CloudServer { get; init; } = "";
    /// <summary>The Thambi account's username once signed in (the email stays with the server).</summary>
    public string CloudAccountName { get; init; } = "";
    /// <summary>Set after the first account sign-in, so an old access token is offered to the server only once.</summary>
    public bool CloudAccountUsed { get; init; }
    /// <summary>Online friends through the Thambi server (off until the student turns it on).</summary>
    public bool OnlineFriendsEnabled { get; init; }
    public string OnlineFriendsName { get; init; } = "";
    public bool OnlineFriendsShowOnline { get; init; } = true;
    /// <summary>Which friends page shows: "online" or "wifi".</summary>
    public string FriendsPageMode { get; init; } = "online";
    /// <summary>Executable names (such as "keepass.exe") whose windows never go in a screenshot.</summary>
    public IReadOnlyList<string> NeverCaptureApps { get; init; } = [];
    public bool LeaveOutPrivateWindows { get; init; } = true;
    /// <summary>Send crash reports (the error's type and place, nothing personal) to Sentry. On until turned off.</summary>
    public bool CrashReportsEnabled { get; init; } = true;

    public ThambiSettings Normalized() => this with
    {
        VoiceSpeed = Math.Clamp(double.IsFinite(VoiceSpeed) ? VoiceSpeed : 1.0, 0.5, 1.5),
        SelectedModel = SelectedModel is ModelRouter.AutoModeIdentifier or ModelRouter.HaikuModelId or ModelRouter.SonnetModelId ? SelectedModel : ModelRouter.AutoModeIdentifier,
        Shortcut = Enum.IsDefined(Shortcut) ? Shortcut : PushToTalkShortcut.Default,
        StudyMode = Enum.IsDefined(StudyMode) ? StudyMode : StudyMode.Write,
        DictationShortcut = Enum.IsDefined(DictationShortcut) ? DictationShortcut : DictationShortcutOption.Off,
        DictationCleanup = Enum.IsDefined(DictationCleanup) ? DictationCleanup : DictationCleanupMode.Simple,
        ControlApprovalMode = Enum.IsDefined(ControlApprovalMode) ? ControlApprovalMode : ControlApprovalMode.EveryStep,
        CloudServer = (CloudServer ?? "").Trim() is { Length: <= 200 } server ? server : "",
        CloudAccountName = ThambiCloud.IsPlausibleUsername(CloudAccountName) ? CloudAccountName : "",
        OnlineFriendsName = (OnlineFriendsName ?? "").Trim() is { Length: <= 40 } name ? name : "",
        FriendsPageMode = FriendsPageMode is "wifi" ? "wifi" : "online",
        NeverCaptureApps = (NeverCaptureApps ?? []).Select(app => app.Trim().ToLowerInvariant()).Where(app => app.Length is > 0 and <= 260).Distinct().Take(200).ToList(),
    };
}

/// <summary>Reads and writes settings.json; also the live <see cref="IAskSettings"/> the ask flow reads.</summary>
public sealed class SettingsStore : IAskSettings, IControlSettings
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _path;
    private readonly object _gate = new();
    private ThambiSettings _current;

    public SettingsStore(string path)
    {
        _path = path;
        _current = Load(path);
    }

    public event Action<ThambiSettings>? Changed;

    public ThambiSettings Current { get { lock (_gate) return _current; } }
    public StudyMode StudyMode => Current.StudyMode;
    public string CoachingInstructions => Thambi.Core.Practice.Coaching.Instructions(Current.ExplanationLevel, Current.AnswerLanguage);
    public string SelectedModel => Current.SelectedModel;
    public PushToTalkShortcutOption Shortcut => Current.Shortcut;
    public bool ControlEnabled => ThambiFeatures.ComputerControl && Current.ControlEnabled;
    public ControlApprovalMode ControlApprovalMode => Current.ControlApprovalMode;
    public bool ControlLongTasks => Current.ControlLongTasks;

    public void Update(Func<ThambiSettings, ThambiSettings> change)
    {
        ThambiSettings updated;
        lock (_gate)
        {
            updated = change(_current).Normalized();
            // Saved first: if the write fails, memory keeps the old value too, so the page and the
            // keyboard hook (which only hears Changed) can't disagree.
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = $"{_path}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(updated, Json));
                File.Move(temporary, _path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) try { File.Delete(temporary); } catch (IOException) { }
            }
            _current = updated;
        }
        Changed?.Invoke(updated);
    }

    private static ThambiSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new ThambiSettings();
            return (JsonSerializer.Deserialize<ThambiSettings>(File.ReadAllText(path), Json) ?? new ThambiSettings()).Normalized();
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            return new ThambiSettings(); // a broken settings file never stops Thambi from starting
        }
    }
}

/// <summary>Appends short lines to thambi.log (counts and labels only; see <see cref="IThambiLog"/>). Kept under 1 MB.</summary>
public sealed class FileLog(string path) : IThambiLog
{
    private const long MaximumBytes = 1_000_000;
    private readonly object _gate = new();

    public void Info(string message) => Write("info", message);
    public void Warn(string message) => Write("warn", message);

    private void Write(string level, string message)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > MaximumBytes) File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} {level} {message}{Environment.NewLine}");
            }
            catch (IOException) { /* logging never breaks the app */ }
            catch (UnauthorizedAccessException) { }
        }
    }
}
