using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Thambi.Core;
using Thambi.Core.Privacy;
using Thambi.Core.Speech;
using Thambi.Services.Net;

namespace Thambi.Services.Speech;

/// <summary>
/// A speech model Thambi fetches by itself the first time it is needed, so the student never
/// installs anything. Each one is the official archive from the sherpa-onnx project's releases,
/// checked against the SHA-256 written here before it is unpacked.
/// </summary>
public sealed record LocalModel(string Name, string FolderName, Uri Source, string Sha256, long Bytes, IReadOnlyList<string> Files, string Licence);

public static class LocalModels
{
    private const string Releases = "https://github.com/k2-fsa/sherpa-onnx/releases/download/";

    /// <summary>Moonshine v2 Base, English (MIT). Hears questions and dictation on this PC.</summary>
    public static readonly LocalModel Moonshine = new(
        "speech recognition",
        "sherpa-onnx-moonshine-base-en-quantized-2026-02-27",
        new Uri(Releases + "asr-models/sherpa-onnx-moonshine-base-en-quantized-2026-02-27.tar.bz2"),
        "43232c1d13013d37317163baec3135bd771a186a4356f28c889bab453bb0e891",
        111_266_225,
        ["encoder_model.ort", "decoder_model_merged.ort", "tokens.txt", "LICENSE"],
        "MIT");

    /// <summary>Kyutai's Pocket TTS, int8 (weights CC BY 4.0). Thambi's voice.</summary>
    public static readonly LocalModel PocketVoice = new(
        "voice",
        "sherpa-onnx-pocket-tts-int8-2026-01-26",
        new Uri(Releases + "tts-models/sherpa-onnx-pocket-tts-int8-2026-01-26.tar.bz2"),
        "f4da7c7bd465f7b91e89191487fe90504396a51d6f0bcf94d0787633e2657293",
        98_337_865,
        ["lm_flow.int8.onnx", "lm_main.int8.onnx", "encoder.onnx", "decoder.int8.onnx", "text_conditioner.onnx", "vocab.json", "token_scores.json", "LICENSE"],
        "CC BY 4.0");
}

/// <summary>
/// Whether this build carries the sherpa-onnx engine the models run on. The x64 Windows build and
/// the Apple Silicon test build do; an ARM64 Windows build does not yet, so it fetches no models and
/// keeps the Windows voice and recogniser.
/// </summary>
public static class SpeechEngine
{
    private static readonly Lazy<bool> Available = new(() =>
    {
        if (!NativeLibrary.TryLoad("sherpa-onnx-c-api", typeof(SherpaOnnx.OfflineTts).Assembly, null, out var handle)) return false;
        NativeLibrary.Free(handle);
        return true;
    });

    public static bool IsAvailable => Available.Value;
}

/// <summary>Unpacks a .tar.bz2 into a folder. Windows 10 (1803+) and macOS both ship bsdtar.</summary>
public interface IArchiveExtractor
{
    Task ExtractAsync(string archive, string destination, CancellationToken cancellationToken);
}

public sealed class SystemTarExtractor : IArchiveExtractor
{
    public async Task ExtractAsync(string archive, string destination, CancellationToken cancellationToken)
    {
        var tar = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe")
            : "/usr/bin/tar";
        if (!File.Exists(tar)) throw new FileNotFoundException("tar was not found on this computer.");
        var start = new ProcessStartInfo(tar) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        // bsdtar never writes outside the destination: it refuses absolute paths and ".." unless told otherwise.
        foreach (var argument in new[] { "-xjf", archive, "-C", destination }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("tar did not start.");
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        _ = process.StandardOutput.ReadToEndAsync(cancellationToken);
        try { await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { try { process.Kill(); } catch (InvalidOperationException) { } throw; }
        if (process.ExitCode != 0)
        {
            var detail = (await errors.ConfigureAwait(false)).Trim();
            throw new InvalidDataException($"tar could not unpack the model ({process.ExitCode}): {detail[..Math.Min(200, detail.Length)]}");
        }
    }
}

/// <summary>
/// Keeps the models in one folder (…\Thambi\Models). A model is "ready" only when every file it
/// needs is there; a half-finished download never counts. One download per model at a time. A download
/// that goes quiet is ended and tried again later (<see cref="DownloadPatience"/>).
/// </summary>
public sealed class LocalModelStore : IDisposable
{
    private readonly string _root;
    private readonly IThambiLog _log;
    private readonly HttpClient _http;
    private readonly IArchiveExtractor _extractor;
    private readonly TimeProvider _clock;
    private readonly CancellationTokenSource _closing = new();
    private readonly Dictionary<string, Task<string?>> _running = [];
    /// <summary>Models that came whole but were not what was expected. The same file would only come again.</summary>
    private readonly HashSet<string> _spoiled = [];
    private readonly object _gate = new();

    public LocalModelStore(string root, IThambiLog? log = null, HttpMessageHandler? handler = null, IArchiveExtractor? extractor = null, NetworkGate? gate = null, TimeProvider? clock = null)
    {
        _root = root;
        _clock = clock ?? TimeProvider.System;
        _log = log ?? NullLog.Instance;
        // GitHub sends a release download on to its file servers; the door checks each step.
        _http = NetworkGate.Client(gate, NetworkDoor.Purpose.VoiceModel, new NetworkLimits(TimeSpan.FromMinutes(30)) { Redirects = 5 }, handler: handler);
        _extractor = extractor ?? new SystemTarExtractor();
    }

    /// <summary>Raised as a model downloads: (model, fraction 0 to 1).</summary>
    public event Action<LocalModel, double>? Progress;
    /// <summary>A download is over, well or badly: <see cref="ReadyPath"/> knows. From any thread.</summary>
    public event Action<LocalModel>? Ended;

    /// <summary>Shorter in the tests.</summary>
    internal TimeSpan LongestSilence { get; init; } = DownloadPatience.LongestSilence;

    private string WorkFolder => Path.Combine(_root, ".download");

    /// <summary>The model's folder when every file is there, otherwise null.</summary>
    public string? ReadyPath(LocalModel model)
    {
        var folder = Path.Combine(_root, model.FolderName);
        return model.Files.All(file => File.Exists(Path.Combine(folder, file))) ? folder : null;
    }

    /// <summary>The model's folder, fetching it first if needed. Null when it could not be had (the caller falls back).</summary>
    public Task<string?> EnsureAsync(LocalModel model, CancellationToken cancellationToken = default)
    {
        if (ReadyPath(model) is { } ready) return Task.FromResult<string?>(ready);
        lock (_gate)
        {
            if (_running.TryGetValue(model.FolderName, out var running)) return running;
            // It may have become ready between the first look and this one.
            if (ReadyPath(model) is { } justReady) return Task.FromResult<string?>(justReady);
            if (_closing.IsCancellationRequested) return Task.FromResult<string?>(null);
            return _running[model.FolderName] = Task.Run(() => FetchOnceAsync(model, cancellationToken), CancellationToken.None);
        }
    }

    /// <summary>Fetches these models one after the other, and tries again later what could not be had. Ends
    /// when all are here, after the last try, or when Thambi closes.</summary>
    public async Task FetchAllAsync(IReadOnlyList<LocalModel> models)
    {
        lock (_gate) Sweep();
        var missing = models.ToList();
        for (var tries = 1; ; tries++)
        {
            foreach (var model in missing.ToList())
            {
                var isHere = await EnsureAsync(model).ConfigureAwait(false) is not null;
                lock (_gate) if (isHere || _spoiled.Contains(model.FolderName)) missing.Remove(model);
            }
            if (missing.Count == 0 || DownloadPatience.PauseAfter(tries) is not { } pause) return;
            try { await Task.Delay(pause, _clock, _closing.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>What a crash or a power cut left of earlier downloads, except what is being fetched now.
    /// Call with <see cref="_gate"/> held.</summary>
    private void Sweep()
    {
        try
        {
            if (!Directory.Exists(WorkFolder)) return;
            foreach (var entry in new DirectoryInfo(WorkFolder).EnumerateFileSystemInfos().ToList())
            {
                if (_running.Keys.Any(name => entry.Name.StartsWith(name, StringComparison.Ordinal))) continue;
                if (entry is DirectoryInfo folder) TryDeleteFolder(folder.FullName);
                else TryDelete(entry.FullName);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log.Warn($"Old downloads could not be removed: {error.GetType().Name}"); }
    }

    private async Task<string?> FetchOnceAsync(LocalModel model, CancellationToken cancellationToken)
    {
        try
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing.Token);
            return await FetchAsync(model, ending.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate) _running.Remove(model.FolderName);
            Ended?.Invoke(model);
        }
    }

    private async Task<string?> FetchAsync(LocalModel model, CancellationToken cancellationToken)
    {
        var work = WorkFolder;
        var archive = Path.Combine(work, model.FolderName + ".tar.bz2");
        var staging = Path.Combine(work, model.FolderName + "-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(work);
            _log.Info($"Getting the {model.Name} model ({model.Bytes / 1_000_000} MB), once.");
            await DownloadAsync(model, archive, cancellationToken).ConfigureAwait(false);
            Directory.CreateDirectory(staging);
            await _extractor.ExtractAsync(archive, staging, cancellationToken).ConfigureAwait(false);
            var unpacked = Path.Combine(staging, model.FolderName);
            if (!model.Files.All(file => File.Exists(Path.Combine(unpacked, file))))
                throw new InvalidDataException("The model archive did not hold the expected files.");
            var destination = Path.Combine(_root, model.FolderName);
            if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
            Directory.Move(unpacked, destination);
            _log.Info($"The {model.Name} model is ready.");
            return destination;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return null; }
        catch (Exception error)
        {
            if (error is InvalidDataException) lock (_gate) _spoiled.Add(model.FolderName);
            _log.Warn($"The {model.Name} model could not be fetched: {error.GetType().Name}");
            return null;
        }
        finally
        {
            TryDelete(archive);
            TryDeleteFolder(staging);
        }
    }

    private async Task DownloadAsync(LocalModel model, string path, CancellationToken cancellationToken)
    {
        // One timer for the whole download, set again before every piece. A connection that is there but
        // brings nothing would otherwise be waited for until the PC is switched off.
        using var silence = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try { await DownloadAsync(model, path, silence, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new TimeoutException("The model download went quiet."); }
    }

    private async Task DownloadAsync(LocalModel model, string path, CancellationTokenSource silence, CancellationToken cancellationToken)
    {
        silence.CancelAfter(LongestSilence);
        using var response = await _http.GetAsync(model.Source, HttpCompletionOption.ResponseHeadersRead, silence.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri is { Scheme: not "https" }) throw new InvalidDataException("The model was not served over HTTPS.");
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
        {
            var buffer = new byte[1 << 16];
            long total = 0;
            var lastReported = -1;
            while (true)
            {
                silence.CancelAfter(LongestSilence);
                var read = await source.ReadAsync(buffer, silence.Token).ConfigureAwait(false);
                if (read == 0) break;
                total += read;
                if (total > model.Bytes) throw new InvalidDataException("The model download was larger than expected.");
                hash.AppendData(buffer, 0, read);
                await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                var percent = (int)(total * 100 / model.Bytes);
                if (percent != lastReported) { lastReported = percent; Progress?.Invoke(model, total / (double)model.Bytes); }
            }
            if (total != model.Bytes) throw new IOException("The model download was cut short.");
        }
        if (!Convert.ToHexStringLower(hash.GetHashAndReset()).Equals(model.Sha256, StringComparison.Ordinal))
            throw new InvalidDataException("The model download did not match its checksum.");
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void TryDeleteFolder(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        // Ends a download, tar while it unpacks, and the wait for the next try.
        _closing.Cancel();
        _http.Dispose();
    }
}
