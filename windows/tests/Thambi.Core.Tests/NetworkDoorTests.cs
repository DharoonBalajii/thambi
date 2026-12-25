using System.Text.Json;
using Thambi.Core.Privacy;
using static Thambi.Core.Privacy.NetworkDoor;

namespace Thambi.Core.Tests;

/// <summary>What may leave this PC, against the table the Mac is tested with. Nothing is ever contacted.</summary>
public class NetworkDoorTests
{
    private static readonly JsonElement Table = DoorTables.Read("addresses.json");

    private static readonly Places TestPlaces = new([Built("cloud")], Built("signIn"), Built("crashReports"));

    /// <summary>Every switch as the student would have it when everything may be used.</summary>
    private static readonly Switches AllOpen = SwitchesFrom(["onlineFriends", "wifiFriends", "crashReports", "phoneSync"]);

    private static Address Built(string key) => AddressOf(new Uri(Table.GetProperty("places").GetProperty(key).GetString()!))!.Value;

    private static Purpose PurposeOf(JsonElement row) => Purposes.Single(purpose => Id(purpose) == row.GetProperty("purpose").GetString());

    private static Use UseOf(JsonElement row) => DoorTables.Text(row, "use") switch
    {
        null => Use.Normal,
        "pairing" => Use.Pairing,
        "sync" => Use.Sync,
        "leaving" => Use.Leaving,
        var other => throw new InvalidOperationException($"no such use: {other}"),
    };

    private static Switches SwitchesFrom(IEnumerable<string?> on)
    {
        var switches = new Switches();
        foreach (var name in on)
        {
            switches = name switch
            {
                "hearsOnDevice" => switches with { HearsOnDevice = true },
                "onlineFriends" => switches with { OnlineFriends = true },
                "wifiFriends" => switches with { WifiFriends = true },
                "crashReports" => switches with { CrashReports = true },
                "phoneSync" => switches with { PhoneSync = true },
                "privateMode" => switches with { PrivateMode = true },
                _ => throw new InvalidOperationException($"no such switch: {name}"),
            };
        }
        return switches;
    }

    [Fact]
    public void EachPurpose_ReachesItsOwnAddressesAndNoOthers()
    {
        foreach (var row in DoorTables.Rows(Table, "addresses"))
        {
            var text = row.GetProperty("url").GetString()!;
            var allowed = row.GetProperty("allowed").GetBoolean();
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
            {
                Assert.False(allowed, $"{text} is not even an address");
                continue;
            }
            var refusal = RefusalFor(PurposeOf(row), UseOf(row), uri, AllOpen, TestPlaces);
            Assert.True(refusal == (allowed ? (Refusal?)null : Refusal.WrongAddress), $"{PurposeOf(row)} {(allowed ? "may" : "may not")} reach {text}, and the answer was {refusal}");
            Assert.True(allowed == Allows(PurposeOf(row), UseOf(row), uri, AllOpen, TestPlaces), $"both questions agree on {text}");
        }
    }

    [Fact]
    public void Redirects_AreFollowedOnlyWhereThePurposeMayGo()
    {
        foreach (var row in DoorTables.Rows(Table, "redirects"))
        {
            var from = row.GetProperty("from").GetString()!;
            var to = row.GetProperty("to").GetString()!;
            var refusal = RedirectRefusal(PurposeOf(row), UseOf(row), new Uri(from), new Uri(to), row.GetProperty("carriesSignIn").GetBoolean(), AllOpen, TestPlaces);
            Assert.True((refusal is null) == row.GetProperty("allowed").GetBoolean(), $"{PurposeOf(row)} from {from} to {to}: {refusal}");
        }
    }

    [Fact]
    public void Switches_OpenAndCloseTheirOwnPurpose()
    {
        foreach (var row in DoorTables.Rows(Table, "switches"))
        {
            var on = row.GetProperty("on").EnumerateArray().Select(name => name.GetString()).ToList();
            var open = IsOpen(PurposeOf(row), UseOf(row), SwitchesFrom(on));
            Assert.True(open == row.GetProperty("open").GetBoolean(), $"{PurposeOf(row)} ({UseOf(row)}) with {string.Join(", ", on)} is {(open ? "open" : "closed")}");
        }
    }

    [Fact]
    public void ARefusalSaysWhy_AndAWrongAddressIsNamedFirst()
    {
        var cloud = new Uri("https://cloud.example.test/v1/chat/stream");
        var elsewhere = new Uri("https://evil.example/");
        var closed = new Switches();
        Assert.Equal(Refusal.SwitchedOff, RefusalFor(Purpose.Friends, Use.Normal, cloud, closed, TestPlaces));
        Assert.Equal(Refusal.WrongAddress, RefusalFor(Purpose.Friends, Use.Normal, elsewhere, closed, TestPlaces));
        Assert.Equal(Refusal.SwitchedOff, RedirectRefusal(Purpose.Friends, Use.Normal, cloud, cloud, carriesSignIn: true, closed, TestPlaces));
        Assert.Contains("What leaves this PC", Sentence(Refusal.SwitchedOff));
        DoorTables.AssertPlain(Sentence(Refusal.SwitchedOff));
        DoorTables.AssertPlain(Sentence(Refusal.WrongAddress));
        DoorTables.AssertPlain(Sentence(Refusal.NotAgreed));
    }

    [Fact]
    public void WhatIsNotAnAddress_IsRefused()
    {
        Assert.Null(AddressOf(null));
        Assert.Null(AddressOf(new Uri("/v1/messages", UriKind.Relative)));
        // Letters that look like others, and a port nobody can listen on.
        Assert.Null(AddressOf(new Uri("https://cl\u043Eud.example.test/")));
        Assert.Null(AddressOf(new Uri("https://cloud.example.test:0/")));
        Assert.Equal(new Address("http", "::1", 11434), AddressOf(new Uri("http://[::1]:11434/api/chat")));
    }

    [Fact]
    public void AnAddressThatIsNotKnown_IsNotGuessed()
    {
        Assert.Empty(Addresses(Purpose.SignIn, new Places([])));
        Assert.Empty(Addresses(Purpose.CrashReports, new Places([])));
        Assert.Empty(Addresses(Purpose.LocalNetwork, TestPlaces));
    }

    [Fact]
    public void LastUsed_IsSaidInPlainWords()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_766_650_123);
        foreach (var row in DoorTables.Rows(Table, "lastUsed"))
        {
            var ago = row.GetProperty("secondsAgo");
            DateTimeOffset? last = ago.ValueKind == JsonValueKind.Null ? null : now.AddSeconds(-ago.GetInt64());
            Assert.Equal(row.GetProperty("text").GetString(), LastUsedText(last, now));
        }
    }

    [Fact]
    public void OnlyTheMinuteIsRemembered_AndDamagedTimesAreDropped()
    {
        foreach (var row in DoorTables.Rows(Table, "remembering"))
        {
            var written = Remembering(PurposeOf(row), DateTimeOffset.FromUnixTimeSeconds(row.GetProperty("at").GetInt64()), Saved(row.GetProperty("saved")));
            var expected = Saved(row.GetProperty("writes"))?.ToDictionary(pair => pair.Key, pair => pair.Value.GetInt64());
            var why = row.GetProperty("why").GetString();
            Assert.Equal($"{why}: {Said(expected)}", $"{why}: {Said(written)}");
        }
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_766_650_080), LastUsed(Purpose.Answers, Json("""{"answers":1766650080}""")));
        Assert.Null(LastUsed(Purpose.Answers, Json("""{"answers":"soon"}""")));
        Assert.Null(LastUsed(Purpose.Answers, null));
    }

    private static string Said(IEnumerable<KeyValuePair<string, long>>? times) => times is null
        ? "writes nothing"
        : string.Join(' ', times.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value}"));

    private static Dictionary<string, JsonElement>? Saved(JsonElement value) =>
        value.ValueKind == JsonValueKind.Null ? null : value.EnumerateObject().ToDictionary(property => property.Name, property => property.Value);

    private static Dictionary<string, JsonElement>? Json(string text) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(text);

    [Fact]
    public void EveryRow_HasPlainWords_AndASwitchOrAReason()
    {
        DoorTables.AssertPlain(PageIntroduction);
        foreach (var purpose in Purposes)
        {
            DoorTables.AssertPlain(Title(purpose));
            DoorTables.AssertPlain(Sentence(purpose));
            Assert.EndsWith(".", Sentence(purpose));
            var hasSwitch = purpose is Purpose.Speech or Purpose.Friends or Purpose.CrashReports or Purpose.LocalNetwork;
            Assert.Equal(hasSwitch, WithoutSwitch(purpose) is null);
        }
        Assert.NotEqual(Sentence(Purpose.Phone), Sentence(Purpose.Phone, sendsToPhone: true));
        Assert.Equal(9, Purposes.Select(Id).Distinct().Count());
        foreach (var exception in KnownExceptions)
        {
            DoorTables.AssertPlain(exception.Reason);
            Assert.NotEmpty(exception.Files);
        }
    }

    [Fact]
    public void HearingOnThisPc_PromisesOnlyWhatIsTrue()
    {
        Assert.Null(HearingOnDevice.Note(canRunModel: true, hasModel: true));
        Assert.Equal(HearingOnDevice.Explanation, HearingOnDevice.ExplanationFor(canRunModel: true, hasModel: true));
        foreach (var (canRun, has) in new[] { (true, false), (false, false), (false, true) })
        {
            var said = HearingOnDevice.ExplanationFor(canRun, has);
            Assert.Contains("Microsoft", said);
            Assert.DoesNotContain("never sent", said);
            Assert.Contains("Microsoft", HearingOnDevice.WhileOn(canRun, has, isPrivate: false));
            Assert.Contains("type your questions", HearingOnDevice.WhileOn(canRun, has, isPrivate: true));
            DoorTables.AssertPlain(said);
        }
        Assert.Contains("heard on this PC", HearingOnDevice.WhileOn(canRunModel: true, hasModel: true, isPrivate: true));
        Assert.Null(HearingOnDevice.WhileOff(canRunModel: true, hasModel: true));
        Assert.Equal(HearingOnDevice.WindowsHearsTyping, HearingOnDevice.WhileOff(canRunModel: true, hasModel: false));
        Assert.Equal(HearingOnDevice.WindowsHearsTyping, HearingOnDevice.WhileOff(canRunModel: false, hasModel: false));
        DoorTables.AssertPlain(HearingOnDevice.WindowsHearsTyping);
        DoorTables.AssertPlain(HearingOnDevice.Title);
        DoorTables.AssertPlain(HearingOnDevice.NotInPrivateMode);
    }
}

/// <summary>Folders that a cloud service copies.</summary>
public class CloudFolderTests
{
    private const string Home = @"C:\Users\asha";

    [Theory]
    [InlineData(@"C:\Users\asha\AppData\Local\Thambi", null)]            // the usual folder
    [InlineData(@"C:\Users\asha\OneDrive\Thambi", "OneDrive")]
    [InlineData(@"c:\users\ASHA\onedrive\thambi", "OneDrive")]
    [InlineData(@"C:/Users/asha/OneDrive/Thambi", "OneDrive")]
    [InlineData(@"\\?\C:\Users\asha\OneDrive\Thambi", "OneDrive")]
    [InlineData(@"C:\Users\asha\OneDrive - Some School\Thambi", "OneDrive")]
    [InlineData(@"C:\Users\asha\OneDrive notes\Thambi", null)]           // only the whole name counts
    [InlineData(@"C:\Users\asha\My OneDrive\Thambi", null)]
    [InlineData(@"C:\Users\asha\Dropbox\study\Thambi", "Dropbox")]
    [InlineData(@"C:\Users\asha\Google Drive\Thambi", "Google Drive")]
    [InlineData(@"G:\My Drive\Thambi", "Google Drive")]
    [InlineData(@"C:\Users\asha\iCloudDrive\Thambi", "iCloud Drive")]
    [InlineData(@"C:\Users\asha", null)]
    [InlineData(@"C:\Users\ravi\Dropbox\Thambi", null)]                  // another student's folder
    [InlineData(@"D:\Cloud\School\Thambi", "OneDrive")]                   // OneDrive moved somewhere else
    [InlineData(@"D:\Cloud\Thambi", null)]
    [InlineData("", null)]
    [InlineData(@"\", null)]
    public void TheServiceIsFoundByWholeFolderNames(string path, string? service) =>
        Assert.Equal(service, CloudFolder.ServiceCopying(path, Home, [null, "", @"D:\Cloud\School\"]));

    [Fact]
    public void AnEmptyPlace_HoldsNothing()
    {
        Assert.Null(CloudFolder.ServiceCopying(@"C:\a", [new CloudFolder.Place("x", "")]));
        Assert.Null(CloudFolder.ServiceCopying(@"C:\a", "", []));
        DoorTables.AssertPlain(CloudFolder.Warning("OneDrive"));
    }
}
