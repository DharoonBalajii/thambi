using Thambi.Core.Cloud;

namespace Thambi.Core.Tests;

/// <summary>Connect phone (the same checks as "Connect phone" in Tests/core on the Mac).</summary>
public class PhoneTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_000_000);

    [Fact]
    public void Addresses()
    {
        Assert.Equal("https://api.dhelix.site/v1/devices/pair-code", ThambiPhone.PairCodeUri("https://api.dhelix.site")?.ToString());
        Assert.Equal("https://api.dhelix.site/v1/devices", ThambiPhone.DevicesUri("https://api.dhelix.site")?.ToString());
        Assert.Equal("https://api.dhelix.site/v1/devices/7", ThambiPhone.DeviceUri("https://api.dhelix.site", 7)?.ToString());
        Assert.Null(ThambiPhone.DeviceUri("https://api.dhelix.site", 0));
        Assert.Null(ThambiPhone.PairCodeUri("http://evil.example"));   // a token never travels unencrypted
    }

    [Theory]
    [InlineData("abcde fghjk", "ABCDE-FGHJK")]
    [InlineData("ABCDE-FGHJK", "ABCDE-FGHJK")]
    [InlineData("ABCDE-FGHJ0", null)]   // 0 can be read as O
    [InlineData("ABCD", null)]
    [InlineData(null, null)]
    public void Codes_AreTidiedOrRefused(string? raw, string? expected) => Assert.Equal(expected, ThambiPhone.NormalizedCode(raw));

    [Fact]
    public void PairCode_IsReadWithItsQrText()
    {
        var code = ThambiPhone.ParsePairCode("""{"code":"ABCDE-FGHJK","expires_in":300}""", Now);
        Assert.Equal("ABCDE-FGHJK", code?.Code);
        Assert.Equal("thambi-pair:ABCDE-FGHJK", code?.QrText);
        Assert.Equal(Now.AddSeconds(300), code?.ExpiresAt);
    }

    [Fact]
    public void PairCode_ALongerLifetimeIsNotTrusted() =>
        Assert.Equal(Now.AddSeconds(300), ThambiPhone.ParsePairCode("""{"code":"ABCDE-FGHJK","expires_in":86400}""", Now)?.ExpiresAt);

    [Theory]
    [InlineData("""{"code":"<script>","expires_in":300}""")]
    [InlineData("""{"code":12345}""")]
    [InlineData("not json")]
    [InlineData("")]
    public void PairCode_AStrangeAnswerIsNotShown(string body) => Assert.Null(ThambiPhone.ParsePairCode(body, Now));

    [Theory]
    [InlineData(299.2, "5:00")]   // rounds up
    [InlineData(7, "0:07")]
    [InlineData(-5, "0:00")]
    public void Countdown(double secondsLeft, string expected) =>
        Assert.Equal(expected, ThambiPhone.CountdownText(Now.AddSeconds(secondsLeft), Now));

    [Fact]
    public void Devices_AreReadAndBadRowsSkipped()
    {
        var list = ThambiPhone.ParseDevices("""{"devices":[{"id":3,"name":"Pixel 8","platform":"android","last_seen":"2026-12-10T04:00:00.000Z","notifications":1},{"id":"x"},{"id":4,"name":"  ","platform":"ios","last_seen":null,"notifications":0}]}""")!;
        Assert.Equal([3, 4], list.Select(d => d.Id));
        Assert.True(list[0].HasNotifications);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 4, 0, 0, TimeSpan.Zero), list[0].LastSeen);
        Assert.False(list[1].HasNotifications);
        Assert.Equal("iPhone", list[1].Name);
        Assert.Null(ThambiPhone.ParseDevices("{}"));
        Assert.Equal([4], ThambiPhone.NewlyConnected([list[0]], list).Select(d => d.Id));
    }

    [Theory]
    [InlineData(null, "Not seen yet")]
    [InlineData(30.0, "Active now")]
    [InlineData(5 * 60.0, "Active 5 min ago")]
    [InlineData(3 * 3600.0, "Active 3 h ago")]
    [InlineData(3 * 86400.0, "Active 3 days ago")]
    public void LastSeen(double? secondsAgo, string expected) =>
        Assert.Equal(expected, ThambiPhone.LastSeenText(secondsAgo is { } s ? Now.AddSeconds(-s) : null, Now));
}
