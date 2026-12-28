using Thambi.Core;
using Thambi.Platform.Windows.Speech;
using Xunit;

namespace Thambi.Windows.Tests;

public class RecognitionFallbackTests
{
    private sealed class Unavailable : ITranscriber
    {
        public int Attempts;
        public Task<ITranscriptionSession> OpenAsync(IReadOnlyList<string> keyterms, CancellationToken token)
        {
            Attempts++;
            token.ThrowIfCancellationRequested();
            throw new IOException();
        }
    }

    [Fact]
    public async Task ConnectionFailureFallsBackWithoutRetryingOnEachQuestion()
    {
        var cloud = new Unavailable();
        var local = new Unavailable();
        var selector = new TranscriberSelector(cloud, () => true, local);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => selector.OpenAsync([], new CancellationToken(true)));
        await Assert.ThrowsAsync<IOException>(() => selector.OpenAsync([], default));
        await Assert.ThrowsAsync<IOException>(() => selector.OpenAsync([], default));
        Assert.Equal(2, cloud.Attempts);
        Assert.Equal(2, local.Attempts);
    }
}
