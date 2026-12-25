using System.Net;
using System.Security.Cryptography;
using Thambi.Services.Speech;
using Thambi.Services.Transcription;

namespace Thambi.Services.Tests;

public sealed class LocalModelStoreTests : IDisposable
{
    private readonly TempFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    /// <summary>Makes the expected folder and files, as tar would.</summary>
    private sealed class FakeExtractor(LocalModel model, bool complete = true) : IArchiveExtractor
    {
        public int Calls;
        public Task ExtractAsync(string archive, string destination, CancellationToken cancellationToken)
        {
            Calls++;
            var folder = Directory.CreateDirectory(Path.Combine(destination, model.FolderName)).FullName;
            foreach (var file in complete ? model.Files : model.Files.Skip(1)) File.WriteAllText(Path.Combine(folder, file), "x");
            return Task.CompletedTask;
        }
    }

    private static (LocalModel Model, byte[] Archive) TinyModel(string name = "tiny")
    {
        var archive = RandomNumberGenerator.GetBytes(5000);
        var sha = Convert.ToHexStringLower(SHA256.HashData(archive));
        return (new LocalModel(name, name + "-folder", new Uri("https://models.example.test/" + name + ".tar.bz2"), sha, archive.Length, ["a.onnx", "b.txt"], "MIT"), archive);
    }

    private static FakeHandler Serving(byte[] bytes) =>
        new(request => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes), RequestMessage = request });

    [Fact]
    public async Task AModel_IsFetchedCheckedAndUnpackedOnce()
    {
        var (model, archive) = TinyModel();
        var handler = Serving(archive);
        var extractor = new FakeExtractor(model);
        using var store = new LocalModelStore(_folder.Path, handler: handler, extractor: extractor);
        Assert.Null(store.ReadyPath(model));

        var path = await store.EnsureAsync(model);
        Assert.Equal(Path.Combine(_folder.Path, model.FolderName), path);
        Assert.Equal(path, store.ReadyPath(model));
        Assert.Equal(path, await store.EnsureAsync(model));
        Assert.Single(handler.Requests);
        Assert.Equal(1, extractor.Calls);
        Assert.False(Directory.EnumerateFileSystemEntries(Path.Combine(_folder.Path, ".download")).Any());
    }

    [Fact]
    public async Task AWrongChecksum_IsNeverUnpacked()
    {
        var (model, archive) = TinyModel();
        archive[10] ^= 0xFF;
        var extractor = new FakeExtractor(model);
        using var store = new LocalModelStore(_folder.Path, handler: Serving(archive), extractor: extractor);
        Assert.Null(await store.EnsureAsync(model));
        Assert.Equal(0, extractor.Calls);
        Assert.Null(store.ReadyPath(model));
    }

    [Fact]
    public async Task ADownloadLargerThanExpected_IsStopped()
    {
        var (model, archive) = TinyModel();
        using var store = new LocalModelStore(_folder.Path, handler: Serving([.. archive, 1, 2, 3]), extractor: new FakeExtractor(model));
        Assert.Null(await store.EnsureAsync(model));
    }

    [Fact]
    public async Task AnArchiveMissingFiles_DoesNotCountAsReady()
    {
        var (model, archive) = TinyModel();
        using var store = new LocalModelStore(_folder.Path, handler: Serving(archive), extractor: new FakeExtractor(model, complete: false));
        Assert.Null(await store.EnsureAsync(model));
        Assert.Null(store.ReadyPath(model));
    }

    [Fact]
    public async Task NoInternet_MeansNullNotACrash()
    {
        var (model, _) = TinyModel();
        using var store = new LocalModelStore(_folder.Path, handler: new FakeHandler(_ => throw new HttpRequestException("offline")), extractor: new FakeExtractor(model));
        Assert.Null(await store.EnsureAsync(model));
    }

    /// <summary>Gives some bytes and then nothing, without ever ending: a connection that hangs.</summary>
    private sealed class HangingStream(byte[] first) : Stream
    {
        private int _position;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position >= first.Length) await Task.Delay(Timeout.Infinite, cancellationToken);
            var count = Math.Min(buffer.Length, first.Length - _position);
            first.AsSpan(_position, count).CopyTo(buffer.Span);
            _position += count;
            return count;
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private string DownloadFolder => Path.Combine(_folder.Path, ".download");

    [Fact]
    public async Task AConnectionThatGoesQuiet_EndsTheAttempt()
    {
        var (model, archive) = TinyModel();
        var ended = 0;
        var handler = new FakeHandler(request => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new HangingStream(archive[..100])), RequestMessage = request });
        using var store = new LocalModelStore(_folder.Path, handler: handler, extractor: new FakeExtractor(model)) { LongestSilence = TimeSpan.FromMilliseconds(200) };
        store.Ended += _ => ended++;
        Assert.Null(await store.EnsureAsync(model).WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(1, ended);
        Assert.False(Directory.EnumerateFileSystemEntries(DownloadFolder).Any());
    }

    [Fact]
    public async Task TwoWhoWantTheSameModel_ShareOneDownload()
    {
        var (model, archive) = TinyModel();
        using var mayAnswer = new ManualResetEventSlim();
        var handler = new FakeHandler(request =>
        {
            mayAnswer.Wait(TimeSpan.FromSeconds(20));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive), RequestMessage = request };
        });
        using var store = new LocalModelStore(_folder.Path, handler: handler, extractor: new FakeExtractor(model));
        var first = store.EnsureAsync(model);
        var second = store.EnsureAsync(model);
        mayAnswer.Set();
        Assert.NotNull(await first);
        Assert.Equal(await first, await second);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ADownloadThatFailed_IsTriedAgainLater_AndTheOtherModelDoesNotWait()
    {
        var (voice, voiceArchive) = TinyModel("voice");
        var (hearing, hearingArchive) = TinyModel("hearing");
        var isOnline = false;
        var handler = new FakeHandler(request =>
        {
            var isVoice = request.RequestUri!.AbsolutePath.Contains("voice");
            if (isVoice && !isOnline) throw new HttpRequestException("offline");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(isVoice ? voiceArchive : hearingArchive), RequestMessage = request };
        });
        var clock = new StepClock(new DateTimeOffset(2026, 11, 23, 9, 0, 0, TimeSpan.Zero));
        using var store = new LocalModelStore(_folder.Path, handler: handler, extractor: new AnyExtractor(voice, hearing), clock: clock);
        // Half a download of a day when the power went out.
        Directory.CreateDirectory(Path.Combine(DownloadFolder, "old-folder-123"));
        File.WriteAllText(Path.Combine(DownloadFolder, "old-folder.tar.bz2"), "half");

        var fetching = store.FetchAllAsync([voice, hearing]);
        Assert.True(SpinWait.SpinUntil(() => store.ReadyPath(hearing) is not null && clock.NextIn is not null, TimeSpan.FromSeconds(20)));
        Assert.Null(store.ReadyPath(voice));
        Assert.False(Directory.EnumerateFileSystemEntries(DownloadFolder).Any());
        Assert.Equal(TimeSpan.FromMinutes(1), clock.NextIn);

        clock.Pass(TimeSpan.FromMinutes(1));
        Assert.True(SpinWait.SpinUntil(() => clock.NextIn is not null, TimeSpan.FromSeconds(20)));
        Assert.Equal(TimeSpan.FromMinutes(5), clock.NextIn);
        Assert.Equal(3, handler.Requests.Count);

        isOnline = true;
        clock.Pass(TimeSpan.FromMinutes(5));
        await fetching.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.NotNull(store.ReadyPath(voice));
        Assert.Equal(4, handler.Requests.Count);
    }

    /// <summary>For more than one model: unpacks the one the archive is named after.</summary>
    private sealed class AnyExtractor(params LocalModel[] models) : IArchiveExtractor
    {
        public Task ExtractAsync(string archive, string destination, CancellationToken cancellationToken) =>
            new FakeExtractor(models.Single(model => Path.GetFileName(archive).StartsWith(model.FolderName, StringComparison.Ordinal))).ExtractAsync(archive, destination, cancellationToken);
    }

    [Fact]
    public async Task AFileThatIsNotTheRightOne_IsNotFetchedAgainAndAgain()
    {
        var (model, archive) = TinyModel();
        archive[10] ^= 0xFF;
        var handler = Serving(archive);
        using var store = new LocalModelStore(_folder.Path, handler: handler, extractor: new FakeExtractor(model));
        await store.FetchAllAsync([model]).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Closing_EndsTheWaitForTheNextTry()
    {
        var (model, _) = TinyModel();
        var store = new LocalModelStore(_folder.Path, handler: new FakeHandler(_ => throw new HttpRequestException("offline")), extractor: new FakeExtractor(model));
        var fetching = store.FetchAllAsync([model]);
        store.Dispose();
        await fetching.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Null(await store.EnsureAsync(model));
    }

    [Fact]
    public void TheEngine_IsPresentInTheAppleSiliconTestBuild()
    {
        if (OperatingSystem.IsMacOS() && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64)
            Assert.True(SpeechEngine.IsAvailable);
    }

    [Fact]
    public void TheRealModels_ArePinnedToHttpsAndAChecksum()
    {
        foreach (var model in new[] { LocalModels.Moonshine, LocalModels.PocketVoice })
        {
            Assert.Equal("https", model.Source.Scheme);
            Assert.Equal("github.com", model.Source.Host);
            Assert.Matches("^[0-9a-f]{64}$", model.Sha256);
            Assert.Contains("LICENSE", model.Files);
        }
    }
}

public sealed class WavTests
{
    [Fact]
    public void FloatsRoundTripThroughAWavFile()
    {
        float[] samples = [0f, 0.5f, -0.5f, 1f, -1f];
        var (read, rate) = Wav.ReadMono(Wav.FromFloats(samples, 24_000));
        Assert.Equal(24_000, rate);
        Assert.Equal(samples.Length, read.Length);
        for (var i = 0; i < samples.Length; i++) Assert.True(Math.Abs(samples[i] - read[i]) < 0.001f);
    }

    [Fact]
    public void ThambisVoiceSample_IsAPlainWav()
    {
        var (samples, rate) = Wav.ReadMono(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Voices", "marius.wav")));
        Assert.Equal(24_000, rate);
        Assert.InRange(samples.Length / (double)rate, 5, 12);
    }

    [Fact]
    public void NotAWav_IsRefused() =>
        Assert.Throws<InvalidDataException>(() => Wav.ReadMono(new byte[100]));

    [Fact]
    public void Pcm16_BecomesFloats() =>
        Assert.Equal([0f, -1f, 0.5f], MoonshineTranscriber.Pcm16ToFloats([0, 0, 0, 0x80, 0, 0x40], 6));
}

/// <summary>
/// The real models, end to end: Thambi's voice says a sentence and Moonshine hears it back. Runs
/// only on an Apple Silicon Mac with the models unpacked in THAMBI_TEST_MODELS (they are large and
/// never committed); elsewhere it passes without doing anything.
/// </summary>
public sealed class LocalSpeechRoundTripTests
{
    [Fact]
    public async Task ThambisVoice_IsUnderstoodByTheSpeechModel()
    {
        var root = Environment.GetEnvironmentVariable("THAMBI_TEST_MODELS");
        if (string.IsNullOrEmpty(root) || !OperatingSystem.IsMacOS()) return;
        var voiceFolder = Path.Combine(root, LocalModels.PocketVoice.FolderName);
        var speechFolder = Path.Combine(root, LocalModels.Moonshine.FolderName);
        if (!Directory.Exists(voiceFolder) || !Directory.Exists(speechFolder)) return;

        using var voice = new PocketVoice(voiceFolder, Path.Combine(AppContext.BaseDirectory, "Voices", "marius.wav"));
        var started = DateTime.UtcNow;
        var wav = voice.SpeakWav("Photosynthesis turns sunlight into chemical energy.", 1.0);
        var voiceSeconds = (DateTime.UtcNow - started).TotalSeconds;
        var (samples, rate) = Wav.ReadMono(wav);
        Assert.Equal(24_000, rate);
        Assert.InRange(samples.Length / (double)rate, 1.5, 8);
        File.WriteAllBytes(Path.Combine(root, "round-trip.wav"), wav);

        using var ears = new MoonshineTranscriber(() => speechFolder);
        await using var session = await ears.OpenAsync([], CancellationToken.None);
        session.SendAudio(To16kPcm(samples, rate));
        started = DateTime.UtcNow;
        var heard = (await session.FinishAsync(CancellationToken.None)).ToLowerInvariant();
        var earsSeconds = (DateTime.UtcNow - started).TotalSeconds;
        File.WriteAllText(Path.Combine(root, "round-trip.txt"), $"{heard}\nvoice {voiceSeconds:F2} s, ears {earsSeconds:F2} s\n");

        // The rare first word varies from run to run; the rest must come back.
        Assert.Contains("sunlight", heard);
        Assert.Contains("chemical energy", heard);
    }

    /// <summary>Linear resampling to 16 kHz, enough for a test.</summary>
    private static byte[] To16kPcm(float[] samples, int rate)
    {
        var count = (int)(samples.LongLength * 16_000 / rate);
        var pcm = new byte[count * 2];
        for (var i = 0; i < count; i++)
        {
            var source = i * (double)rate / 16_000;
            var index = (int)source;
            var next = Math.Min(index + 1, samples.Length - 1);
            var value = samples[index] + (samples[next] - samples[index]) * (float)(source - index);
            var s = (short)Math.Round(Math.Clamp(value, -1f, 1f) * short.MaxValue);
            pcm[i * 2] = (byte)s;
            pcm[i * 2 + 1] = (byte)(s >> 8);
        }
        return pcm;
    }
}
