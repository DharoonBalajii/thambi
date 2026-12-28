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
    private CancellationTokenSource? _live;

    public async Task PreviewVoiceAsync(CancellationToken token)
    {
        var settings = Settings.Current;
        using var preview = new WindowsSpeechOutput(PocketVoiceIfReady, () => settings.VoiceSpeed,
            Log, english: () => settings.EnglishVoice);
        const string line = "Let's take this one step at a time. There's no rush.";
        await preview.SpeakAsync([new(line, line, 0, null)], token);
    }

    public async Task RunVoiceAsync(bool neural, bool headset, bool localCheck, Action<VoiceField, string> update,
        CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        if (Interlocked.CompareExchange(ref _live, stop, null) != null) throw new InvalidOperationException();
        try
        {
            CancelBrowser();
            Pipeline.Stop();
            update(VoiceField.Status, "Checking local recognition…");
            if (await _models.EnsureAsync(LocalModels.Moonshine, stop.Token).ConfigureAwait(false) == null)
            {
                stop.Token.ThrowIfCancellationRequested();
                throw new IOException("Moonshine unavailable.");
            }
            _moonshine.WarmUp();
            var live = new LiveVoiceSession(Path.Combine(Paths.Root, "Models", "Live"), _model, _moonshine,
                Settings.Current.EnglishVoice, Settings.Current.VoiceSpeed);
            await live.RunAsync(neural, headset, localCheck, update, stop.Token).ConfigureAwait(false);
        }
        finally { Interlocked.CompareExchange(ref _live, null, stop); }
    }

    private void EndLive()
    {
        try { Volatile.Read(ref _live)?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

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
    public event Action<string, bool>? BrowserResult;
    private readonly object _browserGate = new();
    private CancellationTokenSource? _browserRequest;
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
        _speech = new WindowsSpeechOutput(PocketVoiceIfReady, () => Settings.Current.VoiceSpeed, Log,
            () => Settings.Current.AnswerLanguage, () => Settings.Current.EnglishVoice);
        _capturer = new WindowsScreenCapturer(Log, () => new PrivacyRules(Settings.Current.NeverCaptureApps, Settings.Current.LeaveOutPrivateWindows));
        _overlay = new OverlayPresenter(Log);
        _sketches = new SketchSurface(Log);
        var device = new WindowsControlDevice(_capturer, ControlScreenshotMaxDimension, Log);
        Control = new ControlAgent(device, Log);
        _captions = new CaptionsPresenter(Log);
        _speech.CaptionChanged += caption => _captions.Show(Settings.Current.CaptionsEnabled ? caption : null);
        Control.Aiming += (point, label, capture) => _overlay.PointExactlyAt(
            new ResolvedPointTarget(0, new PointD((point.X - capture.MonitorBounds.X) / capture.Scale, (point.Y - capture.MonitorBounds.Y) / capture.Scale), label.Length == 0 ? null : label, null), capture);
        Pipeline = new AskPipeline(_capturer, new SkiaBusynessMapBuilder(), _model, _speech, _overlay, Library, Memory, Dictionary,
            Settings, this, Log, drawings: Drawings, control: ThambiFeatures.ComputerControl ? new ControlRunner(Control, _model, Settings) : null,
            sketches: _sketches, stamper: new SketchStamper());

        _assemblyAI = new AssemblyAITranscriber(Secrets, log: Log, cloudServer: () => CloudServer);
        var transcriber = new TranscriberSelector(_assemblyAI, () => _assemblyAI.CanListen && !Settings.Current.QuestionSpeechOnDevice,
            new OnDeviceTranscriber(_moonshine, new WindowsSpeechTranscriber(Log), log: Log), Log);
        _microphone = new WasapiMicrophone(Log);
        Session = new PushToTalkSession(_microphone, transcriber, Pipeline, _speech, _overlay, Dictionary, Log);
        Session.MicrophoneUnavailable += () =>
        {
            _sketches.End();
            Notice?.Invoke("Cannot start the microphone. Check your input device and microphone access, or type in Ask.");
        };
        Session.TranscriptReady += text => QuestionHeard?.Invoke(text);
        Session.TypeQuestionRequested += () => OpenRequested?.Invoke(true);

        // Never AssemblyAI: dictation can run for minutes and that is billed by the minute.
        _dictationMicrophone = new WasapiMicrophone(Log);
        _dictation = new DictationSession(new OnDeviceTranscriber(_moonshine, new WindowsSpeechTranscriber(Log), _dictationMicrophone, Log),
            new WindowsTextTyper(device), Dictionary, () => Settings.Current.DictationCleanup,
            _model, _overlay, Pipeline.Stop, Log);
        _dictation.Status += text => Notice?.Invoke(text);

        _hook = new LowLevelKeyboardHook(Settings.Shortcut, Settings.Current.DictationShortcut, Log);
        _hook.BrowserQuestion += window => _ = AnswerBrowserAsync(window);
        _hook.BrowserShortcutEnabled = Settings.Current.BrowserAsk != false;
        _hook.DictationSignal += signal => { if (_live == null) _ = HandleDictationAsync(signal); };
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
        var dictationEnabled = Settings.Current.DictationShortcut != DictationShortcutOption.Off;
        Settings.Changed += updated =>
        {
            var enabled = updated.DictationShortcut != DictationShortcutOption.Off;
            if (enabled && !dictationEnabled) _ = EnsureDictationAsync();
            dictationEnabled = enabled;
            _hook.ChangeOption(updated.Shortcut, updated.DictationShortcut);
            _hook.BrowserShortcutEnabled = updated.BrowserAsk != false;
            if (updated.BrowserAsk != true) CancelBrowser();
            _overlay.Configure(updated);
            if (!updated.ControlEnabled) Control.Stop();
            if (!updated.CaptionsEnabled) _captions.Show(null);
        };
        _overlay.Configure(Settings.Current);

        _tray = new TrayIcon("Thambi: hold " + Settings.Shortcut.DisplayText() + " to ask");
        _tray.OpenRequested += () => OpenRequested?.Invoke(false);
        _tray.QuitRequested += () => QuitRequested?.Invoke();

        if (OnlineFriends.IsEnabled) OnlineFriends.Start();
        if (!_hook.IsInstalled) StartupProblem = "The keyboard shortcut could not be set up. Use the Ask box instead.";
        _ = WarmUpAsync();
    }

    /// <summary>Something the study window should say on opening (null when all is well).</summary>
    public string? StartupProblem { get; private set; }

    /// <summary>The Thambi server address in use (the built-in one; the saved one only in a build without it).</summary>
    public string CloudServer => ThambiCloud.ServerInUse(Settings.Current.CloudServer);
    /// <summary>The signed-in account's username, or null.</summary>
    public string? CloudAccountName => Settings.Current.CloudAccountName is { Length: > 0 } name && IsCloudReady ? name : null;
    /// <summary>True when a server address and an access token are saved, so questions can be asked.</summary>
    public bool IsCloudReady => _model.IsReady;
    public bool HasAssemblyAIKey => _assemblyAI.HasKey;

    private void CancelBrowser()
    {
        lock (_browserGate) _browserRequest?.Cancel();
    }

    private async Task AnswerBrowserAsync(IntPtr window)
    {
        using var request = new CancellationTokenSource();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        lock (_browserGate)
        {
            if (_browserRequest != null) return;
            _browserRequest = request;
        }
        var thinking = false;
        try
        {
            if (Settings.Current.BrowserAsk == false) return;
            EndLive();
            if (!IsCloudReady || Settings.Current.BrowserAsk != true)
            {
                BrowserResult?.Invoke((IsCloudReady ? "" : "Sign in to Thambi Cloud. ") +
                    "Under Shortcut, choose ‘Answer the visible question’, then press Ctrl + Enter on the page.", true);
                return;
            }
            if (Control.IsRunning || Pipeline.IsAnswerInProgress)
            {
                BrowserResult?.Invoke("Press Escape to stop the current task before asking about the browser.", false);
                return;
            }
            thinking = true;
            _overlay.SetStatus(BuddyStatus.Thinking);
            var text = await BrowserQuestion.AnswerAsync(_model, token => _capturer.CaptureBrowserAsync(window, token),
                Settings.CoachingInstructions, deadline.Token).ConfigureAwait(false);
            if (!request.IsCancellationRequested) BrowserResult?.Invoke(text, false);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (OperationCanceledException) { BrowserResult?.Invoke("The browser question timed out. Try again.", false); }
        catch (Exception error)
        {
            Log.Warn($"Browser answer failed: {error.GetType().Name}");
            BrowserResult?.Invoke(error is CloudAnswerException cloud ? cloud.UserMessage :
                "Could not get an answer. Check your network and try again.", false);
        }
        finally
        {
            lock (_browserGate) _browserRequest = null;
            if (thinking && !Pipeline.IsAnswerInProgress) _overlay.SetStatus(BuddyStatus.Idle);
        }
    }

    private async Task HandleSignalAsync(ShortcutSignal signal)
    {
        try
        {
            if (signal == ShortcutSignal.Escape) EndLive();
            if (_live != null && signal != ShortcutSignal.Escape) return;
            if (signal is ShortcutSignal.Escape or ShortcutSignal.Pressed) CancelBrowser();
            if (signal == ShortcutSignal.Pressed && !IsCloudReady)
            {
                Notice?.Invoke("Sign in to Thambi in Settings first.");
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
    public bool CanTranscribeRecording => _moonshine.IsReady;

    public Task<string> TranscribeRecordingAsync(string path, IProgress<int> progress, CancellationToken token) =>
        LectureReader.ReadAsync(path, _moonshine, progress, token);

    public string SpeechModelStatus()
    {
        if (!SpeechEngine.IsAvailable) return "Using Windows speech on this device.";
        string Status(LocalModel model) => _models.ReadyPath(model) is null ? "pending" : "ready";
        return $"Voice (98 MB) · {Status(LocalModels.PocketVoice)}     Recognition (111 MB) · {Status(LocalModels.Moonshine)}";
    }

    public event Action? SpeechDownloadsFinished;
    public event Action<LocalModel, double> SpeechDownloadProgress
    {
        add => _models.Progress += value;
        remove => _models.Progress -= value;
    }

    public async Task FetchSpeechModelsAsync()
    {
        if (!SpeechEngine.IsAvailable) { Log.Info("This build has no on-device speech engine; the Windows voice and recogniser are used."); return; }
        try
        {
            await _models.EnsureAsync(LocalModels.Moonshine).ConfigureAwait(false);
            await _models.EnsureAsync(LocalModels.PocketVoice).ConfigureAwait(false);
        }
        catch (Exception error) { Log.Warn($"Fetching speech models failed: {error.GetType().Name}"); }
        finally { SpeechDownloadsFinished?.Invoke(); }
    }

    private async Task EnsureDictationAsync()
    {
        if (!SpeechEngine.IsAvailable) return;
        try { await _models.EnsureAsync(LocalModels.Moonshine).ConfigureAwait(false); }
        catch (Exception error) { Log.Warn($"Recognition download failed: {error.GetType().Name}"); }
        finally { SpeechDownloadsFinished?.Invoke(); }
    }

    private async Task WarmUpAsync()
    {
        // Reading local notes and drawing should not start downloads or load a neural voice.
        if (!IsCloudReady)
        {
            if (Settings.Current.DictationShortcut != DictationShortcutOption.Off) await EnsureDictationAsync().ConfigureAwait(false);
            return;
        }
        _ = FetchSpeechModelsAsync();
        try
        {
            if (!Settings.Current.LowPower) _speech.WarmUp();
            if (IsCloudReady) await _model.WarmUpAsync().ConfigureAwait(false);
            if (_assemblyAI.HasKey && !Settings.Current.QuestionSpeechOnDevice) await _assemblyAI.PrefetchTokenAsync().ConfigureAwait(false);
        }
        catch (Exception error) { Log.Warn($"Warm-up failed: {error.GetType().Name}"); }
    }

    /// <summary>Signs in with a Thambi account in the browser and saves the access token.
    /// <paramref name="invite"/> and <paramref name="username"/> only for a new account.
    /// A second sign-in, or <see cref="CancelSignIn"/>, stops one that is still waiting (it then
    /// throws <see cref="OperationCanceledException"/>).</summary>
    public async Task<ThambiCloud.AccountReply> SignInAsync(string? invite, string? username)
    {
        var cancel = new CancellationTokenSource();
        Interlocked.Exchange(ref _signIn, cancel)?.Cancel();
        try { return await SignInCoreAsync(invite, username, cancel.Token).ConfigureAwait(false); }
        finally
        {
            Interlocked.CompareExchange(ref _signIn, null, cancel);
            cancel.Dispose();
        }
    }

    private CancellationTokenSource? _signIn;

    /// <summary>Stops a sign-in that is waiting for the browser.</summary>
    public void CancelSignIn()
    {
        try { Volatile.Read(ref _signIn)?.Cancel(); } catch (ObjectDisposedException) { /* it just finished */ }
    }

    private async Task<ThambiCloud.AccountReply> SignInCoreAsync(string? invite, string? username, CancellationToken cancellationToken)
    {
        var current = Settings.Current;
        var oldToken = current.CloudAccountUsed ? null : Secrets.Read(SecretKind.ThambiCloud);
        var reply = await CloudAccount.SignInAsync(CloudServer, invite, username, oldToken, Secrets,
            page => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })?.Dispose(),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        Log.Info(reply switch
        {
            ThambiCloud.AccountReply.Connected { IsNewAccount: true } => "Account sign-in: new account.",
            ThambiCloud.AccountReply.Connected => "Account sign-in: connected.",
            ThambiCloud.AccountReply.NeedsInvite => "Account sign-in: needs an invite.",
            ThambiCloud.AccountReply.SignInAgain => "Account sign-in: the server asked to sign in again.",
            _ => "Account sign-in: did not finish.",
        });
        if (reply is ThambiCloud.AccountReply.Connected connected)
        {
            Settings.Update(s => s with { CloudAccountName = connected.Name, CloudAccountUsed = true });
            _ = WarmUpAsync();
            if (OnlineFriends.IsEnabled) OnlineFriends.Start();
        }
        return reply;
    }

    /// <summary>Today's limits for this PC's access token, or null when unknown.</summary>
    public Task<ThambiCloud.DailyLimits?> DailyLimitsAsync() => CloudAccount.DailyLimitsAsync(CloudServer, Secrets);

    /// <summary>Signs out on this PC: forgets the access token and the username. The browser keeps
    /// its own Clerk sign-in until "Use another account" there.</summary>
    public void SignOut()
    {
        Secrets.Delete(SecretKind.ThambiCloud);
        Settings.Update(s => s with { CloudAccountName = "", CloudAccountUsed = false });
        if (OnlineFriends.IsEnabled) OnlineFriends.Start();   // with no token it stops and says so
        Log.Info("Signed out of the Thambi account.");
    }

    /// <summary>Saves an access token pasted in Settings. It may be someone else's account, so the
    /// signed-in username is forgotten.</summary>
    public void SaveAccessToken(string token)
    {
        Secrets.Write(SecretKind.ThambiCloud, token);
        Settings.Update(s => s with { CloudAccountName = "", CloudAccountUsed = false });
        _ = WarmUpAsync();
        if (OnlineFriends.IsEnabled) OnlineFriends.Start();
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
        CancelBrowser();
        EndLive();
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
