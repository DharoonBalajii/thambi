using Thambi.Core;
using Thambi.Core.Cloud;
using Thambi.Core.Ask;
using Thambi.Core.ComputerControl;
using Thambi.Core.Dictation;
using Thambi.Core.Drawing;
using Thambi.Core.Input;
using Thambi.Core.Memory;
using Thambi.Core.Pointing;
using Thambi.Core.Privacy;
using Thambi.Platform.Windows.Audio;
using Thambi.Platform.Windows.Capture;
using Thambi.Platform.Windows.ComputerControl;
using Thambi.Platform.Windows.Input;
using Thambi.Platform.Windows.Ocr;
using Thambi.Platform.Windows.Overlay;
using Thambi.Platform.Windows.Security;
using Thambi.Platform.Windows.Shell;
using Thambi.Platform.Windows.Speech;
using Thambi.Services.Ai;
using Thambi.Services.Cloud;
using Thambi.Services.Library;
using Thambi.Services.Practice;
using Thambi.Services.Social;
using Thambi.Services.Rendering;
using Thambi.Services.Security;
using Thambi.Services.Speech;
using Thambi.Services.Storage;
using Thambi.Services.Transcription;

namespace Thambi.Platform.Windows.Hosting;

/// <summary>
/// The composition root: builds every service once and wires the shortcut, microphone,
/// speech-to-text, ask flow, overlay and tray together. The WinUI app only creates windows on top
/// of this, so all the wiring is compile-checked with the rest of the platform layer.
/// </summary>
public sealed class ThambiHost : IDisposable, INotesPresenter
{
    public AppPaths Paths { get; }
    public FileLog Log { get; }
    public ISecretStore Secrets { get; }
    public SettingsStore Settings { get; }
    public FileTextStore Memory { get; }
    public FileTextStore Dictionary { get; }
    public StudyLibraryStore Library { get; }
    public PracticeStore Practice { get; }
    public PlanStore Plans { get; }
    public StudyProgressStore Progress { get; }
    public FocusTimer Focus { get; }
    public FriendsStore Friends { get; }
    /// <summary>Online friends through the Thambi server: off until the student turns it on.</summary>
    public OnlineFriendsStore OnlineFriends { get; }
    public AskPipeline Pipeline { get; }
    public PushToTalkSession Session { get; }
    /// <summary>The drawing being shown. The drawing window listens to it.</summary>
    public DrawingBoard Drawings { get; } = new();

    /// <summary>"Do it for me". The card listens to it.</summary>
    public ControlAgent Control { get; }

    private readonly CloudAnswerModel _model;
    private readonly AssemblyAITranscriber _assemblyAI;
    private readonly LocalModelStore _models;
    private readonly MoonshineTranscriber _moonshine;
    private readonly WasapiMicrophone _dictationMicrophone;
    private PocketVoice? _pocketVoice;
    private readonly object _voiceGate = new();
    private readonly WindowsSpeechOutput _speech;
    private readonly WindowsScreenCapturer _capturer;
    private readonly OverlayPresenter _overlay;
    private readonly SketchSurface _sketches;
    private readonly WasapiMicrophone _microphone;
    private readonly LowLevelKeyboardHook _hook;
    private readonly DictationSession _dictation;
    private readonly CaptionsPresenter _captions;
    private readonly TrayIcon _tray;

    /// <summary>Notes the user asked for ("write down the key points"), to show in the study window.</summary>
    public event Action<string>? NotesReady;
    /// <summary>The tray icon was clicked, or Ctrl + Alt + T asked for the typed-question box.</summary>
    public event Action<bool>? OpenRequested;
    public event Action? QuitRequested;
    /// <summary>The transcript of a spoken question, just before it is asked.</summary>
    public event Action<string>? QuestionHeard;
    /// <summary>A short, safe line for the status bar ("Set up Thambi Cloud first" ...).</summary>
    public event Action<string>? Notice;

    /// <summary>Smaller than a question's screenshot: a step costs less, and names come from accessibility.</summary>
    private const int ControlScreenshotMaxDimension = 1024;

    /// <param name="developmentFolder">Where `dotnet run` was started; a .env there is imported once, then deleted.</param>
    public ThambiHost(string? developmentFolder = null)
    {
        Paths = new AppPaths();
        // An erase that could not finish last time (a file was still open) finishes now, before anything is written.
        if (File.Exists(EraseMarker))
        {
            DeleteDataFolder();
            try { File.Delete(EraseMarker); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        Paths.EnsureCreated();
        Log = new FileLog(Paths.LogFile);
        Log.Info("Thambi for Windows starting");

        Secrets = new CredentialManagerSecretStore();
        var keyFiles = new List<string> { Paths.KeyImportFile };
        if (developmentFolder is not null) keyFiles.Add(Path.Combine(developmentFolder, ".env"));
        EnvKeyImporter.ImportAndDelete(Secrets, keyFiles, Log);

        Settings = new SettingsStore(Paths.SettingsFile);
        Memory = new FileTextStore(Paths.MemoryFile, MemoryRules.FileHeader);
        Dictionary = new FileTextStore(Paths.DictionaryFile, DictionaryRules.FileHeader);
        Memory.CreateIfMissing();
        Dictionary.CreateIfMissing();

        var materialReader = new MaterialReader(new WindowsOcrEngine(Log));
        Library = new StudyLibraryStore(Paths.LibraryDirectory, Paths.NotesDirectory, materialReader,
            () => Settings.Current.MemorySubjects, meaning: null, log: Log);

        // Thambi Cloud is the only way answers are made, as on the Mac: the server holds the key.
        _model = new CloudAnswerModel(Secrets, () => CloudServer);
        Progress = new StudyProgressStore(Paths.PracticeDirectory, log: Log);
        Focus = new FocusTimer(Progress);
        Practice = new PracticeStore(Paths.PracticeDirectory, _model, Library, Log, Progress);
        Plans = new PlanStore(Paths.PracticeDirectory, _model, Library, materialReader, log: Log, progress: Progress);
        // Off until the student turns it on in Settings or on the Friends page.
        Friends = new FriendsStore(Paths.FriendsDirectory, new LanTransport(log: Log), () => Settings.Current.FriendsEnabled,
            enabled => Settings.Update(s => s with { FriendsEnabled = enabled }), Environment.UserName, Progress, Focus, Practice, Library, Log);
        // The last drawing can be shared; a friend's drawing is read again here and never run as code.
        Drawings.Changed += isNew =>
        {
            if (isNew && Drawings.Drawing is { Source: { } source } drawing) Friends.LastDrawing = (drawing.Title, source);
        };
        Friends.DrawingRequested += source =>
        {
            if (DrawingParser.Parse(source) is { } drawing) Drawings.Show(drawing, buildsUp: false);
        };
        OnlineFriends = new OnlineFriendsStore(Paths.FriendsDirectory, Secrets, () => CloudServer, Settings, Log);
        // Speech models are fetched by Thambi itself the first time (about 210 MB, once), so the
        // student installs nothing. Until they are here, the Windows voice and recogniser are used.
        _models = new LocalModelStore(Path.Combine(Paths.Root, "Models"), Log);
        _moonshine = new MoonshineTranscriber(() => SpeechEngine.IsAvailable ? _models.ReadyPath(LocalModels.Moonshine) : null, Log);
        _speech = new WindowsSpeechOutput(PocketVoiceIfReady, () => Settings.Current.VoiceSpeed, Log);
        _capturer = new WindowsScreenCapturer(Log, () => new PrivacyRules(Settings.Current.NeverCaptureApps, Settings.Current.LeaveOutPrivateWindows));
        _overlay = new OverlayPresenter(Log);
        _sketches = new SketchSurface(Log);
        var device = new WindowsControlDevice(_capturer, ControlScreenshotMaxDimension, Log);
        Control = new ControlAgent(device, Log);
        _captions = new CaptionsPresenter(Log);
        _speech.CaptionChanged += caption => _captions.Show(Settings.Current.CaptionsEnabled ? caption : null);
        Control.Aiming += (point, label, capture) => _overlay.PointAt(
            new ResolvedPointTarget(0, new PointD((point.X - capture.MonitorBounds.X) / capture.Scale, (point.Y - capture.MonitorBounds.Y) / capture.Scale), label.Length == 0 ? null : label, null), capture);
        Pipeline = new AskPipeline(_capturer, new SkiaBusynessMapBuilder(), _model, _speech, _overlay, Library, Memory, Dictionary,
            Settings, this, Log, drawings: Drawings, control: ThambiFeatures.ComputerControl ? new ControlRunner(Control, _model, Settings) : null,
            sketches: _sketches, stamper: new SketchStamper());

        _assemblyAI = new AssemblyAITranscriber(Secrets, log: Log, cloudServer: () => CloudServer);
        var transcriber = new TranscriberSelector(_assemblyAI, () => _assemblyAI.CanListen && !Settings.Current.QuestionSpeechOnDevice,
            new OnDeviceTranscriber(_moonshine, new WindowsSpeechTranscriber(Log), log: Log), Log);
        _microphone = new WasapiMicrophone(Log);
        Session = new PushToTalkSession(_microphone, transcriber, Pipeline, _speech, _overlay, Dictionary, Log);
        Session.TranscriptReady += text => QuestionHeard?.Invoke(text);
        Session.TypeQuestionRequested += () => OpenRequested?.Invoke(true);

        // Never AssemblyAI: dictation can run for minutes and that is billed by the minute.
        _dictationMicrophone = new WasapiMicrophone(Log);
        _dictation = new DictationSession(new OnDeviceTranscriber(_moonshine, new WindowsSpeechTranscriber(Log), _dictationMicrophone, Log),
            new WindowsTextTyper(device), Dictionary, () => Settings.Current.DictationCleanup,
            _model, _overlay, Pipeline.Stop, Log);
        _dictation.Status += text => Notice?.Invoke(text);

        _hook = new LowLevelKeyboardHook(Settings.Shortcut, Settings.Current.DictationShortcut, Log);
        _hook.DictationSignal += signal => _ = HandleDictationAsync(signal);
        // Each signal starts its work without waiting: Released runs a whole answer, and Escape
        // must still get through while it does. Order is kept because each handler records its
        // state before its first await.
        // While a task runs, Enter says yes to a step and Escape stops it; neither reaches the app in front.
        _hook.Interceptor = key =>
        {
            if (key == LowLevelKeyboardHook.VK_RETURN) return Control.Approve();
            if (!Control.IsRunning) return false;
            // Stopping cancels a request, which must not hold up the keyboard.
            Task.Run(() => Control.Stop());
            return true;
        };
        _hook.Signal += signal => _ = HandleSignalAsync(signal);
        Settings.Changed += updated =>
        {
            _hook.ChangeOption(updated.Shortcut, updated.DictationShortcut);
            _overlay.SetVisible(updated.ShowBuddy);
            if (!updated.ControlEnabled) Control.Stop();
            if (!updated.CaptionsEnabled) _captions.Show(null);
        };
        _overlay.SetVisible(Settings.Current.ShowBuddy);

        _tray = new TrayIcon("Thambi: hold " + Settings.Shortcut.DisplayText() + " to ask");
        _tray.OpenRequested += () => OpenRequested?.Invoke(false);
        _tray.QuitRequested += () => QuitRequested?.Invoke();

        if (OnlineFriends.IsEnabled) OnlineFriends.Start();
        if (!_hook.IsInstalled) StartupProblem = "The keyboard shortcut could not be set up. Use the Ask box instead.";
        _ = WarmUpAsync();
    }

    /// <summary>Something the study window should say on opening (null when all is well).</summary>
    public string? StartupProblem { get; private set; }

    /// <summary>The Thambi server address in use (the saved one, or the built-in one).</summary>
    public string CloudServer => Settings.Current.CloudServer is { Length: > 0 } saved ? saved : ThambiCloud.BuiltInServer;
    /// <summary>True when a server address and an access token are saved, so questions can be asked.</summary>
    public bool IsCloudReady => _model.IsReady;
    public bool HasAssemblyAIKey => _assemblyAI.HasKey;

    private async Task HandleSignalAsync(ShortcutSignal signal)
    {
        try
        {
            if (signal == ShortcutSignal.Pressed && !IsCloudReady)
            {
                Notice?.Invoke("Set up Thambi Cloud in Settings first.");
                return;
            }
            // Draw while talking: while the keys are held, a drag marks part of the screen.
            if (signal == ShortcutSignal.Pressed && Settings.Current.DrawWhileTalking) _sketches.Begin();
            else if (signal != ShortcutSignal.Pressed) _sketches.End();
            await Session.Handle(signal).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Log.Warn($"Push-to-talk {signal} failed: {error.GetType().Name}");
        }
    }

    private async Task HandleDictationAsync(ShortcutSignal signal)
    {
        try { await _dictation.Handle(signal).ConfigureAwait(false); }
        catch (Exception error) { Log.Warn($"Dictation {signal} failed: {error.GetType().Name}"); }
    }

    /// <summary>Thambi's voice once its model is here; null until then (the Windows voice speaks).</summary>
    private PocketVoice? PocketVoiceIfReady()
    {
        lock (_voiceGate)
        {
            if (_pocketVoice is not null) return _pocketVoice;
            if (!SpeechEngine.IsAvailable || _models.ReadyPath(LocalModels.PocketVoice) is not { } folder) return null;
            return _pocketVoice = new PocketVoice(folder, Path.Combine(AppContext.BaseDirectory, "Voices", "marius.wav"), Log);
        }
    }

    /// <summary>Fetches the speech models in the background, one after the other, if they aren't here yet.</summary>
    private async Task FetchSpeechModelsAsync()
    {
        if (!SpeechEngine.IsAvailable) { Log.Info("This build has no on-device speech engine; the Windows voice and recogniser are used."); return; }
        try
        {
            await _models.EnsureAsync(LocalModels.PocketVoice).ConfigureAwait(false);
            await _models.EnsureAsync(LocalModels.Moonshine).ConfigureAwait(false);
        }
        catch (Exception error) { Log.Warn($"Fetching speech models failed: {error.GetType().Name}"); }
    }

    private async Task WarmUpAsync()
    {
        _ = FetchSpeechModelsAsync();
        try
        {
            _speech.WarmUp();
            if (IsCloudReady) await _model.WarmUpAsync().ConfigureAwait(false);
            if (_assemblyAI.HasKey && !Settings.Current.QuestionSpeechOnDevice) await _assemblyAI.PrefetchTokenAsync().ConfigureAwait(false);
        }
        catch (Exception error) { Log.Warn($"Warm-up failed: {error.GetType().Name}"); }
    }

    /// <summary>Signs up with an invite code and saves the access token. Returns a problem to show, or null.</summary>
    public async Task<string?> SignUpAsync(string server, string invite, string username)
    {
        var problem = await CloudSignup.SignUpAsync(server, invite, username, Secrets).ConfigureAwait(false);
        if (problem is null)
        {
            if (server != CloudServer) Settings.Update(s => s with { CloudServer = server });
            _ = WarmUpAsync();
            if (OnlineFriends.IsEnabled) OnlineFriends.Start();
        }
        return problem;
    }

    /// <summary>Programs with a window open now, by file name ("notion.exe"), for the "Never capture" list.</summary>
    public IReadOnlyList<string> OpenAppNames()
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var process in System.Diagnostics.Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId || process.MainWindowHandle == IntPtr.Zero) continue;
                    if (ScreenPrivacy.NormalizedAppName(process.ProcessName) is { } name && !ScreenPrivacy.AlwaysLeftOut.Contains(name)) names.Add(name);
                }
                catch (Exception) { /* gone, or not ours to ask */ }
            }
        }
        return names.ToList();
    }

    private bool _eraseOnExit;

    /// <summary>Beside the data folder, so it survives the folder being half deleted.</summary>
    private string EraseMarker => Paths.Root.TrimEnd(Path.DirectorySeparatorChar) + ".erase";

    /// <summary>
    /// "Erase everything": leaves online friends (while the access token still exists), deletes every
    /// key and token from Credential Manager, then quits; the data folder is deleted as the app
    /// closes, once nothing is writing to it. When the server can't be reached nothing is erased
    /// unless <paramref name="evenIfOffline"/>, and false is returned so the page can ask.
    /// </summary>
    public async Task<bool> EraseEverythingAsync(bool evenIfOffline)
    {
        if (!await OnlineFriends.LeaveAndForgetAsync(evenIfOffline).ConfigureAwait(false) && !evenIfOffline) return false;
        Pipeline.Stop();
        Control.Stop();
        Friends.SetEnabled(false);
        foreach (var kind in Enum.GetValues<SecretKind>())
        {
            try { Secrets.Delete(kind); } catch (Exception) { /* already gone */ }
        }
        Log.Info("Erase everything: keys removed; the data folder goes as Thambi closes.");
        try { File.WriteAllText(EraseMarker, ""); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        _eraseOnExit = true;
        QuitRequested?.Invoke();
        return true;
    }

    private void DeleteDataFolder()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(Paths.Root)) Directory.Delete(Paths.Root, recursive: true);
                try { File.Delete(EraseMarker); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Thread.Sleep(200); }
        }
    }

    /// <summary>A typed question about the screen (the Ask box, or Ctrl + Alt + T).</summary>
    public Task<AskOutcome?> AskTypedAsync(string question) =>
        Prompts.PreparedTypedQuestion(question) is { } prepared ? Pipeline.AskAsync(prepared) : Task.FromResult<AskOutcome?>(null);

    void INotesPresenter.ShowNotes(string markdown) => NotesReady?.Invoke(markdown);

    public void Dispose()
    {
        Pipeline.Stop();
        Friends.Dispose();
        OnlineFriends.Dispose();
        Focus.Dispose();
        _hook.Dispose();
        _tray.Dispose();
        _microphone.Dispose();
        _overlay.Dispose();
        _sketches.Dispose();
        _captions.Dispose();
        _speech.Dispose();
        _capturer.Dispose();
        _assemblyAI.Dispose();
        _dictationMicrophone.Dispose();
        _moonshine.Dispose();
        lock (_voiceGate) _pocketVoice?.Dispose();
        _models.Dispose();
        _model.Dispose();
        if (_eraseOnExit) { DeleteDataFolder(); return; }
        Log.Info("Thambi for Windows stopped");
    }
}
