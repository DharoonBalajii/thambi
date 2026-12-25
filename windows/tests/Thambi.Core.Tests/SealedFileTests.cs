using System.Text;
using System.Text.Json;
using Thambi.Core.Privacy;
using Thambi.Core.Study;

namespace Thambi.Core.Tests;

/// <summary>The files in Tests/fixtures/sealed, made with Apple's CryptoKit. Tests/sealed/main.swift reads the same ones.</summary>
public class SealedFileTests
{
    private static JsonElement Vectors()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var path = Path.Combine(folder.FullName, "Tests", "fixtures", "sealed", "files.json");
            if (File.Exists(path)) return JsonDocument.Parse(File.ReadAllText(path)).RootElement;
        }
        throw new FileNotFoundException("Tests/fixtures/sealed/files.json");
    }

    private static string Text(JsonElement one, string name) => one.GetProperty(name).GetString()!;
    private static byte[] Bytes(JsonElement one, string name) => Convert.FromBase64String(Text(one, name));

    [Fact]
    public void FilesFromTheMac_OpenAndAreSealedTheSameWay()
    {
        var all = Vectors().GetProperty("opens").EnumerateArray().ToArray();
        Assert.Equal(5, all.Length);
        foreach (var one in all)
        {
            var file = Bytes(one, "file");
            var plain = Encoding.UTF8.GetBytes(Text(one, "text"));
            Assert.True(SealedFile.IsSealed(file));
            Assert.Equal(plain, SealedFile.Open(file, Bytes(one, "key"), Text(one, "name")));
            Assert.Equal(file, SealedFile.Seal(plain, Bytes(one, "key"), Text(one, "name"), Bytes(one, "nonce")));
        }
    }

    [Fact]
    public void ChangedCutAndSwappedFiles_AreRefused()
    {
        var all = Vectors().GetProperty("refused").EnumerateArray().ToArray();
        Assert.Equal(11, all.Length);
        foreach (var one in all) Assert.True(SealedFile.Open(Bytes(one, "file"), Bytes(one, "key"), Text(one, "name")) is null, Text(one, "why"));
    }

    [Fact]
    public void OpenFiles_AreNotTakenForSealedOnes()
    {
        var all = Vectors().GetProperty("notSealed").EnumerateArray().Select(one => Convert.FromBase64String(one.GetString()!)).ToArray();
        Assert.Equal(5, all.Length);
        Assert.All(all, file => Assert.False(SealedFile.IsSealed(file)));
    }

    [Fact]
    public void EverySealing_HasANonceOfItsOwn()
    {
        var key = new byte[SealedFile.KeyBytes];
        Assert.NotEqual(SealedFile.Seal([1], key, "a"), SealedFile.Seal([1], key, "a"));
    }

    [Fact]
    public void TheAskPage_SaysTheMostPressingThingOnce()
    {
        Assert.Null(KeptConversationsNotices.Choose(true, true, [], []));
        Assert.Null(KeptConversationsNotices.Choose(true, true, ["a"], ["A", "b"]));
        Assert.Equal(KeptConversationsNotice.SetAside, KeptConversationsNotices.Choose(true, true, ["a", "b"], ["a"]));
        Assert.Equal(KeptConversationsNotice.NotSaved, KeptConversationsNotices.Choose(false, false, ["a"], []));
        Assert.Equal(KeptConversationsNotice.NotOpenNow, KeptConversationsNotices.Choose(true, false, ["a"], []));
        Assert.Equal("Some saved conversations could not be opened. They were kept in Thambi's folder.", KeptConversationsNotice.SetAside.Words());
        Assert.True(KeptConversationsNotice.SetAside.CanBeDismissed());
        Assert.False(KeptConversationsNotice.NotSaved.CanBeDismissed());
        Assert.False(KeptConversationsNotice.NotOpenNow.CanBeDismissed());
    }

    [Fact]
    public void TheAskPage_SaysTheSameAsOnTheMac()
    {
        if (MacSource.Read("KeptConversationsNotice.swift") is not { } mac) return;
        foreach (var notice in Enum.GetValues<KeptConversationsNotice>()) Assert.Contains(MacSource.Quoted(notice.Words()), mac);
    }
}
