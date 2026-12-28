using Thambi.Platform.Windows.Audio;
using Thambi.Services.Speech;
using Thambi.Services.Transcription;
using Xunit;

namespace Thambi.Windows.Tests;

public class LectureTests
{
    [Fact]
    public async Task InvalidPathIsRejectedBeforeOpeningRecognizer()
    {
        using var model = new MoonshineTranscriber(() => null);
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            LectureReader.ReadAsync("missing.wav", model, new Progress<int>(), CancellationToken.None));
    }

    [Fact]
    public async Task CancellationPreventsAccessToAudio()
    {
        using var model = new MoonshineTranscriber(() => null);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LectureReader.ReadAsync("missing.wav", model, new Progress<int>(), new CancellationToken(true)));
    }

    [Fact]
    public async Task WindowsMediaFoundationDecodesReferenceRecording()
    {
        var reference = Path.Combine(AppContext.BaseDirectory, "Voices", "marius.wav");
        Assert.True(File.Exists(reference));
        var root = Environment.GetEnvironmentVariable("THAMBI_TEST_MODELS");
        var folder = string.IsNullOrEmpty(root) ? null : Path.Combine(root, LocalModels.Moonshine.FolderName);
        using var model = new MoonshineTranscriber(() => folder);
        if (folder is null)
        {
            // The decoder should reach the model readiness check without needing a download.
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                LectureReader.ReadAsync(reference, model, new Progress<int>(), CancellationToken.None));
            Assert.Contains("speech model", error.Message);
            return;
        }
        Assert.True(Directory.Exists(folder));
        var text = await LectureReader.ReadAsync(reference, model, new Progress<int>(), CancellationToken.None);
        Assert.StartsWith("[00:00] ", text);
    }
}
