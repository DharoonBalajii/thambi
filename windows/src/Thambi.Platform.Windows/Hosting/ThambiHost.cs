using System.Globalization;
using Thambi.Core;
using Thambi.Core.Cloud;
using Thambi.Core.Ask;
using Thambi.Core.Audio;
using Thambi.Core.ComputerControl;
using Thambi.Core.Dictation;
using Thambi.Core.Drawing;
using Thambi.Core.Input;
using Thambi.Core.Library;
using Thambi.Core.Memory;
using Thambi.Core.Notes;
using Thambi.Core.Pointing;
using Thambi.Core.Privacy;
using Thambi.Core.Speech;
using Thambi.Core.Study;
using Thambi.Core.Sync;
using Thambi.Core.Tray;
using Thambi.Core.Usage;
using Thambi.Platform.Windows.Audio;
using Thambi.Platform.Windows.Capture;
using Thambi.Platform.Windows.ComputerControl;
using Thambi.Platform.Windows.Input;
using Thambi.Platform.Windows.Interop;
using Thambi.Platform.Windows.Ocr;
using Thambi.Platform.Windows.Overlay;
using Thambi.Platform.Windows.Printing;
using Thambi.Platform.Windows.Security;
using Thambi.Platform.Windows.Shell;
using Thambi.Platform.Windows.Speech;
using Thambi.Services.Ai;
using Thambi.Services.Ask;
using Thambi.Services.Cloud;
using Thambi.Services.Diagnostics;
using Thambi.Services.Lecture;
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
    /// <summary>Files and folders being added. It goes on while another page is open.</summary>
    public LibraryImport Import { get; }
    public PracticeStore Practice { get; }
    public PlanStore Plans { get; }
    /// <summary>The student's answers: mistakes and weak topics.</summary>
    public InsightsStore Insights { get; }
    public ConversationStore Conversations { get; }
    /// <summary>Seals conversations and friends' messages on the disk.</summary>
    private readonly SealedFiles _sealed;
    public NotesStore Notes { get; }
    /// <summary>The note being written. It is kept here and not on the page, so no page can lose it.</summary>
    public NoteDesk Desk { get; }
    /// <summary>Explaining by voice on the Practice page.</summary>
    public SpokenAnswer Voice { get; }
    public SampleSubject Sample { get; }
    /// <summary>Counts of every answer, for the Usage page.</summary>
    public UsageLog Usage { get; }
    /// <summary>How long the student waited, for the Usage page.</summary>
    public TimingStore Timings { get; }
    public StudyProgressStore Progress { get; }
    public FocusTimer Focus { get; }
    /// <summary>The daily reminder. The app shows it: Windows' notifications come with the Windows App SDK.</summary>
    public StudyReminder Reminder { get; }
    /// <summary>The microphones connected to this PC.</summary>
    public MicrophoneDevices Microphones { get; }
    /// <summary>Saved skills, routines and longer jobs.</summary>
    public SkillStore Skills { get; }
    /// <summary>Scanned pages and photos of notes read with AI, once the student has seen the cost.</summary>
    public PageReader Pages { get; }
    /// <summary>The concept map of each subject that has one.</summary>
    public ConceptMapStore ConceptMaps { get; }
    /// <summary>Spoken revisions of files: it has them written, keeps them as notes and reads them aloud.</summary>
    public RevisionStore Revisions { get; }
    /// <summary>"Lecture to notes": the recorder behind the lecture page. Only the student starts it.</summary>
    public LectureRecorder Lecture { get; }
    public FriendsStore Friends { get; }
    /// <summary>Online friends through the Thambi server: off until the student turns it on.</summary>
    public OnlineFriendsStore OnlineFriends { get; }
    /// <summary>"Send to my phone": off until the student turns it on. Its switch goes through <see cref="PrivateMode"/>.</summary>
    public PhoneSync PhoneSync { get; }
    public AskPipeline Pipeline { get; }
    public PushToTalkSession Session { get; }
    /// <summary>The conversation on the Ask page. It is here so that it outlives the page.</summary>
    public StudyChatSession Chat { get; }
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
    private readonly WasapiMicrophone _pageMicrophone;
    private readonly WasapiMicrophone _lectureMicrophone;
    private PocketVoice? _pocketVoice;
    private readonly object _voiceGate = new();
    private readonly WindowsSpeechOutput _speech;
    /// <summary>The same voice, for whatever Thambi says: it remembers the last answer, for "say that again".</summary>
    private readonly RememberingSpeech _voice;
    private readonly WindowsScreenCapturer _capturer;
    private readonly OverlayPresenter _overlay;
    private readonly SketchSurface _sketches;
    private readonly WasapiMicrophone _microphone;
    private readonly BargeInMonitor _bargeIn;
    private readonly LowLevelKeyboardHook _hook;
    private readonly DictationSession _dictation;
    private readonly CaptionsPresenter _captions;
    private int _captionCount;
    private readonly TrayIcon _tray;

    /// <summary>Notes the user asked for ("write down the key points"), to show in the study window.</summary>
    public event Action<string>? NotesReady;
    /// <summary>The tray icon was clicked, or Ctrl + Alt + T asked for the typed-question box.</summary>
    public event Action<bool>? OpenRequested;
    public event Action? QuitRequested;
    /// <summary>The line about the lecture in the tray menu was clicked.</summary>
    public event Action? LectureRequested;
    /// <summary>"Open my notes": the page, by its tag in the study window.</summary>
    public event Action<string>? PageRequested;
    /// <summary>The transcript of a spoken question, just before it is asked.</summary>
    public event Action<string>? QuestionHeard;
    /// <summary>A short, safe line for the status bar ("Set up Thambi Cloud first" ...).</summary>
    public event Action<string>? Notice;
    /// <summary>Why a question got no answer, for the status bar. Null once there is a newer question.</summary>
    public event Action<string?>? QuestionProblem;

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
        Import = new LibraryImport(Library, Log);

        // Thambi Cloud is the only way answers are made, as on the Mac: the server holds the key.
        _model = new CloudAnswerModel(Secrets, () => CloudServer, allowance: _allowance, gate: Door);
        // The same model three times, so that the Usage page can tell the kinds of question apart.
        Usage = new UsageLog(Paths.UsageFile, Log);
        Timings = new TimingStore(Paths.TimingsFile, Log);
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
        _sealed = new SealedFiles(Paths, new ConversationKeyFile(Paths.ConversationKeyFile, new AccountProtection(), Log), Log);
        Conversations = new ConversationStore(Paths.ConversationsDirectory, Settings, Log, _sealed);
        Notes = new NotesStore(Library, Log, RecycleBin.Send);
        Desk = new NoteDesk(Notes, Log);
        Sample = new SampleSubject(Paths.SampleDirectory, Library, Practice, Plans, Insights, Log);
        // Off until the student turns it on in Settings or on the Friends page.
        Friends = new FriendsStore(Paths.FriendsDirectory, new LanTransport(log: Log), () => Settings.Current.FriendsEnabled,
            enabled => Settings.Update(s => s with { FriendsEnabled = enabled }), Environment.UserName, Progress, Focus, Practice, Library, Log, Door, _sealed, startsLater: true);
        // The last drawing can be shared; a friend's drawing is read again here and never run as code.
        Drawings.Changed += isNew =>
        {
            if (isNew && Drawings.Drawing is { Source: { } source } drawing) Friends.LastDrawing = (drawing.Title, source);
        };
        Friends.DrawingRequested += source =>
        {
            if (DrawingParser.Parse(source) is { } drawing) Drawings.Show(drawing, buildsUp: false);
        };
        OnlineFriends = new OnlineFriendsStore(Paths.FriendsDirectory, Secrets, () => CloudServer, Settings, Log, gate: Door, files: _sealed);
        PrivateMode = new PrivateModeControl(() => Settings.Current.PrivateModeText, text => Settings.Update(s => s with { PrivateModeText = text }));
        // Before anything that could send starts, further down.
        PrivateMode.Start(PrivateModeParts.For(this));
        var said = PrivateMode.Notice;
        StartupProblem = said ?? (Friends.WereSetAside || OnlineFriends.WereSetAside ? "Some saved messages could not be opened. They were kept in Thambi's folder." : null);
        // Conversations and friends' messages that an older version left open.
        _ = Task.Run(_sealed.SealOldFiles);
        PrivateMode.Changed += () =>
        {
            var notice = PrivateMode.Notice;
            if (Interlocked.Exchange(ref said, notice) != notice && notice is not null) Notice?.Invoke(notice);
        };
        Skills = new SkillStore(Paths.PracticeDirectory, practising, Library, () => Settings.Current.StudyMode, Log, language: LanguageRule);
        Pages = new PageReader(Library, practising, new WindowsPagePictures(Log), Log);
        PhoneSync = new PhoneSync(Paths, Secrets, () => CloudServer, Settings, Practice, Plans, Progress, Library,
            switchTo: open => PrivateMode.Set(Thambi.Core.Privacy.PrivateMode.Item.PhoneSync, open), delete: RecycleBin.Send, log: Log, gate: Door);
        PhoneSync.Stopped += problem => Notice?.Invoke(PhoneSyncWords.TextOf(problem));
        PhoneSync.IsNoteBeingEdited = Desk.IsEditing;
        // Speech models are fetched by Thambi itself the first time (about 210 MB, once), so the
        // student installs nothing. Until they are here, the Windows voice and recogniser are used.
        _models = new LocalModelStore(SpeechModelsFolder, Log, gate: Door);
        _moonshine = new MoonshineTranscriber(() => SpeechEngine.IsAvailable ? _models.ReadyPath(LocalModels.Moonshine) : null, Log);
        _speech = new WindowsSpeechOutput(PocketVoiceIfReady, () => Settings.Current.VoiceSpeed * _voice!.Pace, Log);
        _voice = new RememberingSpeech(_speech);
        _capturer = new WindowsScreenCapturer(Eye, Log, () => new PrivacyRules(Settings.Current.NeverCaptureApps, Settings.Current.LeaveOutPrivateWindows));
        _overlay = new OverlayPresenter(Log, () => Eye.IsClosed);
        _overlay.SetMarkOptions(Settings.MarkOptions);
        _sketches = new SketchSurface(Eye, Log, canUseShift: () => !Settings.Shortcut.HoldsShift());
        var device = new WindowsControlDevice(_capturer, ControlScreenshotMaxDimension, Log);
        Control = new ControlAgent(device, Log, eye: Eye);
        _captions = new CaptionsPresenter(Log);
        _speech.CaptionChanged += caption =>
        {
            Interlocked.Increment(ref _captionCount);
            _captions.Show(Settings.Current.CaptionsEnabled ? caption : null);
        };
        Microphones = new MicrophoneDevices(Log);
        _bargeIn = new BargeInMonitor(Microphones, () => Settings.Current, Log);
        _speech.CaptionChanged += VoiceSays;
        _speech.CaptionChanged += caption => { if (caption is not null) Timings.Reached(TimedStep.FirstSound); };
        Control.Aiming += (point, label, capture) => _overlay.PointAt(
            new ResolvedPointTarget(0, new PointD((point.X - capture.MonitorBounds.X) / capture.Scale, (point.Y - capture.MonitorBounds.Y) / capture.Scale), label.Length == 0 ? null : label, null), capture);
        Pipeline = new AskPipeline(_capturer, new SkiaBusynessMapBuilder(), spoken, _voice, _overlay, Library, Memory, Dictionary,
            Settings, this, Log, drawings: Drawings, control: ThambiFeatures.ComputerControl ? new ControlRunner(Control, spoken, Settings) : null,
            sketches: _sketches, stamper: new SketchStamper(), eye: Eye, allowance: _allowance, typedModel: typed, textLines: new WindowsTextLines(), times: Timings);
        Pipeline.AnswerBrokeOff += reason =>
        {
            QuestionProblem?.Invoke(reason);
            // The study window may be closed, so it is on the screen too, where captions are.
            _ = SayOnScreenAsync(reason, TimeSpan.FromSeconds(4));
        };

        // Before anything is looked at or sent: what needs no AI is done here.
        var localReplies = new LocalReplies(Settings, Focus, _voice.LastSaid, new LocalReplies.Hands
        {
            Stop = Pipeline.Stop,
            ClearMarks = () => { _sketches.Drop(); _overlay.ClearMarks(); },
            OpenPage = page => PageRequested?.Invoke(page),
            Say = words => Pipeline.SayHereAsync(words, _voice.SpeakAsync),
            SayAgain = (words, pace) => Pipeline.SayHereAsync(words, (chunks, token) => _voice.SpeakAgainAsync(chunks, pace, token)),
            Remember = Pipeline.RememberHere,
            Done = () => QuestionProblem?.Invoke(null),
        }, log: Log);
        Chat = new StudyChatSession(Pipeline.StudyChatAsync, AskTypedAsync, Pipeline.Stop, Settings, Library, Conversations, materialReader,
            new WindowsPagePictures(Log), log: Log, command: localReplies.TryAsync);

        _assemblyAI = new AssemblyAITranscriber(Secrets, log: Log, cloudServer: () => CloudServer, gate: Door);
        var windowsSpeech = new WindowsSpeechTranscriber(() => !PrivateMode.IsOn && HasAgreed, () => Door.Used(NetworkDoor.Purpose.Speech), Log);
        var transcriber = new TranscriberSelector(_assemblyAI, () => _assemblyAI.CanListen && Door.IsOpen(NetworkDoor.Purpose.Speech),
            new OnDeviceTranscriber(_moonshine, windowsSpeech, log: Log), Log);
        _microphone = NewMicrophone();
        Session = new PushToTalkSession(_microphone, transcriber, Pipeline, _voice, _overlay, Dictionary, Log, Timings, localReplies.TryAsync, localReplies.Knows);
        Session.TranscriptReady += text =>
        {
            QuestionProblem?.Invoke(null);
            QuestionHeard?.Invoke(text);
        };
        Session.CannotListen += text => QuestionProblem?.Invoke(text);
        Session.TypeQuestionRequested += () => OpenRequested?.Invoke(true);
        _pageMicrophone = NewMicrophone();
        Voice = new SpokenAnswer(_pageMicrophone, transcriber, Dictionary, Pipeline.Stop, Log,
            whyNot: () => Lecture.IsRecording ? LectureRecorder.NoQuestionsNow : null);

        // Never AssemblyAI: dictation can run for minutes and that is billed by the minute.
        _dictationMicrophone = NewMicrophone();
        _dictation = new DictationSession(new OnDeviceTranscriber(_moonshine, windowsSpeech, _dictationMicrophone, Log),
            new WindowsTextTyper(device), Dictionary, () => Settings.Current.DictationCleanup,
            practising, _overlay, Pipeline.Stop, Log);
        _dictation.Status += text => Notice?.Invoke(text);

        _models.Progress += (model, fraction) =>
        {
            if (model == LocalModels.Moonshine) HearingDownloadChanged(fraction);
        };
        _models.Ended += model =>
        {
            if (model == LocalModels.Moonshine) HearingDownloadChanged(-1);
        };
        _lectureMicrophone = NewMicrophone();
        Lecture = new LectureRecorder(_lectureMicrophone, _moonshine, new LectureSeal(), practising, Library, Paths.PracticeDirectory,
            Paths.LectureSoundDirectory, LanguageRule, () => new StayAwake(Log), () => (long)NativeMethods.GetTickCount64(), () => HasAgreed, Log);

        ConceptMaps = new ConceptMapStore(Paths.ConceptMapsDirectory, practising, Library, Practice, Drawings, Monitors.ReduceMotion, Log, LanguageRule);
        Revisions = new RevisionStore(Paths.RevisionsFile, practising, Library, Notes, Practice, _speech, new RevisionSurroundings
        {
            EndAnswer = () => { if (Pipeline.IsAnswerInProgress) Pipeline.Stop(); },
            IsBusy = () => Pipeline.IsAnswerInProgress || Session.IsListening || Voice.IsListening || _dictation.IsListening,
            WhyNot = () => Lecture.IsRecording ? RevisionStore.NotInALecture : null,
        }, Log);
        Lecture.Changed += () => { if (Lecture.IsRecording) Revisions.Pause(); };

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
        // Escape while drawing takes the last stroke back, instead of cancelling the question.
        _hook.EscapeWhileHeld = _sketches.TakeBack;
        _hook.IsPageFollowed = () => _overlay.FollowsPageKeys;
        _hook.Signal += signal => _ = HandleSignalAsync(signal);
        Settings.Changed += updated =>
        {
            _hook.ChangeOption(updated.Shortcut, updated.DictationShortcut);
            _overlay.SetVisible(updated.ShowBuddy);
            _overlay.SetMarkOptions(updated.Marks);
            if (!updated.ControlEnabled) Control.Stop();
            if (!updated.CaptionsEnabled) _captions.Show(null);
            if (!updated.InterruptByTalking) _bargeIn.Stop();
        };
        PrivateMode.Changed += () => { if (PrivateMode.IsOn) _bargeIn.Stop(); };
        _overlay.SetVisible(Settings.Current.ShowBuddy);

        _tray = new TrayIcon(TrayLookNow, TrayLines, Log);
        Timings.StartReached(StartStep.Icon);
        _tray.OpenRequested += () => OpenRequested?.Invoke(false);
        // The keys named in the tooltip can change too.
        Settings.Changed += _ => _tray.Refresh();
        Eye.Changed += EyeChanged;
        Lecture.Changed += _tray.Refresh;
        _tray.Refresh();   // an hour of "off" may have ended while the icon was being made

        if (!_hook.IsInstalled) StartupProblem = "The keyboard shortcut could not be set up. Use the Ask box instead.";
        // Sends nothing, so it does not wait for the agreement.
        Reminder = new StudyReminder(Settings, Practice, Plans, Focus, Log);
        if (HasAgreed) StartWhatSends();
    }

    /// <summary>Whether the student has agreed to the privacy policy in use now. Until then Thambi sends
    /// nothing: the door is shut, the shortcuts open the study window instead of listening, and
    /// nothing that would send by itself has started.</summary>
    public bool HasAgreed => Door.HasAgreed;

    /// <summary>The student agreed. Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>
    /// when that can't be saved, and then nothing has changed.</summary>
    public void Agree()
    {
        if (HasAgreed) return;
        Settings.Update(s => s with { AcceptedLegalVersion = ThambiPrivacy.CurrentVersion });
        CrashReports.SetEnabled(Door.IsOpen(NetworkDoor.Purpose.CrashReports));
        StartWhatSends();
    }

    /// <summary>Everything that connects without being asked each time (crash reports start in App.xaml.cs).
    /// Nothing here is waited for: the window comes first.</summary>
    private void StartWhatSends()
    {
        _ = Task.Run(StartFriends);
        if (OnlineFriends.IsEnabled) OnlineFriends.Start();
        PhoneSync.Start();
        // Only what the student set up, and only while Thambi is open.
        Skills.StartRoutines();
        // Looks for the speech engine and its models on the disk.
        _ = Task.Run(WarmUpAsync);
    }

    private void StartFriends()
    {
        try { Friends.StartIfOn(); }
        catch (Exception error) { Log.Warn($"Friends could not start: {error.GetType().Name}"); }
    }

    /// <summary>The tray icon: closed eyes, and why, while the screen is switched off. A microphone that is on is said first.</summary>
    private TrayLook TrayLookNow() =>
        Lecture.IsRecording ? new TrayLook(LectureTrayLines.Status, Eye.IsClosed)
        : Eye.IsClosed ? new TrayLook(ScreenEye.ClosedStatus, EyesClosed: true)
        : new TrayLook("Thambi: hold " + Settings.Shortcut.DisplayText() + " to ask", EyesClosed: false);

    /// <summary>The tray menu, asked for each time it opens. Each group stands between two separators.</summary>
    private IReadOnlyList<TrayMenuItem> TrayLines() =>
    [
        new TrayMenuItem("Open Thambi", () => OpenRequested?.Invoke(false)),
        TrayMenuItem.Separator,
        .. LectureTrayLines.For(Lecture, () => LectureRequested?.Invoke()),
        TrayMenuItem.Separator,
        .. MarkLines(),
        TrayMenuItem.Separator,
        .. ScreenEyeTrayLines.For(Eye),
        new TrayMenuItem(Thambi.Core.Privacy.PrivateMode.Title, () => PrivateMode.SetOn(!PrivateMode.IsOn), IsTicked: PrivateMode.IsOn),
        TrayMenuItem.Separator,
        new TrayMenuItem("Quit Thambi", () => QuitRequested?.Invoke()),
    ];

    /// <summary>Only while Thambi's marks are on the screen.</summary>
    private IEnumerable<TrayMenuItem> MarkLines()
    {
        if (!_overlay.IsShowingMarks) yield break;
        yield return new TrayMenuItem($"Clear marks ({PushToTalkShortcut.ClearMarksShortcutDisplayText})", _overlay.ClearMarks);
        if (_overlay.CanSaveMarks) yield return new TrayMenuItem("Save as picture", () => _ = SaveMarksAsync());
    }

    /// <summary>"Save as picture": the screenshot of the question with the marks that are on the screen, kept
    /// among the student's notes. Only on a click, and never by looking at the screen again.</summary>
    private async Task SaveMarksAsync()
    {
        var saved = 0;
        try
        {
            var marked = await _overlay.MarksToSaveAsync().ConfigureAwait(false);
            // Sorts by time, and can stand in a file name.
            var title = "Marked screen " + DateTime.Now.ToString("yyyy-MM-dd HH.mm", CultureInfo.InvariantCulture);
            foreach (var screen in marked.Screens)
            {
                if (await Task.Run(() => MarkPainter.Picture(screen, marked.Options, marked.IncreaseContrast)).ConfigureAwait(false) is not { } png) continue;
                await Library.SavePictureAsync(title, png).ConfigureAwait(false);
                saved++;
            }
        }
        catch (Exception error) { Log.Warn($"A marked screen could not be saved: {error.GetType().Name}"); }
        Log.Info($"Marked screens saved: {saved}");
        var line = saved > 0 ? "Saved in your library, under Notes" : "It couldn't be saved";
        Notice?.Invoke(line);
        // The study window may be closed, so it is said on the screen too, where captions are.
        await SayOnScreenAsync(line, TimeSpan.FromSeconds(4)).ConfigureAwait(false);
    }

    /// <summary>One sentence where captions are, for a moment. When something else is said there meanwhile,
    /// that stays.</summary>
    private async Task SayOnScreenAsync(string line, TimeSpan time)
    {
        var count = Interlocked.Increment(ref _captionCount);
        _captions.Show(line);
        await Task.Delay(time).ConfigureAwait(false);
        if (Volatile.Read(ref _captionCount) == count) _captions.Show(null);
    }

    /// <summary>"Thambi can see my screen" was switched. When it went off, everything that came from looking
    /// at the screen goes: Thambi's marks, the student's own circles, a task in progress. The buddy flies
    /// home from what it was pointing at. An answer that is being spoken goes on, without pointing.</summary>
    private void EyeChanged()
    {
        _tray.Refresh();
        var isClosed = Eye.IsClosed;
        _overlay.EyesChanged();
        Log.Info(isClosed ? ScreenEye.ClosedStatus : ScreenEye.Title);
        if (!isClosed)
        {
            // Turned on by its own switch, in the tray menu or in Settings.
            PrivateMode.Opened(Thambi.Core.Privacy.PrivateMode.Item.ScreenEye);
            return;
        }
        Pipeline.DropEarlyLook();
        _sketches.Drop();
        _overlay.ClearMarks();
        _overlay.ReturnToCursor();
        Control.Stop();
    }

    /// <summary>A microphone that follows the choice in Settings. It opens with Start and closes with Stop.</summary>
    public WasapiMicrophone NewMicrophone() => new(Microphones, () => Settings.Current, Log);

    /// <summary>Would "Interrupt by talking" work with the sound devices in use now? Opens no microphone.</summary>
    public Task<BargeInSound> CheckInterruptByTalkingAsync() => _bargeIn.CheckAsync();

    /// <summary>A page of Windows' own settings: "notifications", "privacy-microphone". False when it would not open.</summary>
    public bool OpenWindowsSettings(string page) => Start("ms-settings:" + page);

    /// <summary>The voice starts a sentence, or stops (null). While it speaks, the student may talk over
    /// it; with the voice, the microphone closes.</summary>
    private void VoiceSays(string? sentence)
    {
        if (sentence is null)
        {
            _bargeIn.Stop();
            return;
        }
        if (!BargeInRules.MayOpen(Settings.Current.InterruptByTalking, PrivateMode.IsOn, isSpeaking: true, Session.IsListening)) return;
        _bargeIn.Start(() =>
        {
            Log.Info("The student talked over the answer.");
            Pipeline.Stop();
        });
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
    /// <summary>The downloaded models that Thambi hears and speaks with on this PC.</summary>
    public string SpeechModelsFolder => Path.Combine(Paths.Root, "Models");
    /// <summary>Thambi's own speech model runs on this kind of PC.</summary>
    public bool CanHearByItself => SpeechEngine.IsAvailable;
    /// <summary>It is downloaded too. Until then Windows does the listening.</summary>
    public bool HearsByItself => _moonshine.IsReady;
    /// <summary>What <see cref="FetchHearingAsync"/> downloads, once.</summary>
    public static long HearingDownloadBytes => LocalModels.Moonshine.Bytes;
    /// <summary>How far the download of the speech model is, from 0 to 1. Null when it isn't running.</summary>
    public double? HearingDownload
    {
        get
        {
            var fraction = Volatile.Read(ref _hearingDownload);
            return fraction < 0 ? null : fraction;
        }
    }
    private double _hearingDownload = -1;
    /// <summary><see cref="HearingDownload"/> or <see cref="HearsByItself"/> may have changed. Comes from any thread.</summary>
    public event Action? HearingChanged;

    private void HearingDownloadChanged(double fraction)
    {
        Volatile.Write(ref _hearingDownload, fraction);
        HearingChanged?.Invoke();
    }

    /// <summary>Fetches the speech model, or waits for the download that is running already. False when it could not be had.</summary>
    public async Task<bool> FetchHearingAsync()
    {
        try { return await _models.EnsureAsync(LocalModels.Moonshine).ConfigureAwait(false) is not null; }
        finally { HearingDownloadChanged(-1); }
    }

    /// <summary>The keys of a shortcut that listens, held during a lecture. Null once they are let go.</summary>
    private object? _heldInLecture;

    /// <summary>A shortcut that listens is held during a lecture. It isn't said aloud: that would be in the lecture.</summary>
    private async Task SayLectureIsRunningAsync(string text)
    {
        // Ctrl + Alt + T begins with the same keys, and so do shortcuts of other programs.
        var hold = new object();
        Volatile.Write(ref _heldInLecture, hold);
        await Task.Delay(400).ConfigureAwait(false);
        if (Volatile.Read(ref _heldInLecture) != hold) return;
        Notice?.Invoke(text);
        // Over whatever app is in front, also when captions are off: nothing else would show that the keys were noticed.
        await SayOnScreenAsync(text, TimeSpan.FromSeconds(6)).ConfigureAwait(false);
    }

    private async Task HandleSignalAsync(ShortcutSignal signal)
    {
        try
        {
            // Before the agreement the keys open the page that asks for it. Nothing is recorded.
            if (!HasAgreed)
            {
                if (signal is ShortcutSignal.Pressed or ShortcutSignal.TypeQuestion) OpenRequested?.Invoke(false);
                return;
            }
            if (signal == ShortcutSignal.TurnsPage)
            {
                await _overlay.PageKeyPressedAsync().ConfigureAwait(false);
                return;
            }
            if (signal != ShortcutSignal.Pressed) Volatile.Write(ref _heldInLecture, null);
            else if (Lecture.IsRecording)
            {
                await SayLectureIsRunningAsync(LectureRecorder.NoQuestionsNow).ConfigureAwait(false);
                return;
            }
            if (signal == ShortcutSignal.Pressed && !IsCloudReady)
            {
                QuestionProblem?.Invoke("Sign in to Thambi in Settings first.");
                return;
            }
            // Draw while talking: while the keys are held, a drag marks part of the screen.
            if (signal == ShortcutSignal.Pressed && Settings.Current.DrawWhileTalking) _sketches.Begin();
            else if (signal is ShortcutSignal.Released or ShortcutSignal.Cancelled or ShortcutSignal.TypeQuestion) _sketches.End();
            // Holding the keys for Ctrl + Alt + X opened the drawing too. The student wants a clear screen.
            else if (signal == ShortcutSignal.ClearMarks) _sketches.Drop();
            var handled = Session.Handle(signal);
            // The connection is opened while the student talks or types, not after. The microphone comes first.
            if (signal is ShortcutSignal.Pressed or ShortcutSignal.TypeQuestion) _ = _model.WarmUpAsync();
            await handled.ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Log.Warn($"Push-to-talk {signal} failed: {error.GetType().Name}");
        }
    }

    private async Task HandleDictationAsync(ShortcutSignal signal)
    {
        if (!HasAgreed)
        {
            if (signal == ShortcutSignal.Pressed) OpenRequested?.Invoke(false);
            return;
        }
        try
        {
            if (signal != ShortcutSignal.Pressed) Volatile.Write(ref _heldInLecture, null);
            else if (Lecture.IsRecording)
            {
                await SayLectureIsRunningAsync(LectureRecorder.NoTypingNow).ConfigureAwait(false);
                return;
            }
            await _dictation.Handle(signal).ConfigureAwait(false);
        }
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

    /// <summary>Fetches the speech models in the background, one after the other, if they aren't here yet,
    /// and tries again later when that fails.</summary>
    private async Task FetchSpeechModelsAsync()
    {
        if (!SpeechEngine.IsAvailable) { Log.Info("This build has no on-device speech engine; the Windows voice and recogniser are used."); return; }
        try { await _models.FetchAllAsync([LocalModels.PocketVoice, LocalModels.Moonshine]).ConfigureAwait(false); }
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
            // It may be another account now: a run finds out which.
            PhoneSync.Sync(PhoneSyncReason.Launch);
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
        PhoneSync.Sync(PhoneSyncReason.Launch);   // the same
        Log.Info("Signed out of the Thambi account.");
    }

    /// <summary>Deletes the student's Thambi account and everything Thambi Cloud keeps with it, then signs out
    /// here. The library, notes, flashcards, plans and conversations on this PC stay.</summary>
    public async Task<PhoneSyncAccountDeletion> DeleteAccountAsync()
    {
        var result = await PhoneSync.DeleteAccountAsync().ConfigureAwait(false);
        if (result.Problem is not null) return result;
        Log.Info("The Thambi account was deleted.");
        try
        {
            SignOut();
            // The server has forgotten the friends already. This forgets them here, and without a token it asks nobody.
            await OnlineFriends.LeaveAndForgetAsync(evenIfOffline: true).ConfigureAwait(false);
        }
        // Whatever goes wrong here, the account is gone, and the student must not read anything else.
        catch (Exception error) { Log.Warn($"Signing out after deleting the account failed: {error.GetType().Name}"); }
        return result;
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
        PhoneSync.Sync(PhoneSyncReason.Launch);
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

    /// <summary>A link the student clicked in an answer or a document, in their own browser. Only a web page
    /// over https: an answer comes from an AI, and any other kind of address could start a program.</summary>
    /// <returns>False when it was not opened.</returns>
    public bool OpenWebPage(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps || page.UserInfo.Length > 0) return false;
        return Start(page.AbsoluteUri);
    }

    /// <summary>Windows' own page where programs are allowed to use the microphone.</summary>
    public bool OpenMicrophoneSettings() => OpenWindowsSettings("privacy-microphone");

    private bool Start(string address)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            Log.Warn($"Windows could not open an address: {error.GetType().Name}");
            return false;
        }
    }

    /// <summary>
    /// A note as an A4 PDF. Made off the calling thread; the page then writes it where the student
    /// chose. Nothing leaves this PC for it.
    /// </summary>
    /// <param name="markdown">The whole note, with its title as the first line (<see cref="NotesStore.Document"/>).</param>
    public static Task<byte[]> NoteAsPdfAsync(string markdown, string title) => Task.Run(() =>
    {
        using var shaper = new WindowsWordShaper();
        return NotePdf.Make(markdown, title, shaper);
    });

    private bool _eraseOnExit;

    /// <summary>"Erase everything" was chosen: nothing is saved any more, also not a note being written.</summary>
    public bool IsErasing => _eraseOnExit;

    /// <summary>
    /// Opens a study file in the program the student uses for it. Only kinds of file that are shown and
    /// not run, so a click can't start anything. False when it can't be opened.
    /// </summary>
    public bool OpenInUsualProgram(string path) =>
        StudyLibrary.MayOpenInProgram(Path.GetExtension(path)) && File.Exists(path) && Start(path);

    /// <summary>Opens a link of a note in the browser or the mail program. Other kinds of link are left alone.</summary>
    public bool OpenNoteLink(string link) => NotesMarkdown.IsSafeLink(link) && Start(link);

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
        Chat.Stop();
        Pipeline.Stop();
        Control.Stop();
        ConceptMaps.Stop();
        Revisions.StopWriting();
        Revisions.Stop();
        Friends.SetEnabled(false);
        Lecture.Forget();
        // It waits for what is being written just now, which must not hold up the window.
        await Task.Run(PhoneSync.Dispose).ConfigureAwait(false);
        // The screen switch goes with the keys, and must not save itself again. Nor may a conversation.
        Eye.Forget();
        NetworkUses.Close();
        _sealed.Forget();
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
    /// <param name="failed">Gets the reason when there is no answer.</param>
    private Task<AskOutcome?> AskTypedAsync(string question, Action<string> failed)
    {
        QuestionProblem?.Invoke(null);
        Timings.Began(TimedKind.Typed);
        // Those pictures belong to a question that was spoken.
        Pipeline.DropEarlyLook();
        return Prompts.PreparedTypedQuestion(question) is { } prepared ? Pipeline.AskAsync(prepared, failed: failed) : Task.FromResult<AskOutcome?>(null);
    }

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
        // First: it keeps what is written of an answer that is on its way.
        Chat.Dispose();
        Pipeline.Stop();
        Reminder.Dispose();
        _bargeIn.Dispose();
        Eye.Dispose();
        // Before the data folder may be deleted: after this none of them writes any more.
        Skills.Dispose();
        Pages.Dispose();
        ConceptMaps.Dispose();
        Revisions.Dispose();
        PhoneSync.Dispose();
        Import.Stop();
        // Writes down the last words of a lecture that is being recorded, so before the speech model goes.
        Lecture.Dispose();
        Friends.Dispose();
        OnlineFriends.Dispose();
        _sealed.Finish();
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
        _pageMicrophone.Dispose();
        _lectureMicrophone.Dispose();
        Microphones.Dispose();
        _moonshine.Dispose();
        lock (_voiceGate) _pocketVoice?.Dispose();
        _models.Dispose();
        _model.Dispose();
        // Last of those that write, and before the folder goes.
        Usage.Dispose();
        Timings.Dispose();
        if (_eraseOnExit) { DeleteDataFolder(); return; }
        Log.Info("Thambi for Windows stopped");
    }
}
