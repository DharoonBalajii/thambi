using System.Text;
using NAudio.Wave;
using Thambi.Core.Audio;
using Thambi.Services.Transcription;

namespace Thambi.Platform.Windows.Audio;

/// <summary>Decode a user-selected recording locally. Keep one short window of PCM in memory.</summary>
public static class LectureReader
{
    public static Task<string> ReadAsync(string file, MoonshineTranscriber recognizer,
        IProgress<int> progress, CancellationToken token) => Task.Run(async () =>
    {
        if (!Path.IsPathFullyQualified(file) || !File.Exists(file)) throw new FileNotFoundException();
        using var reader = new MediaFoundationReader(file);
        var format = reader.WaveFormat;
        if (format.Channels is < 1 or > 8 || format.SampleRate is < 8000 or > 192000 ||
            format.Encoding is not (WaveFormatEncoding.Pcm or WaveFormatEncoding.IeeeFloat))
            throw new NotSupportedException();
        var converter = new PcmConverter(new CaptureFormat(format.SampleRate, format.Channels,
            format.Encoding == WaveFormatEncoding.IeeeFloat, format.BitsPerSample));
        var buffer = new byte[format.BlockAlign * 4096];
        var transcript = new StringBuilder();
        long consumed = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var start = consumed;
            await using var session = await recognizer.OpenAsync([], token).ConfigureAwait(false);
            while (consumed - start < 20L * format.AverageBytesPerSecond)
            {
                token.ThrowIfCancellationRequested();
                var read = reader.Read(buffer, 0, buffer.Length);
                if (read == 0) break;
                session.SendAudio(converter.Convert(buffer.AsSpan(0, read)));
                consumed += read;
            }
            if (start == consumed) break;
            var text = await session.FinishAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var seconds = start / format.AverageBytesPerSecond;
            if (!string.IsNullOrWhiteSpace(text))
                transcript.AppendLine($"[{seconds / 60:00}:{seconds % 60:00}] {text.Trim()}");
            progress.Report((int)(consumed / format.AverageBytesPerSecond));
        }
        return transcript.ToString().Trim();
    }, token);
}
