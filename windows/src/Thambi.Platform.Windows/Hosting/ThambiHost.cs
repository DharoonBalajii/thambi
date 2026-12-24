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
using Thambi.Core.Study;
using Thambi.Core.Tray;
using Thambi.Core.Usage;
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
using Thambi.Services.Net;
using Thambi.Services.Practice;
using Thambi.Services.Social;
using Thambi.Services.Rendering;
using Thambi.Services.Security;
using Thambi.Services.Speech;
using Thambi.Services.Storage;
using Thambi.Services.Transcription;
using Thambi.Services.Usage;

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
    /// <summary>The one door every connection goes through.</summary>
    public NetworkGate Door { get; }
    /// <summary>When each kind of connection was last used, for the "What leaves this PC" page.</summary>
    public NetworkUseLog NetworkUses { get; }
    /// <summary>Private mode. Whatever turns on something it closes goes through here.</summary>
    public PrivateModeControl PrivateMode { get; }
    public FileTextStore Memory { get; }
    public FileTextStore Dictionary { get; }
    public StudyLibraryStore Library { get; }
    public PracticeStore Practice { get; }
    public PlanStore Plans { get; }
    /// <summary>The student's answers: mistakes and weak topics.</summary>
    public InsightsStore Insights { get; }
    public ConversationStore Conversations { get; }
    public NotesStore Notes { get; }
    public SampleSubject Sample { get; }
    /// <summary>Counts of every answer, for the Usage page.</summary>
    public UsageLog Usage { get; }
    public StudyProgressStore Progress { get; }
    public FocusTimer Focus { get; }
    /// <summary>Saved skills, routines and longer jobs.</summary>
    public SkillStore Skills { get; }
    /// <summary>Scanned pages and photos of notes read with AI, once the student has seen the cost.</summary>
    public PageReader Pages { get; }
    public FriendsStore Friends { get; }
    /// <summary>Online friends through the Thambi server: off until the student turns it on.</summary>
    public OnlineFriendsStore OnlineFriends { get; }
    public AskPipeline Pipeline { get; }
    public PushToTalkSession Session { get; }
    /// <summary>The drawing being shown. The drawing window listens to it.</summary>
    public DrawingBoard Drawings { get; } = new();

    /// <summary>"Do it for me". The card listens to it.</summary>
    public ControlAgent Control { get; }

    /// <summary>The switch "Thambi can see my screen". Whatever looks at the screen asks it. Only the
    /// student changes it, with a click in the tray menu or in Settings.</summary>
    public ScreenEyeControl Eye { get; }

    /// <summary>What the server says is left of today's questions and pictures.</summary>
    private readonly DailyAllowance _allowance = new();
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
        NetworkUses = new NetworkUseLog(Paths.NetworkUseFile, log: Log);
        Door = NetworkGate.ForApp(Settings, NetworkUses);
        // Read before anything that could look at the screen is made.
        Eye = new ScreenEyeControl(new ScreenEyeStorage(Secrets, Settings, Log), log: Log);
        Memory = new FileTextStore(Paths.MemoryFile, MemoryRules.FileHeader);
        Dictionary = new FileTextStore(Paths.DictionaryFile, DictionaryRules.FileHeader);
        Memory.CreateIfMissing();
        Dictionary.CreateIfMissing();

        var materialReader = new MaterialReader(new WindowsOcrEngine(Log));
        Library = new StudyLibraryStore(Paths.LibraryDirectory, Paths.NotesDirectory, materialReader,
            () => Settings.Current.MemorySubjects, meaning: null, log: Log);

        // Thambi Cloud is the only way answers are made, as on the Mac: the server holds the key.
        _model = new CloudAnswerModel(Secrets, () => CloudServer, allowance: _allowance, gate: Door);
        // The same model three times, so that the Usage page can tell the kinds of question apart.
        Usage = new UsageLog(Paths.UsageFile, Log);
        var spoken = new MeteredAnswerModel(_model, UsageKind.Spoken, Usage);
        var typed = new MeteredAnswerModel(_model, UsageKind.Typed, Usage);
        var practising = new MeteredAnswerModel(_model, UsageKind.Practice, Usage);
        Progress = new StudyProgressStore(Paths.PracticeDirectory, log: Log);
        Focus = new FocusTimer(Progress);
        Plans = new PlanStore(Paths.PracticeDirectory, practising, Library, materialReader, log: Log, progress: Progress);
        Insights = new InsightsStore(Paths.PracticeDirectory, Library, Plans, Log);
        string LanguageRule(bool answeringStudent) => Settings.Current.AnswerLanguage.Instruction(answeringStudent);
        Practice = new PracticeStore(Paths.PracticeDirectory, practising, Library, Log, Progress, Insights, LanguageRule);
        Practice.QuizAnswered += NoteQuizAnswered;
        Conversations = new ConversationStore(Paths.ConversationsDirectory, Settings, Log);
        Notes = new NotesStore(Library, Log);
        Sample = new SampleSubject(Paths.SampleDirectory, Library, Practice, Plans, Insights, Log);
        // Off until the student turns it on in Settings or on the Friends page.
        Friends = new FriendsStore(Paths.FriendsDirectory, new LanTransport(log: Log), () => Settings.Current.FriendsEnabled,
            enabled => Settings.Update(s => s with { FriendsEnabled = enabled }), Environment.UserName, Progress, Focus, Practice, Library, Log, Door);
        // The last drawing can be shared; a friend's drawing is read again here and never run as code.
        Drawings.Changed += isNew =>
        {
            if (isNew && Drawings.Drawing is { Source: { } source } drawing) Friends.LastDrawing = (drawing.Title, source);
        };
        Friends.DrawingRequested += source =>
        {
            if (DrawingParser.Parse(source) is { } drawing) Drawings.Show(drawing, buildsUp: false);
        };
        OnlineFriends = new OnlineFriendsStore(Paths.FriendsDirectory, Secrets, () => CloudServer, Settings, Log, gate: Door);
        PrivateMode = new PrivateModeControl(() => Settings.Current.PrivateModeText, text => Settings.Update(s => s with { PrivateModeText = text }));
        // Before anything that could send starts, further down.
        PrivateMode.Start(PrivateModeParts.For(this));
        var said = PrivateMode.Notice;
        StartupProblem = said;
        PrivateMode.Changed += () =>
        {
            var notice = PrivateMode.Notice;
            if (Interlocked.Exchange(ref said, notice) != notice && notice is not null) Notice?.Invoke(notice);
        };
        Skills = new SkillStore(Paths.PracticeDirectory, practising, Library, () => Settings.Current.StudyMode, Log, language: LanguageRule);
        Pages = new PageReader(Library, practising, new WindowsPagePictures(Log), Log);
        // Speech models are fetched by Thambi itself the first time (about 210 MB, once), so the
        // student installs nothing. Until they are here, the Windows voice and recogniser are used.
        _models = new LocalModelStore(Path.Combine(Paths.Root, "Models"), Log, gate: Door);
        _moonshine = new MoonshineTranscriber(() => SpeechEngine.IsAvailable ? _models.ReadyPath(LocalModels.Moonshine) : null, Log);
        _speech = new WindowsSpeechOutput(PocketVoiceIfReady, () => Settings.Current.VoiceSpeed, Log);
        _capturer = new WindowsScreenCapturer(Eye, Log, () => new PrivacyRules(Settings.Current.NeverCaptureApps, Settings.Current.LeaveOutPrivateWindows));
        _overlay = new OverlayPresenter(Log, () => Eye.IsClosed);
        _sketches = new SketchSurface(Eye, Log);
        var device = new WindowsControlDevice(_capturer, ControlScreenshotMaxDimension, Log);
        Control = new ControlAgent(device, Log, eye: Eye);
        _captions = new CaptionsPresenter(Log);
        _speech.CaptionChanged += caption => _captions.Show(Settings.Current.CaptionsEnabled ? caption : null);
        Control.Aiming += (point, label, capture) => _overlay.PointAt(
            new ResolvedPointTarget(0, new PointD((point.X - capture.MonitorBounds.X) / capture.Scale, (point.Y - capture.MonitorBounds.Y) / capture.Scale), label.Length == 0 ? null : label, null), capture);
        Pipeline = new AskPipeline(_capturer, new SkiaBusynessMapBuilder(), spoken, _speech, _overlay, Library, Memory, Dictionary,
            Settings, this, Log, drawings: Drawings, control: ThambiFeatures.ComputerControl ? new ControlRunner(Control, spoken, Settings) : null,
            sketches: _sketches, stamper: new SketchStamper(), eye: Eye, allowance: _allowance, typedModel: typed);

        _assemblyAI = new AssemblyAITranscriber(Secrets, log: Log, cloudServer: () => CloudServer, gate: Door);
        var windowsSpeech = new WindowsSpeechTranscriber(() => !PrivateMode.IsOn, () => Door.Used(NetworkDoor.Purpose.Speech), Log);
        var transcriber = new TranscriberSelector(_assemblyAI, () => _assemblyAI.CanListen && Door.IsOpen(NetworkDoor.Purpose.Speech),
            new OnDeviceTranscriber(_moonshine, windowsSpeech, log: Log), Log);
        _microphone = new WasapiMicrophone(Log);
        Session = new PushToTalkSession(_microphone, transcriber, Pipeline, _speech, _overlay, Dictionary, Log);
        Session.TranscriptReady += text => QuestionHeard?.Invoke(text);
        Session.CannotListen += text => Notice?.Invoke(text);
        Session.TypeQuestionRequested += () => OpenRequested?.Invoke(true);

        // Never AssemblyAI: dictation can run for minutes and that is billed by the minute.
        _dictationMicrophone = new WasapiMicrophone(Log);
        _dictation = new DictationSession(new OnDeviceTranscriber(_moonshine, windowsSpeech, _dictationMicrophone, Log),
            new WindowsTextTyper(device), Dictionary, () => Settings.Current.DictationCleanup,
            practising, _overlay, Pipeline.Stop, Log);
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

        _tray = new TrayIcon(TrayLookNow, TrayLines, Log);
        _tray.OpenRequested += () => OpenRequested?.Invoke(false);
        // The keys named in the tooltip can change too.
        Settings.Changed += _ => _tray.Refresh();
        Eye.Changed += EyeChanged;
        _tray.Refresh();   // an hour of "off" may have ended while the icon was being made

        if (OnlineFriends.IsEnabled) OnlineFriends.Start();
        // Only what the student set up, and only while Thambi is open.
        Skills.StartRoutines();
        if (!_hook.IsInstalled) StartupProblem = "The keyboard shortcut could not be set up. Use the Ask box instead.";
        _ = WarmUpAsync();
    }

    /// <summary>The tray icon: closed eyes, and why, while the screen is switched off.</summary>
    private TrayLook TrayLookNow() => Eye.IsClosed
        ? new TrayLook(ScreenEye.ClosedStatus, EyesClosed: true)
        : new TrayLook("Thambi: hold " + Settings.Shortcut.DisplayText() + " to ask", EyesClosed: false);

    /// <summary>The tray menu, asked for each time it opens. Each group stands between two separators.</summary>
    private IReadOnlyList<TrayMenuItem> TrayLines() =>
    [
        new TrayMenuItem("Open Thambi", () => OpenRequested?.Invoke(false)),
        TrayMenuItem.Separator,
        .. ScreenEyeTrayLines.For(Eye),
        new TrayMenuItem(Thambi.Core.Privacy.PrivateMode.Title, () => PrivateMode.SetOn(!PrivateMode.IsOn), IsTicked: PrivateMode.IsOn),
        TrayMenuItem.Separator,
        new TrayMenuItem("Quit Thambi", () => QuitRequested?.Invoke()),
    ];

    /// <summary>"Thambi can see my screen" was switched. When it went off, everything that came from looking
    /// at the screen goes: Thambi's marks, the student's own circles, a task in progress. The buddy flies
    /// home from what it was pointing at. An answer that is being spoken goes on, without pointing.</summary>
    private void EyeChanged()
    {
        _tray.Refresh();
        var isClosed = Eye.IsClosed;
        Log.Info(isClosed ? ScreenEye.ClosedStatus : ScreenEye.Title);
        if (!isClosed)
        {
            // Turned on by its own switch, in the tray menu or in Settings.
            PrivateMode.Opened(Thambi.Core.Privacy.PrivateMode.Item.ScreenEye);
            return;
        }
        _sketches.Drop();
        _overlay.ClearMarks();
        _overlay.ReturnToCursor();
        Control.Stop();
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
    /// <summary>Thambi's own speech model runs on this kind of PC.</summary>
    public bool CanHearByItself => SpeechEngine.IsAvailable;
    /// <summary>It is downloaded too. Until then Windows does the listening.</summary>
    public bool HearsByItself => _moonshine.IsReady;

    private async Task HandleSignalAsync(ShortcutSignal signal)
    {
        try
        {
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
            gate: Door, cancellationToken: cancellationToken).ConfigureAwait(false);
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
            _allowance.Forget();
            Settings.Update(s => s with { CloudAccountName = connected.Name, CloudAccountUsed = true });
            _ = WarmUpAsync();
            if (OnlineFriends.IsEnabled) OnlineFriends.Start();
        }
        return reply;
    }

    /// <summary>Today's limits for this PC's access token, or null when unknown.</summary>
    public async Task<ThambiCloud.DailyLimits?> DailyLimitsAsync()
    {
        var limits = await CloudAccount.DailyLimitsAsync(CloudServer, Secrets, gate: Door).ConfigureAwait(false);
        if (limits is not null) _allowance.Record(limits.QuestionsLeft, limits.PicturesLeft);
        return limits;
    }

    /// <summary>Signs out on this PC: forgets the access token and the username. The browser keeps
    /// its own Clerk sign-in until "Use another account" there.</summary>
    public void SignOut()
    {
        Secrets.Delete(SecretKind.ThambiCloud);
        _allowance.Forget();
        Settings.Update(s => s with { CloudAccountName = "", CloudAccountUsed = false });
        if (OnlineFriends.IsEnabled) OnlineFriends.Start();   // with no token it stops and says so
        Log.Info("Signed out of the Thambi account.");
    }

    /// <summary>Saves an access token pasted in Settings. It may be someone else's account, so the
    /// signed-in username is forgotten.</summary>
    public void SaveAccessToken(string token)
    {
        Secrets.Write(SecretKind.ThambiCloud, token);
        _allowance.Forget();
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
        // The screen switch goes with the keys, and must not save itself again.
        Eye.Forget();
        NetworkUses.Close();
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

    /// <summary>The guided start on Today ticks "answer a quiz question".</summary>
    private void NoteQuizAnswered()
    {
        if (Settings.Current.GuideDidQuiz) return;
        try { Settings.Update(s => s with { GuideDidQuiz = true }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Warn($"The guided start could not be saved: {error.GetType().Name}"); }
    }

    public void Dispose()
    {
        Pipeline.Stop();
        Eye.Dispose();
        // Before the data folder may be deleted: after this neither writes any more.
        Skills.Dispose();
        Pages.Dispose();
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
        // Last of those that write, and before the folder goes.
        Usage.Dispose();
        if (_eraseOnExit) { DeleteDataFolder(); return; }
        Log.Info("Thambi for Windows stopped");
    }
}
