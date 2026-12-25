using Thambi.Core.Speech;

namespace Thambi.Core.Tests;

public class DownloadPatienceTests
{
    [Fact]
    public void ThePausesGrowAndEnd()
    {
        var pauses = Enumerable.Range(1, 10).Select(DownloadPatience.PauseAfter).TakeWhile(pause => pause is not null).Select(pause => pause!.Value).ToList();
        Assert.Equal(TimeSpan.FromMinutes(1), pauses[0]);
        Assert.Equal(5, pauses.Count);
        Assert.Equal(pauses.Distinct().Order(), pauses);
        // A PC that is on for a day has tried them all.
        Assert.True(pauses.Aggregate(TimeSpan.Zero, (sum, pause) => sum + pause) < TimeSpan.FromHours(6));
    }
}
