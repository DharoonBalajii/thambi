using Thambi.Core;
using Thambi.Core.Ask;
using Thambi.Core.ComputerControl;
using Thambi.Core.Dictation;
using Thambi.Core.Drawing;
using Thambi.Core.Input;
using Thambi.Core.Memory;
using Thambi.Core.Pointing;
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
    public AskPipeline Pipeline { get; }
    public PushToTalkSession Session { get; }
    /// <summary>The drawing being shown. The drawing window listens to it.</summary>
    public DrawingBoard Drawings { get; } = new();

    /// <summary>"Do it for me". The card listens to it.</summary>
    public ControlAgent Control { get; }

    private readonly OpenRouterAnswerModel _model;
    private readonly AssemblyAITranscriber _assemblyAI;
    private readonly LocalVoiceServerClient _voiceServer;
    private readonly WindowsSpeechOutput _speech;
    private readonly WindowsScreenCapturer _capturer;
    private readonly OverlayPresenter _overlay;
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
    /// <summary>A short, safe line for the status bar ("No OpenRouter key yet" ...).</summary>
    public event Action<string>? Notice;

    /// <summary>Smaller than a question's screenshot: a step costs less, and names come from accessibility.</summary>
    private const int ControlScreenshotMaxDimension = 1024;

    /// <param name="developmentFolder">Where `dotnet run` was started; a .env there is imported once, then deleted.</param>
    public ThambiHost(string? developmentFolder = null)
    {
        Paths = new AppPaths();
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

        _model = new OpenRouterAnswerModel(Secrets);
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
        _voiceServer = new LocalVoiceServerClient();
        _speech = new WindowsSpeechOutput(_voiceServer, () => Settings.Current.VoiceSpeed, Log);
        _capturer = new WindowsScreenCapturer(Log);
        _overlay = new OverlayPresenter(Log);
        var device = new WindowsControlDevice(_capturer, ControlScreenshotMaxDimension, Log);
        Control = new ControlAgent(device, Log);
        _captions = new CaptionsPresenter(Log);
        _speech.CaptionChanged += caption => _captions.Show(Settings.Current.CaptionsEnabled ? caption : null);
        Control.Aiming += (point, label, capture) => _overlay.PointAt(
            new ResolvedPointTarget(0, new PointD((point.X - capture.MonitorBounds.X) / capture.Scale, (point.Y - capture.MonitorBounds.Y) / capture.Scale), label.Length == 0 ? null : label, null), capture);
        Pipeline = new AskPipeline(_capturer, new SkiaBusynessMapBuilder(), _model, _speech, _overlay, Library, Memory, Dictionary,
            Settings, this, Log, drawings: Drawings, control: ThambiFeatures.ComputerControl ? new ControlRunner(Control, _model, Settings) : null);

        _assemblyAI = new AssemblyAITranscriber(Secrets, log: Log);
        var transcriber = new TranscriberSelector(_assemblyAI, () => _assemblyAI.HasKey && !Settings.Current.QuestionSpeechOnDevice,
            new WindowsSpeechTranscriber(Log), Log);
        _microphone = new WasapiMicrophone(Log);
        Session = new PushToTalkSession(_microphone, transcriber, Pipeline, _speech, _overlay, Dictionary, Log);
        Session.TranscriptReady += text => QuestionHeard?.Invoke(text);
        Session.TypeQuestionRequested += () => OpenRequested?.Invoke(true);

        // Never AssemblyAI: dictation can run for minutes and that is billed by the minute.
        _dictation = new DictationSession(new WindowsSpeechTranscriber(Log), new WindowsTextTyper(device), Dictionary, () => Settings.Current.DictationCleanup,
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

        if (!_hook.IsInstalled) StartupProblem = "The keyboard shortcut could not be set up. Use the Ask box instead.";
        _ = WarmUpAsync();
    }

    /// <summary>Something the study window should say on opening (null when all is well).</summary>
    public string? StartupProblem { get; private set; }

    public bool HasOpenRouterKey => !string.IsNullOrWhiteSpace(Secrets.Read(SecretKind.OpenRouter));
    public bool HasAssemblyAIKey => _assemblyAI.HasKey;

    private async Task HandleSignalAsync(ShortcutSignal signal)
    {
        try
        {
            if (signal == ShortcutSignal.Pressed && !HasOpenRouterKey)
            {
                Notice?.Invoke("Add your OpenRouter key in Settings first.");
                return;
            }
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

    private async Task WarmUpAsync()
    {
        try
        {
            _speech.WarmUp();
            if (HasOpenRouterKey) await _model.WarmUpAsync().ConfigureAwait(false);
            if (_assemblyAI.HasKey && !Settings.Current.QuestionSpeechOnDevice) await _assemblyAI.PrefetchTokenAsync().ConfigureAwait(false);
        }
        catch (Exception error) { Log.Warn($"Warm-up failed: {error.GetType().Name}"); }
    }

    /// <summary>A typed question about the screen (the Ask box, or Ctrl + Alt + T).</summary>
    public Task<AskOutcome?> AskTypedAsync(string question) =>
        Prompts.PreparedTypedQuestion(question) is { } prepared ? Pipeline.AskAsync(prepared) : Task.FromResult<AskOutcome?>(null);

    void INotesPresenter.ShowNotes(string markdown) => NotesReady?.Invoke(markdown);

    public void Dispose()
    {
        Pipeline.Stop();
        Friends.Dispose();
        Focus.Dispose();
        _hook.Dispose();
        _tray.Dispose();
        _microphone.Dispose();
        _overlay.Dispose();
        _captions.Dispose();
        _speech.Dispose();
        _capturer.Dispose();
        _assemblyAI.Dispose();
        _voiceServer.Dispose();
        _model.Dispose();
        Log.Info("Thambi for Windows stopped");
    }
}
