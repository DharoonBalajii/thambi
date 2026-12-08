using Thambi.Core.Chat;
using Xunit;

namespace Thambi.Core.Tests;

public class ChatFormatTests
{
    [Theory]
    [InlineData("k7qm-2xpa", "K7QM-2XPA")]
    [InlineData(" K7QM2XPA ", "K7QM-2XPA")]
    [InlineData("K7QM 2XPA", "K7QM-2XPA")]
    public void FriendCodes_AreNormalised(string raw, string expected) => Assert.Equal(expected, OnlineChat.NormalizedCode(raw));

    [Theory]
    [InlineData("")]
    [InlineData("K7QM-2XP")]
    [InlineData("K7QM-2XPA-9")]
    public void BadFriendCodes_AreRefused(string raw) => Assert.Null(OnlineChat.NormalizedCode(raw));

    [Fact]
    public void Text_IsTrimmedAndLimitedByCharactersPeopleSee()
    {
        Assert.Null(OnlineChat.CleanedText("   \n "));
        Assert.Equal("hi", OnlineChat.CleanedText("  hi \n"));
        var flags = string.Concat(Enumerable.Repeat("🇮🇳", 2000));   // 2000 visible flags, 8000 UTF-16 units
        Assert.Equal(2000, OnlineChat.TextElements(OnlineChat.CleanedText(flags)!));
        Assert.Equal(flags, OnlineChat.CleanedText(flags + "🇮🇳 more"));   // cut to the limit
    }

    [Fact]
    public void PollAnswers_AreRead()
    {
        const string json = """
        {"events":[
          {"event":"hello","data":{"me":{"code":"AAAA-BBBB","name":"Asha","show_online":true},"people":[{"code":"CCCC-DDDD","name":"Bala","state":"friend","public_key":null,"online":true,"last_seen":null}]}},
          {"event":"presence","data":{"code":"CCCC-DDDD","online":false,"last_seen":"2026-12-07T10:00:00Z"}},
          {"event":"message","data":{"id":"m1","from":"CCCC-DDDD","box":"AQ==","sent_at":"2026-12-07T10:00:01Z"}},
          {"event":"friends","data":{}},
          {"event":"image","data":{}},
          {"nonsense":1}
        ]}
        """;
        var events = OnlineChat.PollEvents(json)!;
        Assert.Equal(4, events.Count);
        var hello = Assert.IsType<OnlineChat.Event.Hello>(events[0]);
        Assert.Equal("Bala", hello.List.People[0].Name);
        Assert.False(Assert.IsType<OnlineChat.Event.PresenceChanged>(events[1]).Presence.Online);
        Assert.Equal("m1", Assert.IsType<OnlineChat.Event.Message>(events[2]).Incoming.Id);
        Assert.IsType<OnlineChat.Event.FriendsChanged>(events[3]);
        Assert.Null(OnlineChat.PollEvents("not json"));
        Assert.Null(OnlineChat.PollEvents("""{"error":"x"}"""));
        Assert.Null(OnlineChat.PollEvents("[1, 2]"));
        Assert.Null(OnlineChat.PollEvents("\"events\""));
        Assert.Empty(OnlineChat.PollEvents("""{"events":[1, [2], null, {"event":3,"data":{}}]}""")!);
    }

    [Fact]
    public void StreamLines_BecomeEvents()
    {
        var reader = new OnlineChat.EventReader();
        Assert.Null(reader.Read(": keep-alive"));
        Assert.Null(reader.Read("event: friends\r"));
        Assert.IsType<OnlineChat.Event.FriendsChanged>(reader.Read("data: {}"));
        Assert.Null(reader.Read("data: {}"));   // data with no event name
    }

    [Fact]
    public void StatusLines()
    {
        var now = DateTimeOffset.Parse("2026-12-07T12:00:00Z");
        OnlineChat.Person P(bool online, string? seen) => new("AAAA-BBBB", "A", "friend", null, online, seen);
        Assert.Equal("Online", OnlineChat.StatusLine(P(true, null), now));
        Assert.Equal("Offline", OnlineChat.StatusLine(P(false, null), now));
        Assert.Equal("Seen just now", OnlineChat.StatusLine(P(false, "2026-12-07T11:59:30Z"), now));
        Assert.Equal("Seen 5 min ago", OnlineChat.StatusLine(P(false, "2026-12-07T11:55:00Z"), now));
        Assert.Equal("Seen 3 h ago", OnlineChat.StatusLine(P(false, "2026-12-07T09:00:00Z"), now));
        Assert.Equal("Seen 2 d ago", OnlineChat.StatusLine(P(false, "2026-12-05T11:00:00Z"), now));
    }

    [Fact]
    public void ShownTime_TrustsTheSenderOnlyWithinLimits()
    {
        var server = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        Assert.Equal(server.AddMinutes(-5), OnlineChat.ShownTime(1_800_000_000 - 300, server));
        Assert.Equal(server, OnlineChat.ShownTime(1_800_000_000 + 3600, server));        // from the future
        Assert.Equal(server, OnlineChat.ShownTime(1_800_000_000 - 30 * 86400, server));  // a month back
        Assert.Equal(server, OnlineChat.ShownTime(double.NaN, server));
    }
}
