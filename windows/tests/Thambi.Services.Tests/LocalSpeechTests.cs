using System.Net;
using System.Runtime.InteropServices;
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

    [Fact]
    public void TheEngine_IsPresentOnSupportedTestPlatforms()
    {
        if (LocalSpeechRoundTripTests.IsSupported)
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
/// on Windows x64 and Apple Silicon with both models unpacked in THAMBI_TEST_MODELS.
/// </summary>
public sealed class LocalSpeechRoundTripTests
{
    internal static bool IsSupported =>
        (OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64) ||
        (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64);

    [Fact]
    public async Task ThambisVoice_IsUnderstoodByTheSpeechModel()
    {
        var root = Environment.GetEnvironmentVariable("THAMBI_TEST_MODELS");
        if (string.IsNullOrEmpty(root) || !IsSupported) return;
        var voiceFolder = Path.Combine(root, LocalModels.PocketVoice.FolderName);
        var speechFolder = Path.Combine(root, LocalModels.Moonshine.FolderName);
        Assert.True(Directory.Exists(voiceFolder), "Missing Pocket Voice model in THAMBI_TEST_MODELS.");
        Assert.True(Directory.Exists(speechFolder), "Missing Moonshine model in THAMBI_TEST_MODELS.");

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
