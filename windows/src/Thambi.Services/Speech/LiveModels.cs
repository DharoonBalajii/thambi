using System.Security.Cryptography;

namespace Thambi.Services.Speech;

public static class LiveModels
{
    public const string Voice = "kokoro-int8-multi-lang-v1_0";
    private const string Zip = "https://huggingface.co/csukuangfj/sherpa-onnx-streaming-zipformer-en-20M-2023-02-17/resolve/main/";
    private const string Releases = "https://github.com/k2-fsa/sherpa-onnx/releases/download/";
    private static readonly LocalModel Kokoro = new("Kokoro", Voice,
        new Uri(Releases + "tts-models/" + Voice + ".tar.bz2"),
        "986f8279096a8feeba7debbb229c9d878cb52caed46ad53279b2a0557bf121d7", 132371493,
        ["model.int8.onnx", "voices.bin", "tokens.txt", "lexicon-us-en.txt"], "Apache-2.0");
    private static readonly (string File, int Bytes, string Hash)[] Files =
    [
        ("silero_vad.onnx", 643854, "9e2449e1087496d8d4caba907f23e0bd3f78d91fa552479bb9c23ac09cbb1fd6"),
        ("encoder-epoch-99-avg-1.int8.onnx", 42845182, "3810755ce7c3ab26b42a8bcf39d191308fa27fb0f53358823ba46141d03b7eb3"),
        ("decoder-epoch-99-avg-1.int8.onnx", 539499, "21e2a2acd961b3ac72f55be2f10f1a285e1b0b0ba010d7c0b6eab141411b163c"),
        ("joiner-epoch-99-avg-1.int8.onnx", 259572, "e085d73b593cf9b0707f370dbd656d58327d3fe36d80d849202ef81df02cb01e"),
        ("tokens.txt", 5048, "49e3c2646595fd907228b3c6787069658f67b17377c60aeb8619c4551b2316fb")
    ];

    public static async Task EnsureAsync(string root, bool neural, Action<string> report, CancellationToken token)
    {
        Directory.CreateDirectory(Path.Combine(root, "zipformer"));
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        foreach (var (file, bytes, hash) in Files)
        {
            token.ThrowIfCancellationRequested();
            var vad = file == "silero_vad.onnx";
            var path = Path.Combine(root, vad ? "" : "zipformer", file);
            bool Valid(byte[] data) => data.Length == bytes && Convert.ToHexStringLower(SHA256.HashData(data)) == hash;
            if (File.Exists(path) && new FileInfo(path).Length == bytes && Valid(await File.ReadAllBytesAsync(path, token))) continue;
            report(vad ? "Downloading Silero…" : "Downloading Zipformer…");
            using var response = await http.GetAsync((vad ? Releases + "asr-models/" : Zip) + file,
                HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            if (response.RequestMessage?.RequestUri?.Scheme != "https") throw new InvalidDataException();
            await response.Content.LoadIntoBufferAsync(bytes, token);
            var data = await response.Content.ReadAsByteArrayAsync(token);
            if (!Valid(data)) throw new InvalidDataException("Model integrity check failed.");
            var temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                await File.WriteAllBytesAsync(temp, data, token);
                File.Move(temp, path, true);
            }
            finally { File.Delete(temp); }
        }
        if (!neural) return;
        using var store = new LocalModelStore(root);
        store.Progress += (_, progress) => report($"Downloading Kokoro · {progress:P0}");
        if (await store.EnsureAsync(Kokoro, token) == null) throw new IOException("Kokoro unavailable.");
    }
}
