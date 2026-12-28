using Thambi.Core.Speech;

namespace Thambi.Core.Tests;

public class SpeechPaddingTests
{
    [Theory]
    [InlineData(false, 145)]
    [InlineData(true, 75)]
    public void RemovesOnlyExcessEdges(bool phrase, int tail)
    {
        var pcm = new byte[16000 * 2 * 3];
        pcm[16000 * 2] = 40;
        pcm[32000 * 2] = 50;
        var result = SpeechPadding.Trim(pcm, 16000, phrase);
        Assert.Equal((16001 + 16 * (35 + tail)) * 2, result.Length);
        Assert.Equal(40, result.Span[35 * 32]);
        Assert.Equal(50, result.Span[35 * 32 + 32000]);
    }

    [Fact]
    public void PreservesShortSoundsAndSkipsSilence()
    {
        byte[] sound = [0, 0, 0, 128, 0, 0];
        Assert.Equal(sound, SpeechPadding.Trim(sound, 16000, false).ToArray());
        Assert.True(SpeechPadding.Trim(new byte[32000], 16000, false).IsEmpty);
    }
}
