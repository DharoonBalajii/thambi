using System.Text.Json;
using Thambi.Core;
using Thambi.Core.Study;
using Thambi.Services.Lecture;
using Thambi.Services.Library;

namespace Thambi.Services.Tests;

/// <summary>Made-up sound: words of 0.4 seconds with 0.1 seconds between them. Only how loud it is matters.</summary>
internal static class LectureSound
{
    public static byte[] Of(double seconds, double level)
    {
        var pcm = new byte[(int)Math.Round(seconds * LectureCutter.SampleRate) * 2];
        for (var index = 0; index < pcm.Length / 2; index++)
        {
            var sample = (short)Math.Round((index % 2 == 0 ? level : -level) * 32767);
            pcm[index * 2] = (byte)sample;
            pcm[index * 2 + 1] = (byte)(sample >> 8);
        }
        return pcm;
    }

    /// <summary>A sentence, and the pause after it.</summary>
    public static byte[] Sentence(double seconds)
    {
        var sound = new List<byte>();
        for (var word = 0; word < (int)Math.Round(seconds * 2); word++)
        {
            sound.AddRange(Of(0.4, 0.1));
            sound.AddRange(Of(0.1, 0.01));
        }
        sound.AddRange(Of(0.5, 0.001));
        return [.. sound];
    }
}

/// <summary>Turns every byte around, so a test can tell a closed piece from an open one.</summary>
internal sealed class TurningSeal : ILectureSeal
{
    public bool IsBroken { get; set; }
    public byte[] Close(byte[] sound) => IsBroken ? throw new IOException("full") : sound.Select(value => (byte)~value).ToArray();
    public byte[] Open(byte[] closed) => closed.Select(value => (byte)~value).ToArray();
}

public class LectureQueueTests
{
    private static LecturePiece Piece(int number, double seconds = 1) => new(number, LectureSound.Of(seconds, 0.1), seconds);

    [Fact]
    public void WhatDoesNotFitInMemoryWaitsClosedAndIsDeletedWhenRead()
    {
        using var folder = new TempFolder();
        var sound = folder.File("Lecture");
        var queue = new LectureQueue(sound, new TurningSeal(), NullLog.Instance);
        for (var number = 0; number < 5; number++) Assert.Equal(LectureQueue.Outcome.Added, queue.Add(Piece(number)));
        Assert.Equal(5, queue.Seconds, 6);
        Assert.Equal(3, Directory.GetFiles(sound).Length);
        // On the disk it is not the sound itself.
        Assert.NotEqual(Piece(2).Pcm, File.ReadAllBytes(Directory.GetFiles(sound).Order().First()));

        for (var number = 0; number < 5; number++)
        {
            var piece = queue.Take()!;
            Assert.Equal(number, piece.Start);
            Assert.Equal(Piece(number).Pcm, piece.Pcm);
            Assert.Equal(Math.Min(3, 4 - number), Directory.GetFiles(sound).Length);
        }
        queue.Complete();
        Assert.Null(queue.Take());
        Assert.Equal(0, queue.Seconds);
        Assert.Equal(0, queue.LostSeconds);
    }

    [Fact]
    public void AFullDiskAndAPcThatIsTooSlowAreSaid()
    {
        using var folder = new TempFolder();
        var seal = new TurningSeal { IsBroken = true };
        var queue = new LectureQueue(folder.File("Lecture"), seal, NullLog.Instance);
        queue.Add(Piece(0));
        queue.Add(Piece(1));
        Assert.Equal(LectureQueue.Outcome.CannotStore, queue.Add(Piece(2)));
        var behind = new LectureQueue(folder.File("Lecture"), new TurningSeal(), NullLog.Instance) { MostSeconds = 4 };
        for (var number = 0; number < 4; number++) Assert.Equal(LectureQueue.Outcome.Added, behind.Add(Piece(number)));
        Assert.Equal(LectureQueue.Outcome.TooFarBehind, behind.Add(Piece(4)));
        behind.Abandon();
        Assert.Empty(Directory.GetFiles(folder.File("Lecture")));
    }

    [Fact]
    public void ADamagedPieceIsLeftOutAndTheRestGoesOn()
    {
        using var folder = new TempFolder();
        var sound = folder.File("Lecture");
        var queue = new LectureQueue(sound, new TurningSeal(), NullLog.Instance);
        for (var number = 0; number < 4; number++) queue.Add(Piece(number));
        File.Delete(Directory.GetFiles(sound).Order().First());
        queue.Complete();
        var starts = new List<double>();
        while (queue.Take() is { } piece) starts.Add(piece.Start);
        Assert.Equal(new double[] { 0, 1, 3 }, starts);
        Assert.Equal(1, queue.LostSeconds, 6);
    }

    [Fact]
    public void WhatACrashLeftBehindIsSwept()
    {
        using var folder = new TempFolder();
        var sound = folder.File("Lecture");
        LectureQueue.Sweep(sound, NullLog.Instance); // nothing there yet
        var queue = new LectureQueue(sound, new TurningSeal(), NullLog.Instance);
        for (var number = 0; number < 4; number++) queue.Add(Piece(number));
        LectureQueue.Sweep(sound, NullLog.Instance);
        Assert.False(Directory.Exists(sound));
    }
}

public sealed class LectureRecorderTests : IDisposable
{
    private sealed class FakeMicrophone : IMicrophone
    {
        public event Action<byte[]>? AudioAvailable;
        public event Action<double>? LevelChanged;
        public bool IsRunning { get; private set; }
        public bool IsMissing { get; set; }
        public int Starts { get; private set; }
        public void Start()
        {
            if (IsMissing) throw new InvalidOperationException("no microphone");
            Starts++;
            IsRunning = true;
        }
        public void Stop() => IsRunning = false;

        /// <summary>In buffers of a tenth of a second, like the real one.</summary>
        public void Say(byte[] sound)
        {
            for (var at = 0; at < sound.Length; at += 3_200) AudioAvailable?.Invoke(sound[at..Math.Min(at + 3_200, sound.Length)]);
            LevelChanged?.Invoke(0.5);
        }
    }

    private sealed class Awake(LectureRecorderTests test) : IDisposable
    {
        public void Dispose() => Interlocked.Decrement(ref test._awake);
    }

    private sealed class Ears(LectureRecorderTests test) : IDisposable
    {
        public void Dispose() => Interlocked.Decrement(ref test._ears);
    }

    private readonly TempFolder _folder = new();
    private readonly FakeMicrophone _microphone = new();
    private readonly TurningSeal _seal = new();
    private readonly ManualResetEventSlim _mayHear = new(initialState: true);
    private readonly StudyLibraryStore _library;
    private int _awake;
    private int _ears;
    private int _heard;
    private long _now = 1_000_000;

    public LectureRecorderTests() => _library = new StudyLibraryStore(_folder.File("Library"), _folder.File("Notes"), new MaterialReader(), () => []);

    public void Dispose()
    {
        _mayHear.Set();
        _folder.Dispose();
    }

    private string DraftFile => _folder.File(Path.Combine("Practice", "lecture-draft.json"));
    private string SoundFolder => _folder.File("Lecture");

    private LectureRecorder Open(IAnswerModel? model = null, bool canHear = true, Func<float[], string>? recognise = null) =>
        new(_microphone, () => canHear, recognise ?? Recognise, _seal, model ?? new AnsweringModel((_, _) => "notes"), _library,
            _folder.File("Practice"), SoundFolder, _ => "\n(language rule)",
            () => { Interlocked.Increment(ref _awake); return new Awake(this); }, () => Volatile.Read(ref _now), TimeProvider.System, null,
            () => { Interlocked.Increment(ref _ears); return new Ears(this); });

    private string Recognise(float[] samples)
    {
        _mayHear.Wait();
        return $"Sentence {Interlocked.Increment(ref _heard)}.";
    }

    private void Later(long milliseconds) => Interlocked.Add(ref _now, milliseconds);

    /// <summary>The words are written down on another thread.</summary>
    private static void Until(Func<bool> condition) => Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(20)), "It took too long.");

    private static void UntilDone(LectureRecorder recorder) => Until(() => recorder.State.Phase == LecturePhase.Idle);

    // ---------------------------------------------------------------- recording

    [Fact]
    public async Task ALectureIsWrittenDownPieceByPieceAndBecomesANote()
    {
        using var recorder = Open();
        recorder.Describe("Operating systems", " Deadlock ");
        await recorder.StartAsync();
        Assert.Equal(LecturePhase.Recording, recorder.State.Phase);
        Assert.True(recorder.IsRecording && _microphone.IsRunning);
        Assert.Equal(1, _awake);

        _microphone.Say(LectureSound.Sentence(15));
        Until(() => recorder.State.Segments.Count == 1);
        // Saved at once, in the Mac's own format, with the mark that it is not over.
        Until(() => File.Exists(DraftFile));
        using (var draft = JsonDocument.Parse(File.ReadAllText(DraftFile)))
        {
            Assert.Equal("Deadlock", draft.RootElement.GetProperty("title").GetString());
            Assert.Equal("Sentence 1.", draft.RootElement.GetProperty("segments")[0].GetProperty("text").GetString());
            Assert.Equal(0, draft.RootElement.GetProperty("segments")[0].GetProperty("start").GetDouble());
            Assert.False(draft.RootElement.TryGetProperty("notes", out _));
            Assert.True(draft.RootElement.GetProperty("isRecording").GetBoolean());
        }

        _microphone.Say(LectureSound.Sentence(5));
        await recorder.StopAsync();
        UntilDone(recorder);
        var state = recorder.State;
        Assert.Equal(["Sentence 1.", "Sentence 2."], state.Segments.Select(segment => segment.Text));
        Assert.InRange(state.Segments[1].Start, 15, 15.5);
        Assert.Equal(21, recorder.Elapsed, 3);
        Assert.Null(state.Message);
        Assert.False(_microphone.IsRunning);
        Assert.Equal(0, _awake);
        Assert.Equal(0, _ears); // the speech model may go

        var path = await recorder.SaveAsync();
        Assert.Equal("Deadlock.md", Path.GetFileName(path));
        var note = File.ReadAllText(path!);
        Assert.StartsWith("# Deadlock\n\nOperating systems, lecture of ", note);
        Assert.Contains("0:21 long.", note);
        Assert.Contains("## Transcript\n\n[0:00] Sentence 1.\n\n[0:15] Sentence 2.", note);
        Assert.False(recorder.State.HasLecture);
        Assert.Equal("Operating systems", recorder.State.Subject); // the next lecture is often in the same subject
        Assert.False(File.Exists(DraftFile));
        Assert.Null(await recorder.SaveAsync());
    }

    [Fact]
    public async Task APauseIsNotPartOfTheLecture()
    {
        using var recorder = Open();
        recorder.Start();
        _microphone.Say(LectureSound.Sentence(5));
        recorder.Pause();
        Assert.Equal(LecturePhase.Paused, recorder.State.Phase);
        Assert.False(recorder.IsRecording || _microphone.IsRunning);
        Assert.Equal(0, _awake); // the PC may sleep
        Assert.Equal(1, _ears);  // but the speech model stays, however long the pause is
        Until(() => recorder.State.Segments.Count == 1);
        _microphone.Say(LectureSound.Sentence(30)); // nobody listens
        Later(3_600_000);
        recorder.Tick();
        Assert.Null(recorder.State.Message);

        recorder.Resume();
        Assert.Equal(1, _awake);
        recorder.Tick();
        Assert.Equal(LecturePhase.Recording, recorder.State.Phase);
        _microphone.Say(LectureSound.Sentence(5));
        await recorder.StopAsync();
        UntilDone(recorder);
        Assert.Equal(new[] { 0, 5.5 }, recorder.State.Segments.Select(segment => segment.Start));
        Assert.Equal(11, recorder.Elapsed, 3);
    }

    [Fact]
    public async Task AStoppedLectureCanGoOn()
    {
        using var recorder = Open();
        recorder.Start();
        _microphone.Say(LectureSound.Sentence(5));
        await recorder.StopAsync();
        UntilDone(recorder);
        recorder.Start();
        _microphone.Say(LectureSound.Sentence(5));
        await recorder.StopAsync();
        UntilDone(recorder);
        Assert.Equal(new[] { 0, 5.5 }, recorder.State.Segments.Select(segment => segment.Start));
        // Thrown away, it begins at nothing again.
        recorder.Discard();
        Assert.False(recorder.State.HasLecture);
        Assert.Equal(0, recorder.Elapsed);
        Assert.False(File.Exists(DraftFile));
    }

    [Fact]
    public async Task SilenceIsNeverGivenToTheRecogniser()
    {
        using var recorder = Open();
        recorder.Start();
        _microphone.Say(LectureSound.Of(60, 0));
        await recorder.StopAsync();
        UntilDone(recorder);
        Assert.Equal(0, _heard);
        Assert.False(recorder.State.HasLecture);
    }

    [Fact]
    public void AMutedMicrophoneIsNoticed()
    {
        using var recorder = Open();
        Assert.False(recorder.HearsNothing);
        recorder.Start();
        _microphone.Say(LectureSound.Of(1, 0.1));
        Assert.True(recorder.Level > 0.5);
        for (var second = 0; second < 25; second++)
        {
            Later(1_000);
            recorder.Tick();
            _microphone.Say(LectureSound.Of(0.2, 0));
        }
        Assert.True(recorder.HearsNothing);
        Assert.Equal(0, recorder.Level);
        _microphone.Say(LectureSound.Of(0.2, 0.1));
        Assert.False(recorder.HearsNothing);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.001, 0)]
    [InlineData(0.1, 0.8)]
    [InlineData(1, 1)]
    public void TheBarShowsLoudnessAsPeopleHearIt(double loudness, double expected) => Assert.Equal(expected, LectureRecorder.MeterLevel(loudness), 6);

    // ---------------------------------------------------------------- what can go wrong

    [Fact]
    public void WithoutAMicrophoneItSaysSo()
    {
        _microphone.IsMissing = true;
        using var recorder = Open();
        recorder.Start();
        Assert.Equal(LecturePhase.Idle, recorder.State.Phase);
        Assert.Equal(LectureRecorder.NoMicrophoneMessage, recorder.State.Message);
        Assert.Equal(0, _awake);
        Assert.Equal(0, _ears);
        _microphone.IsMissing = false;
        recorder.Start();
        Assert.Equal(LecturePhase.Recording, recorder.State.Phase);
        Assert.Null(recorder.State.Message);
    }

    [Fact]
    public void WithoutTheSpeechFilesNothingStarts()
    {
        using var recorder = Open(canHear: false);
        recorder.Start();
        Assert.Equal(LecturePhase.Idle, recorder.State.Phase);
        Assert.Equal(0, _microphone.Starts);
    }

    [Fact]
    public void SleepStopsItAndKeepsWhatThereIs()
    {
        using var recorder = Open();
        recorder.Start();
        _microphone.Say(LectureSound.Sentence(5));
        recorder.Tick();
        Later(600_000);
        recorder.Tick();
        UntilDone(recorder);
        Assert.Equal(LectureRecorder.SleptMessage, recorder.State.Message);
        Assert.Single(recorder.State.Segments);
        Assert.Equal(0, _awake);
        recorder.DismissMessage();
        Assert.Null(recorder.State.Message);
    }

    [Fact]
    public void AnUnpluggedMicrophoneIsReplacedOnceByAnother()
    {
        using var recorder = Open();
        recorder.Start();
        _microphone.Say(LectureSound.Sentence(5));
        Later(5_000);
        recorder.Tick();
        Assert.Equal(2, _microphone.Starts);
        Assert.Equal(LecturePhase.Recording, recorder.State.Phase);
        _microphone.Say(LectureSound.Sentence(5));
        // This one gives no sound either.
        Later(5_000);
        recorder.Tick();
        UntilDone(recorder);
        Assert.Equal(2, _microphone.Starts);
        Assert.Equal(LectureRecorder.MicrophoneGoneMessage, recorder.State.Message);
        Assert.NotEmpty(recorder.State.Segments);
    }

    [Fact]
    public void WithNoOtherMicrophoneItStops()
    {
        using var recorder = Open();
        recorder.Start();
        _microphone.Say(LectureSound.Sentence(5));
        _microphone.IsMissing = true;
        Later(5_000);
        recorder.Tick();
        UntilDone(recorder);
        Assert.Equal(LectureRecorder.MicrophoneGoneMessage, recorder.State.Message);
        Assert.Single(recorder.State.Segments);
    }

    [Fact]
    public async Task ASlowPcCatchesUpAndNothingIsLost()
    {
        _mayHear.Reset();
        using var recorder = Open();
        recorder.Start();
        for (var sentence = 0; sentence < 6; sentence++) _microphone.Say(LectureSound.Sentence(15));
        await recorder.StopAsync();
        Assert.Equal(LecturePhase.Finishing, recorder.State.Phase);
        // One is at the recogniser and two are in memory. The rest is on the disk.
        Until(() => recorder.SecondsBehind > 90);
        Assert.True(Directory.GetFiles(SoundFolder).Length >= 3);
        _mayHear.Set();
        UntilDone(recorder);
        Assert.Equal(Enumerable.Range(1, 6).Select(number => $"Sentence {number}."), recorder.State.Segments.Select(segment => segment.Text));
        Assert.Equal(recorder.State.Segments.Select(segment => segment.Start).Order(), recorder.State.Segments.Select(segment => segment.Start));
        Assert.Equal(0, recorder.SecondsBehind);
        Assert.False(Directory.Exists(SoundFolder));
    }

    [Fact]
    public void AFullDiskStopsItAndKeepsWhatThereIs()
    {
        _mayHear.Reset();
        _seal.IsBroken = true;
        using var recorder = Open();
        recorder.Start();
        for (var sentence = 0; sentence < 5; sentence++) _microphone.Say(LectureSound.Sentence(15));
        Until(() => recorder.State.Message is not null);
        Assert.Equal(LectureRecorder.DiskMessage, recorder.State.Message);
        Assert.False(_microphone.IsRunning);
        _mayHear.Set();
        UntilDone(recorder);
        // What was at the recogniser and in memory.
        Assert.InRange(recorder.State.Segments.Count, 2, 3);
    }

    [Fact]
    public void ARecogniserThatFailsStopsIt()
    {
        using var recorder = Open(recognise: _ => throw new InvalidOperationException("no model"));
        recorder.Start();
        for (var sentence = 0; sentence < 4; sentence++) _microphone.Say(LectureSound.Sentence(15));
        UntilDone(recorder);
        Assert.Equal(LectureRecorder.NoWordsMessage, recorder.State.Message);
    }

    [Fact]
    public async Task TheTrayMenuShowsAMicrophoneThatIsOn()
    {
        _mayHear.Reset();
        using var recorder = Open();
        var opened = 0;
        Assert.Empty(LectureTrayLines.For(recorder, () => opened++));
        recorder.Start();
        _microphone.Say(LectureSound.Sentence(64.5));
        Until(() => recorder.Elapsed >= 65);
        var lines = LectureTrayLines.For(recorder, () => opened++);
        Assert.Equal(["Recording a lecture, 1:05", "Stop recording"], lines.Select(line => line.Text));
        lines[0].Action!();
        Assert.Equal(1, opened);
        recorder.Pause();
        Assert.Equal("Lecture paused at 1:05", LectureTrayLines.For(recorder, () => { })[0].Text);
        lines[1].Action!();
        Until(() => recorder.Phase == LecturePhase.Finishing);
        Assert.Single(LectureTrayLines.For(recorder, () => { }));
        _mayHear.Set();
        await recorder.StopAsync(); // already stopped: nothing happens
        UntilDone(recorder);
        Assert.Empty(LectureTrayLines.For(recorder, () => { }));
    }

    // ---------------------------------------------------------------- closing and coming back

    [Fact]
    public void ALectureComesBackAfterACrash()
    {
        Directory.CreateDirectory(_folder.File("Practice"));
        Directory.CreateDirectory(SoundFolder);
        File.WriteAllText(Path.Combine(SoundFolder, "000001.sound"), "left behind");
        File.WriteAllText(DraftFile, """
            {"title":"Paging","segments":[{"start":20.5,"text":"second"},{"start":0,"text":"first"},null,{"start":-3,"text":"no"},{"text":null}],"isRecording":true,"seconds":44,"new":[1]}
            """);
        using var recorder = Open();
        Assert.Equal(["first", "second"], recorder.State.Segments.Select(segment => segment.Text));
        Assert.Equal("Paging", recorder.State.Title);
        Assert.Equal(LectureRecorder.InterruptedMessage, recorder.State.Message);
        Assert.Equal(44, recorder.Elapsed);
        Assert.False(Directory.Exists(SoundFolder));
    }

    [Fact]
    public void ALectureFromAMacIsRead()
    {
        Directory.CreateDirectory(_folder.File("Practice"));
        File.WriteAllText(DraftFile, """{"title":"","segments":[{"start":0,"text":"first"}],"notes":"## First"}""");
        using var recorder = Open();
        Assert.Equal("## First", recorder.State.Notes);
        Assert.True(recorder.State.NotesAreComplete);
        Assert.Null(recorder.State.Message);
        Assert.Equal(0, recorder.State.RupeesForTheRest);
        recorder.Start(); // its notes are made: another lecture would mix with it
        Assert.Equal(LecturePhase.Idle, recorder.State.Phase);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("null")]
    public void ADamagedFileIsKeptBesideANewOne(string contents)
    {
        Directory.CreateDirectory(_folder.File("Practice"));
        File.WriteAllText(DraftFile, contents);
        using var recorder = Open();
        Assert.False(recorder.State.HasLecture);
        Assert.False(File.Exists(DraftFile));
        Assert.Single(Directory.GetFiles(_folder.File("Practice")), file => file.Contains(".bad-"));
    }

    [Fact]
    public async Task ALectureThatCanNotBeReadJustNowIsNotWrittenOver()
    {
        Directory.CreateDirectory(_folder.File("Practice"));
        const string earlier = """{"title":"Paging","segments":[{"start":0,"text":"first"}]}""";
        File.WriteAllText(DraftFile, earlier);
        LectureRecorder opened;
        using (new FileStream(DraftFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) opened = Open();
        using var recorder = opened;
        Assert.False(recorder.State.HasLecture);
        recorder.Discard(); // there is nothing to throw away, and the other lecture stays
        Assert.Equal(earlier, File.ReadAllText(DraftFile));
        await recorder.StartAsync();
        _microphone.Say(LectureSound.Sentence(5));
        await recorder.StopAsync();
        UntilDone(recorder);
        Assert.Single(recorder.State.Segments);
        Assert.Equal(earlier, File.ReadAllText(Assert.Single(Directory.GetFiles(_folder.File("Practice")), file => file.Contains(".bad-"))));
    }

    [Fact]
    public void ClosingThambiKeepsTheLastWords()
    {
        var recorder = Open();
        recorder.Start();
        _microphone.Say(LectureSound.Sentence(5));
        recorder.Dispose();
        Assert.False(_microphone.IsRunning);
        Assert.Equal(0, _awake);
        using var reopened = Open();
        Assert.Single(reopened.State.Segments);
        Assert.Equal(LectureRecorder.InterruptedMessage, reopened.State.Message);
    }

    [Fact]
    public void ErasingEverythingLeavesNothingBehind()
    {
        _mayHear.Reset();
        var recorder = Open();
        recorder.Start();
        for (var sentence = 0; sentence < 5; sentence++) _microphone.Say(LectureSound.Sentence(15));
        Until(() => recorder.SecondsBehind > 75);
        Assert.True(Directory.Exists(SoundFolder));
        recorder.Forget();
        _mayHear.Set();
        recorder.Dispose();
        Until(() => _awake == 0); // the thread that wrote the words has ended
        Assert.False(File.Exists(DraftFile));
        Assert.False(Directory.Exists(SoundFolder));
    }

    // ---------------------------------------------------------------- notes

    /// <summary>A lecture long enough for two requests.</summary>
    private void WriteLongLecture()
    {
        Directory.CreateDirectory(_folder.File("Practice"));
        var segments = Enumerable.Range(0, 20).Select(index => new { start = index * 20, text = string.Join(' ', Enumerable.Range(0, 500).Select(word => $"w{index}x{word}")) });
        File.WriteAllText(DraftFile, JsonSerializer.Serialize(new { title = "", subject = "OS", segments, seconds = 400 }));
    }

    [Fact]
    public async Task NotesGoOnWithThePartThatFailed()
    {
        WriteLongLecture();
        var fails = true;
        var model = new AnsweringModel((_, count) => count == 2 && fails ? throw new HttpRequestException("offline") : $"## Part {count}");
        string? kept;
        using (var recorder = Open(model))
        {
            Assert.Equal(2, recorder.State.NotesParts);
            var whole = recorder.State.RupeesForTheRest;
            Assert.True(whole > 0);
            await recorder.MakeNotesAsync();
            Assert.Equal("## Part 1", recorder.State.Notes);
            Assert.False(recorder.State.NotesAreComplete || recorder.State.IsMakingNotes);
            Assert.EndsWith("The notes written so far are kept.", recorder.State.Message);
            Assert.Equal(whole / 2, recorder.State.RupeesForTheRest, 6);
            Assert.True(recorder.State.SpentRupees > 0);
            kept = recorder.State.Notes;
        }
        // Also after Thambi was closed in between.
        fails = false;
        using var reopened = Open(model);
        Assert.Equal(kept, reopened.State.Notes);
        await reopened.MakeNotesAsync();
        Assert.Equal("## Part 1\n\n## Part 3", reopened.State.Notes);
        Assert.True(reopened.State.NotesAreComplete);
        Assert.Equal(3, model.Requests.Count);
        await reopened.MakeNotesAsync(); // done already
        Assert.Equal(3, model.Requests.Count);

        var request = model.Requests[^1];
        Assert.Equal(LectureText.NotesSystemPrompt + "\n(language rule)", request.SystemPrompt);
        Assert.Equal("lecture: OS\nthis is part 2 of 2.\nwrite the notes.", request.UserPrompt);
        Assert.StartsWith("<transcript>\n[", request.PassagesText);
        Assert.Equal(LectureText.MaximumOutputTokens, request.MaximumOutputTokens);

        var path = await reopened.SaveAsync();
        Assert.StartsWith("OS lecture ", Path.GetFileName(path));
        Assert.Contains("## Part 1\n\n## Part 3\n\n## Transcript", File.ReadAllText(path!));
    }

    [Fact]
    public void NothingIsAskedWithoutWords()
    {
        var model = new AnsweringModel((_, _) => "notes");
        using var recorder = Open(model);
        Assert.True(recorder.MakeNotesAsync().IsCompletedSuccessfully);
        Assert.Empty(model.Requests);
    }
}
