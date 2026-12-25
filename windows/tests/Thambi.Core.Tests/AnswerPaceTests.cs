using Thambi.Core.Ask;

namespace Thambi.Core.Tests;

public class AnswerPaceTests
{
    private sealed class MillisecondClock : TimeProvider
    {
        public long Now { get; set; } = 5_000;
        public override long TimestampFrequency => 1_000;
        public override long GetTimestamp() => Now;
    }

    [Fact]
    public void TheFirstWords_AreShownAtOnce()
    {
        var pace = new AnswerPace(new MillisecondClock());
        Assert.True(pace.Changed());
        Assert.Equal(TimeSpan.Zero, pace.Wait());
        Assert.False(pace.Changed()); // that one is on its way
        pace.Showing();
        Assert.True(pace.Changed());
        Assert.InRange(pace.Wait().TotalMilliseconds, 80, 84);
    }

    [Fact]
    public void AfterAPause_NothingWaits()
    {
        var clock = new MillisecondClock();
        var pace = new AnswerPace(clock);
        pace.Changed();
        pace.Showing();
        clock.Now += 84;
        Assert.True(pace.Changed());
        Assert.Equal(TimeSpan.Zero, pace.Wait());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(30)]
    [InlineData(200)]
    public void AnAnswer_IsShownAtMostTwelveTimesASecondAndToItsEnd(int millisecondsBetweenWords)
    {
        var clock = new MillisecondClock();
        var pace = new AnswerPace(clock);
        var (written, shown, showings) = (0, 0, new List<long>());
        double? due = null;
        // Three seconds of words, and then time for what is still to come: what the Ask page does.
        for (var elapsed = 0; elapsed < 3_200; elapsed++, clock.Now++)
        {
            if (elapsed < 3_000 && elapsed % millisecondsBetweenWords == 0)
            {
                written++;
                if (pace.Changed()) due = clock.Now + pace.Wait().TotalMilliseconds;
            }
            if (due is not { } time || time > clock.Now) continue;
            due = null;
            pace.Showing();
            shown = written;
            showings.Add(clock.Now);
        }
        Assert.Equal(written, shown);
        Assert.True(showings.Count <= 3 * AnswerPace.MostInASecond + 2, $"shown {showings.Count} times");
        Assert.All(showings.Zip(showings.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 83));
    }
}
