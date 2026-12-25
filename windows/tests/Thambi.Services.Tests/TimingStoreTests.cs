using Thambi.Core.Usage;
using Thambi.Services.Usage;

namespace Thambi.Services.Tests;

public class TimingStoreTests
{
    /// <summary>A clock that moves only when the test says so.</summary>
    private sealed class HandClock : TimeProvider
    {
        private TimeSpan _passed;
        public static readonly DateTimeOffset Start = new(2026, 12, 25, 9, 0, 0, TimeSpan.Zero);
        public void Pass(int milliseconds) => _passed += TimeSpan.FromMilliseconds(milliseconds);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _passed.Ticks;
        public override DateTimeOffset GetUtcNow() => Start + _passed;
    }

    private static void Ask(TimingStore store, HandClock clock, int wait)
    {
        store.Began(TimedKind.Spoken);
        clock.Pass(wait - 100);
        store.Reached(TimedStep.Sent);
        store.Reached(TimedStep.FirstText);
        clock.Pass(100);
        store.Reached(TimedStep.FirstSound);
    }

    [Fact]
    public async Task Waits_AreKeptAndReadAgain()
    {
        using var folder = new TempFolder();
        var clock = new HandClock();
        var file = folder.File("Thambi/timings.json");
        var changes = 0;
        using (var store = new TimingStore(file, time: clock, processStart: () => HandClock.Start.AddMilliseconds(-700)))
        {
            store.Changed += () => Interlocked.Increment(ref changes);
            Assert.Empty((await store.LoadAsync()).Questions);
            store.StartReached(StartStep.Icon);
            clock.Pass(500);
            store.StartReached(StartStep.Window);
            foreach (var wait in new[] { 2000, 2400, 9000 }) Ask(store, clock, wait);
            store.Began(TimedKind.Spoken);
            store.Forget();
            store.Reached(TimedStep.FirstSound);
            Assert.Equal(3, (await store.LoadAsync()).Questions.Count);
        }
        Assert.Equal(5, changes);

        using var reopened = new TimingStore(file, time: clock);
        var records = await reopened.LoadAsync();
        Assert.Equal([2000, 2400, 9000], records.Questions.Select(q => q.FirstSound!.Value));
        Assert.Equal((700, 1200), (Assert.Single(records.Starts).Icon!.Value, records.Starts[0].Window!.Value));
        Assert.Equal("Typical wait: 2.4 s to the first word", TimingLog.Summary(records).Title);
    }

    [Fact]
    public async Task Clear_DeletesTheFile_AndADamagedOneIsKeptBeside()
    {
        using var folder = new TempFolder();
        var file = folder.File("timings.json");
        File.WriteAllText(file, "not json");
        var clock = new HandClock();
        using var store = new TimingStore(file, time: clock);
        Ask(store, clock, 1500);
        Assert.Single((await store.LoadAsync()).Questions);
        Assert.Equal("not json", File.ReadAllText(Assert.Single(Directory.GetFiles(folder.Path, "timings.json.bad-*"))));

        Assert.True(await store.ClearAsync());
        Assert.False(File.Exists(file));
        Assert.True(await store.ClearAsync()); // nothing there
    }

    [Fact]
    public async Task AfterItIsClosed_NothingIsWritten()
    {
        using var folder = new TempFolder();
        var file = folder.File("timings.json");
        var clock = new HandClock();
        var store = new TimingStore(file, time: clock);
        store.Dispose();
        Ask(store, clock, 1500);
        store.StartReached(StartStep.Window);
        Assert.Empty((await store.LoadAsync()).Questions);
        Assert.False(File.Exists(file));
    }
}
