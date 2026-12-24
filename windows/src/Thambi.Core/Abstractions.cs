using Thambi.Core.Ai;
using Thambi.Core.Input;
using Thambi.Core.Library;
using Thambi.Core.Marks;
using Thambi.Core.Pointing;
using Thambi.Core.Speech;

namespace Thambi.Core;

// The seams between the portable core and the world. Thambi.Platform.Windows and Thambi.Services
// implement these; the unit tests implement them with fakes.

/// <summary>Takes one screenshot of every monitor, the cursor's monitor first, with Thambi's own windows left out.</summary>
public interface IScreenCapturer
{
    Task<IReadOnlyList<ScreenCapture>> CaptureAllAsync(int maxDimension, CancellationToken cancellationToken);
}

/// <summary>Builds the busy-areas map from a screenshot (decoding the JPEG is not the core's job).</summary>
public interface IBusynessMapBuilder
{
    ScreenBusynessMap? Build(ScreenCapture capture);
}

public sealed record AnswerResult(string Text, TokenUsage Usage);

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
    void Stop();
    /// <summary>Start loading the voice while the user is still talking.</summary>
    void WarmUp();
    /// <summary>The sentence just started (for captions), or null when the voice stops.</summary>
    event Action<string?>? CaptionChanged;
}

public enum BuddyStatus { Idle, Listening, Thinking, Speaking }

/// <summary>The click-through layer over the screen: mascot, arrow, label and marks.</summary>
public interface IOverlayPresenter
{
    void SetStatus(BuddyStatus status);
    void SetListeningLevel(double level);
    void PointAt(ResolvedPointTarget target, ScreenCapture capture);
    void ShowMark(ScreenMark mark, ScreenCapture capture);
    void ClearMarks();
    /// <summary>The answer is over: the mascot goes back beside the cursor (or hides).</summary>
    void ReturnToCursor();
}

/// <summary>Finds passages in the student's library. Searching is local and free.</summary>
public interface IStudyLibrarySearch
{
    bool IsEmpty { get; }
    Task<(IReadOnlyList<StudySource> Sources, bool IsRelevant)> FindSourcesAsync(string question, string? subject, int limit, CancellationToken cancellationToken);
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
