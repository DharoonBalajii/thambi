using Thambi.Core.Ai;
using Thambi.Core.Input;
using Thambi.Core.Library;
using Thambi.Core.Marks;
using Thambi.Core.Pointing;
using Thambi.Core.Speech;

namespace Thambi.Core;

// The seams between the portable core and the world. Thambi.Platform.Windows and Thambi.Services
// implement these; the unit tests implement them with fakes.

/// <summary>Takes screenshots of monitors, with Thambi's own windows left out.</summary>
public interface IScreenCapturer
{
    /// <summary>One of every monitor, the cursor's monitor first.</summary>
    Task<IReadOnlyList<ScreenCapture>> CaptureAllAsync(int maxDimension, CancellationToken cancellationToken);
    /// <summary>Only of these, each named by its place, and in their order. One that can't be taken is left out.</summary>
    Task<IReadOnlyList<ScreenCapture>> CaptureAsync(IReadOnlyList<RectD> monitors, int maxDimension, CancellationToken cancellationToken);
    /// <summary>Where the monitors are now. Looks at none of them.</summary>
    ScreenPlaces Places();
}

/// <summary>The student's monitors at one moment.</summary>
/// <param name="Monitors">Each in physical virtual-screen pixels, as in <see cref="ScreenCapture.MonitorBounds"/>.</param>
/// <param name="WithPointer">The one with the mouse pointer, counted from 0.</param>
public sealed record ScreenPlaces(IReadOnlyList<RectD> Monitors, int? WithPointer);

/// <summary>Builds the busy-areas map from a screenshot (decoding the JPEG is not the core's job).</summary>
public interface IBusynessMapBuilder
{
    ScreenBusynessMap? Build(ScreenCapture capture);
}

public sealed record AnswerResult(string Text, TokenUsage Usage)
{
    /// <summary>The answer reached the most it may be long, so it stops in the middle (<see cref="Ask.CutOffAnswer"/>).</summary>
    public bool WasCutOff { get; init; }
}

/// <summary>Streams one answer from the model, through Thambi Cloud (an Anthropic-style messages API).</summary>
public interface IAnswerModel
{
    Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? onTextChunk, CancellationToken cancellationToken);
}

/// <summary>
/// Speaks chunks in order. Each chunk's <see cref="SpeechChunk.OnStartedSpeaking"/> fires the
/// moment the voice starts it (that is when the arrow moves). The task completes when the last
/// chunk has been spoken, or is cancelled.
/// </summary>
public interface ISpeechOutput
{
    Task SpeakAsync(IReadOnlyList<SpeechChunk> chunks, CancellationToken cancellationToken);
    /// <summary>The same for an answer that is still arriving: the voice begins with the first chunk, and is
    /// quiet when the next one is not there yet. A voice that can't do that speaks once it has them all.</summary>
    async Task SpeakAsItComesAsync(IAsyncEnumerable<SpeechChunk> chunks, CancellationToken cancellationToken)
    {
        var all = new List<SpeechChunk>();
        await foreach (var chunk in chunks.WithCancellation(cancellationToken).ConfigureAwait(false)) all.Add(chunk);
        await SpeakAsync(all, cancellationToken).ConfigureAwait(false);
    }
    void Stop();
    /// <summary>Start loading the voice while the user is still talking.</summary>
    void WarmUp();
    /// <summary>The sentence just started (for captions), or null when the voice stops.</summary>
    event Action<string?>? CaptionChanged;
}

public enum BuddyStatus { Idle, Listening, Thinking, Speaking }

/// <summary>The layer over the screen: mascot, arrow, label and marks. The mouse goes through it.</summary>
public interface IOverlayPresenter
{
    void SetStatus(BuddyStatus status);
    void SetListeningLevel(double level);
    void PointAt(ResolvedPointTarget target, ScreenCapture capture);
    /// <summary>The answer is over: the mascot goes back beside the cursor (or hides), once he has finished
    /// a mark he is drawing.</summary>
    void ReturnToCursor();

    // Marks. For each question, in this order: MarksForQuestionAsync, ExpectMarks, ShowMark for each mark as
    // the voice reaches it, and AnswerEnded, AnswerStopped or AnswerInterrupted however the answer ends.

    /// <summary>Marks of earlier answers are on the screen.</summary>
    bool IsShowingMarks { get; }
    /// <summary>What is in front now, read without looking at the screen. Null when nothing can be said.</summary>
    MarkPage? PageInFront();
    /// <summary>A question with its pictures, before it is sent. Decides what happens to the marks of earlier
    /// answers, and gives the line about those that are left, or null.
    /// <paramref name="maps"/> may be empty when no marks are showing.
    /// <paramref name="looksAgain"/>: the same question goes once more, with more monitors.</summary>
    Task<string?> MarksForQuestionAsync(IReadOnlyList<ScreenCapture> captures, IReadOnlyList<ScreenBusynessMap?> maps, MarkPage? page, bool looksAgain = false);
    /// <summary>The answer has this many marks.</summary>
    void ExpectMarks(int count);
    /// <summary>The voice has reached a mark. <paramref name="withBuddy"/>: the mascot flies over and draws it.</summary>
    void ShowMark(ScreenMark mark, ScreenBusynessMap? layoutMap, bool withBuddy);
    /// <summary>The voice has said everything: marks stay for as long as the student chose.</summary>
    void AnswerEnded();
    /// <summary>Escape, or Stop: marks that only stay for a few seconds go at once.</summary>
    void AnswerStopped();
    /// <summary>The student talks again: marks stay as they would have after the last word.</summary>
    void AnswerInterrupted();
    /// <summary>Takes every mark off the screen.</summary>
    void ClearMarks();
}

/// <summary>Finds the lines of text in a question's own picture, so a mark can be moved onto the line it
/// means (<see cref="MarkSnapping"/>). On this PC, and only their places: the words are not kept.</summary>
public interface ITextLineFinder
{
    /// <summary>In the monitor's logical units, from its top left.</summary>
    Task<IReadOnlyList<RectD>> FindAsync(ScreenCapture capture, CancellationToken cancellationToken);
}

/// <summary>Finds passages in the student's library. Searching is local and free.</summary>
public interface IStudyLibrarySearch
{
    bool IsEmpty { get; }
    /// <param name="dropsWeakOnes">Leaves out passages far weaker than the best (<see cref="StudyLibrary.WithoutWeakMatches"/>).</param>
    Task<(IReadOnlyList<StudySource> Sources, bool IsRelevant)> FindSourcesAsync(string question, string? subject, int limit, CancellationToken cancellationToken, bool dropsWeakOnes = false);
    /// <summary>The kept-in-memory subject text for this scope or these sources, or null.</summary>
    string? SubjectMemoryFor(string? scope, IReadOnlyList<StudySource> sources);
}

/// <summary>A small text file the user can open and edit (memory.txt, dictionary.txt).</summary>
public interface ITextFileStore
{
    string Load();
    void Save(string contents);
}

/// <summary>Settings the ask flow reads on every question (so a change applies at once).</summary>
public interface IAskSettings
{
    StudyMode StudyMode { get; }
    /// <summary>"auto", or a fixed model id.</summary>
    string SelectedModel { get; }
    PushToTalkShortcutOption Shortcut { get; }
    /// <summary>How Thambi marks the screen (Settings, "Highlighting").</summary>
    MarkOptions MarkOptions => MarkOptions.Usual;
}

/// <summary>Where written notes and drafts go (the study window's notes box).</summary>
public interface INotesPresenter
{
    void ShowNotes(string markdown);
}

/// <summary>
/// The app's log. Callers log counts, labels and timings, never transcripts, answers, passages or
/// keys (the Mac logs a little more; the Windows build is stricter because logs are easy to share).
/// </summary>
public interface IThambiLog
{
    void Info(string message);
    void Warn(string message);
}

public sealed class NullLog : IThambiLog
{
    public static readonly NullLog Instance = new();
    public void Info(string message) { }
    public void Warn(string message) { }
}

/// <summary>Microphone audio, already converted to 16 kHz mono s16le.</summary>
public interface IMicrophone
{
    event Action<byte[]>? AudioAvailable;
    event Action<double>? LevelChanged;
    void Start();
    void Stop();
}

/// <summary>One push-to-talk utterance being turned into text.</summary>
public interface ITranscriptionSession : IAsyncDisposable
{
    /// <summary>16 kHz mono s16le audio. Sessions that listen to the microphone themselves ignore it.</summary>
    void SendAudio(byte[] pcm);
    /// <summary>The words heard until now, while the student may still be talking. Empty when this one only
    /// knows at the end.</summary>
    string HeardSoFar => "";
    /// <summary>The keys were let go: wait for the final text.</summary>
    Task<string> FinishAsync(CancellationToken cancellationToken);
}

public interface ITranscriber
{
    Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken cancellationToken);
}

public enum SecretKind
{
    /// <summary>A key older versions read. Nothing does now; kept so "Erase everything" removes one left behind.</summary>
    OpenRouter,
    AssemblyAI,
    /// <summary>The Thambi Cloud access token ("thb_...").</summary>
    ThambiCloud,
    /// <summary>This PC's online-friends private key (base64). Never leaves the PC.</summary>
    ChatIdentity,
    /// <summary>The switch "Thambi can see my screen" (Privacy/ScreenEye.cs). No secret: it is kept here
    /// because a settings file is easier for something else to change.</summary>
    ScreenEye,
}

/// <summary>What the secret store said about one secret: there, not there, or could not be asked.
/// Code that would make a new secret (the chat key) must only do so on <see cref="Missing"/>.</summary>
public abstract record SecretLookup
{
    public sealed record Found(string Value) : SecretLookup;
    public sealed record NotFound : SecretLookup;
    public sealed record Unavailable(int Code) : SecretLookup;
    public static readonly SecretLookup Missing = new NotFound();
}

/// <summary>An error whose message is written for the student (a fixed sentence, never AI text or a key).</summary>
public interface IUserFacingError
{
    string UserMessage { get; }
}

/// <summary>A question the server refused.</summary>
public interface IRefusedQuestion
{
    /// <summary>Refused only because today's pictures are used up: the same question without them works.</summary>
    bool IsOnlyThePictures { get; }
}

/// <summary>
/// Where API keys live: Windows Credential Manager on Windows (the Mac uses the Keychain).
/// Keys are never logged, printed or written anywhere else.
/// </summary>
public interface ISecretStore
{
    string? Read(SecretKind kind);
    void Write(SecretKind kind, string value);
    void Delete(SecretKind kind);
    SecretLookup Lookup(SecretKind kind) => Read(kind) is { Length: > 0 } value ? new SecretLookup.Found(value) : SecretLookup.Missing;
}

/// <summary>On-device text recognition for scanned pages and photos of notes.</summary>
public interface IOcrEngine
{
    Task<string?> RecognizeImageFileAsync(string path, CancellationToken cancellationToken);
    /// <summary>Renders one PDF page (1-based) and reads its text. Null when the page cannot be rendered.</summary>
    Task<string?> RecognizePdfPageAsync(string path, int pageNumber, CancellationToken cancellationToken);
}

/// <summary>Optional sentence vectors for meaning search (none on Windows yet; see ARCHITECTURE.md).</summary>
public interface IMeaningEncoder
{
    IReadOnlyList<float[]> Encode(IReadOnlyList<string> texts);
}
