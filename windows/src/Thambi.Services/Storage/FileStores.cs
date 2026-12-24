using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Thambi.Core;
using Thambi.Core.Audio;
using Thambi.Core.Cloud;
using Thambi.Core.ComputerControl;
using Thambi.Core.Dictation;
using Thambi.Core.Input;
using Thambi.Core.Library;
using Thambi.Core.Marks;
using Thambi.Core.Privacy;
using Thambi.Core.Routing;
using Thambi.Core.Study;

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
    public bool CaptionsEnabled { get; init; }
    /// <summary>The buddy next to the mouse pointer. Off still shows it while it points at something.</summary>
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
    /// <summary>Send notes, flashcards and dates to the student's own phone. Off until turned on.</summary>
    public bool PhoneSyncEnabled { get; init; }
    /// <summary>Private mode and what was open before it (Core/Privacy/PrivateMode.cs). Null is off.
    /// Something that is no text counts as text that can't be read, and that is private mode on.</summary>
    [JsonConverter(typeof(TextOrDamagedConverter))]
    public string? PrivateModeText { get; init; }
    /// <summary>Which friends page shows: "online" or "wifi".</summary>
    public string FriendsPageMode { get; init; } = "online";
    /// <summary>Executable names (such as "keepass.exe") whose windows never go in a screenshot.</summary>
    public IReadOnlyList<string> NeverCaptureApps { get; init; } = [];
    public bool LeaveOutPrivateWindows { get; init; } = true;
    /// <summary>Send crash reports (the error's type and place, nothing personal) to Sentry. On until turned off.</summary>
    public bool CrashReportsEnabled { get; init; } = true;

    // Highlighting, kept as the same words as on the Mac. Words and not enums, so that a choice from a
    // newer version falls back alone instead of making the whole file unreadable.
    public string HighlightColor { get; init; } = MarkChoices.Word(MarkOptions.Usual.Color);
    public string HighlightStyle { get; init; } = MarkChoices.Word(MarkOptions.Usual.Style);
    public string HighlightLine { get; init; } = MarkChoices.Word(MarkOptions.Usual.Line);
    public bool HighlightBlinks { get; init; } = MarkOptions.Usual.Blinks;
    public string HighlightKeep { get; init; } = MarkChoices.Word(MarkOptions.Usual.Keep);
    public bool HighlightPrefersMarks { get; init; } = MarkOptions.Usual.PrefersMarks;

    /// <summary>All highlighting choices together: <c>settings with { Marks = settings.Marks with { ... } }</c>.</summary>
    [JsonIgnore]
    public MarkOptions Marks
    {
        get => new()
        {
            Color = MarkChoices.Read(HighlightColor, MarkOptions.Usual.Color),
            Style = MarkChoices.Read(HighlightStyle, MarkOptions.Usual.Style),
            Line = MarkChoices.Read(HighlightLine, MarkOptions.Usual.Line),
            Blinks = HighlightBlinks,
            Keep = MarkChoices.Read(HighlightKeep, MarkOptions.Usual.Keep),
            PrefersMarks = HighlightPrefersMarks,
        };
        init
        {
            HighlightColor = MarkChoices.Word(value.Color);
            HighlightStyle = MarkChoices.Word(value.Style);
            HighlightLine = MarkChoices.Word(value.Line);
            HighlightBlinks = value.Blinks;
            HighlightKeep = MarkChoices.Word(value.Keep);
            HighlightPrefersMarks = value.PrefersMarks;
        }
    }

    // Notes about the switch "Thambi can see my screen". The switch itself is in Credential Manager
    // (Security/ScreenEyeStorage.cs), and nothing written here can turn it on.
    /// <summary>This PC has had the switch before, so a missing one was removed by something.</summary>
    public bool ScreenEyeIntroduced { get; init; }
    /// <summary>An "off" that Credential Manager has not taken yet.</summary>
    public string? ScreenEyeUnsavedOff { get; init; }
    /// <summary>The student has heard that Thambi can't see the screen, since they last switched it off.</summary>
    public bool ScreenEyeClosedLineSaid { get; init; }

    /// <summary>The version of the Privacy Policy and Terms the student agreed to (ThambiPrivacy). 0 is not yet.</summary>
    public int AcceptedLegalVersion { get; init; }
    /// <summary>The language Thambi writes answers in.</summary>
    public StudyLanguage AnswerLanguage { get; init; } = StudyLanguage.SameAsQuestion;
    /// <summary>Keep Ask conversations on this PC, so an explanation can be found again.</summary>
    public bool KeepConversations { get; init; } = true;
    /// <summary>One notification a day when something is due. Off until turned on.</summary>
    public bool StudyReminderOn { get; init; }
    /// <summary>When, in minutes after midnight.</summary>
    public int StudyReminderMinutes { get; init; } = StudyReminderPlan.DefaultMinutesOfDay;
    public MicrophoneChoice MicrophoneChoice { get; init; } = MicrophoneChoice.Automatic;
    /// <summary>What the guided start on Today has seen the student do (StudyGuide).</summary>
    public bool GuideDidAsk { get; init; }
    public bool GuideDidQuiz { get; init; }
    public bool GuideHidden { get; init; }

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
        Marks = Marks,
        PrivateModeText = PrivateModeText is { Length: > 200 } ? "" : PrivateModeText,   // no text of Thambi's is that long
        NeverCaptureApps = (NeverCaptureApps ?? []).Select(app => app.Trim().ToLowerInvariant()).Where(app => app.Length is > 0 and <= 260).Distinct().Take(200).ToList(),
        // Far too long to be a real one. It was still an "off".
        ScreenEyeUnsavedOff = ScreenEyeUnsavedOff is { Length: > 40 } ? ScreenEye.OffText : ScreenEyeUnsavedOff,
        AcceptedLegalVersion = Math.Max(0, AcceptedLegalVersion),
        AnswerLanguage = Enum.IsDefined(AnswerLanguage) ? AnswerLanguage : StudyLanguage.SameAsQuestion,
        StudyReminderMinutes = StudyReminderMinutes is >= 0 and < 24 * 60 ? StudyReminderMinutes : StudyReminderPlan.DefaultMinutesOfDay,
        MicrophoneChoice = Enum.IsDefined(MicrophoneChoice) ? MicrophoneChoice : MicrophoneChoice.Automatic,
    };
}

/// <summary>Reads a text. Anything else in its place becomes "", so one odd value neither passes for
/// "nothing saved" nor makes the rest of the file unreadable.</summary>
internal sealed class TextOrDamagedConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return reader.GetString();
        reader.Skip();
        return "";
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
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
    public string SelectedModel => Current.SelectedModel;
    public PushToTalkShortcutOption Shortcut => Current.Shortcut;
    public MarkOptions MarkOptions => Current.Marks;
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
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return new ThambiSettings();
                return (JsonSerializer.Deserialize<ThambiSettings>(File.ReadAllText(path), Json) ?? throw new JsonException("Nothing in it")).Normalized();
            }
            // Another program (a virus scanner, a backup) may be reading it just now.
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && attempt < 5) { Thread.Sleep(100); }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
            {
                // A broken settings file never stops Thambi from starting. How private mode was set is
                // lost with the rest, and the usual settings would switch crash reports back on, so it
                // counts as private mode that can't be read: on, and the student is told.
                KeepACopy(path);
                return new ThambiSettings { PrivateModeText = "" };
            }
        }
    }

    /// <summary>The next change writes over the file, so what was in it stays beside it.</summary>
    private static void KeepACopy(string path)
    {
        try { File.Copy(path, $"{path}.bad-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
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
