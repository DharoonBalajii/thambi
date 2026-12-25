using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Thambi.Core;
using Thambi.Core.Chat;
using Thambi.Core.Privacy;
using Thambi.Core.Study;
using Thambi.Services.Library;
using Thambi.Services.Social;
using Thambi.Services.Storage;

namespace Thambi.Services.Tests;

/// <summary>
/// Saved conversations and messages on the disk, when a file, the key or the disk is not as it should
/// be (Tests/sealed/main.swift has the same cases). The key store and the folder are stand-ins.
/// </summary>
public sealed class SealedFilesTests : IDisposable
{
    private static readonly byte[] KeyA = Enumerable.Repeat((byte)1, 32).ToArray();
    private static readonly byte[] KeyB = Enumerable.Repeat((byte)2, 32).ToArray();

    private readonly TempFolder _folder = new();
    private readonly AppPaths _paths;
    private readonly string _messages;

    public SealedFilesTests()
    {
        _paths = new AppPaths(_folder.File("Thambi"));
        _messages = Path.Combine(_paths.FriendsDirectory, "messages.json");
        Directory.CreateDirectory(_paths.ConversationsDirectory);
        Directory.CreateDirectory(_paths.OnlineFriendsDirectory);
    }

    public void Dispose() => _folder.Dispose();

    private sealed class Keys(SealingKey answer) : ISealingKeyStore
    {
        public SealingKey Answer { get; set; } = answer;
        public int Added { get; private set; }
        public int Asked { get; private set; }
        public Action? OnAdd { get; set; }
        public bool RefusesNewKeys { get; init; }

        public SealingKey Look() { Asked++; return Answer; }

        public void Add(byte[] key)
        {
            OnAdd?.Invoke();
            Added++;
            if (Answer is SealingKey.Missing && !RefusesNewKeys) Answer = new SealingKey.Found(key);
        }

        public void SetAside() => Answer = new SealingKey.Missing();
        public void Delete() => Answer = new SealingKey.Missing();
    }

    private static Keys With(byte[] key) => new(new SealingKey.Found(key));
    private static Keys Missing() => new(new SealingKey.Missing());
    private static Keys Locked() => new(new SealingKey.Unavailable());

    private SealedFiles Files(ISealingKeyStore keys, Func<bool>? isDiskFull = null, TimeSpan? pause = null) => new(_paths, keys, null, pause ?? TimeSpan.Zero, (path, bytes) =>
    {
        if (isDiskFull?.Invoke() == true) throw new IOException("There is not enough space on the disk.");
        SealedFiles.WriteWhole(path, bytes, replaces: true);
    });

    private string Conversation(Guid? id = null) => Path.Combine(_paths.ConversationsDirectory, (id ?? Guid.NewGuid()).ToString("D").ToUpperInvariant() + ".json");

    private static void Put(string path, string word, byte[]? key = null)
    {
        var plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { word }));
        File.WriteAllBytes(path, key is null ? plain : SealedFile.Seal(plain, key, Path.GetFileName(path)));
    }

    private static string Json(string word) => JsonSerializer.Serialize(new[] { word });

    /// <summary>The word in a file, or what became of it.</summary>
    private static string Read(SealedFiles files, string path)
    {
        var file = files.Load<string[]>(path, text => JsonSerializer.Deserialize<string[]>(text));
        return file.Value is { } words ? string.Join(",", words) : file.State.ToString();
    }

    private static string? OnDisk(string path, byte[] key) =>
        File.Exists(path) && SealedFile.Open(File.ReadAllBytes(path), key, Path.GetFileName(path)) is { } plain ? Encoding.UTF8.GetString(plain) : null;

    private static string[] Names(string folder) => Directory.GetFiles(folder).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal).ToArray();

    // ---------------------------------------------------------------- everyday

    [Fact]
    public void TheFirstSave_MakesAKeyAndNoWordCanBeRead()
    {
        var keys = Missing();
        var files = Files(keys);
        Assert.Equal("Missing", Read(files, _messages));
        Assert.Equal(0, keys.Asked);
        Assert.True(files.Save(_messages, Json("secret words")));
        Assert.Equal(1, keys.Added);
        var bytes = File.ReadAllBytes(_messages);
        Assert.True(SealedFile.IsSealed(bytes));
        Assert.DoesNotContain("secret words", Encoding.UTF8.GetString(bytes));
        Assert.Equal(["messages.json"], Names(_paths.FriendsDirectory));
        Assert.Equal("secret words", Read(Files(keys), _messages));
    }

    [Fact]
    public void TwoFoldersWithTheSameFileName_CannotBeSwapped()
    {
        var files = Files(With(KeyA));
        var online = Path.Combine(_paths.OnlineFriendsDirectory, "messages.json");
        Assert.True(files.Save(_messages, Json("wifi")) && files.Save(online, Json("online")));
        Assert.NotNull(SealedFile.Open(File.ReadAllBytes(online), KeyA, "Online/messages.json"));
        File.Copy(_messages, online, overwrite: true);
        Assert.Equal("SetAside", Read(Files(With(KeyA)), online));
    }

    // ---------------------------------------------------------------- old, open files

    [Fact]
    public void AnOldOpenFile_IsReadAndSealedOnItsNextSave()
    {
        var keys = Missing();
        var files = Files(keys);
        Put(_messages, "old");
        Assert.Equal("old", Read(files, _messages));
        Assert.Equal(0, keys.Asked);
        Assert.True(files.Save(_messages, Json("new")));
        Assert.True(SealedFile.IsSealed(File.ReadAllBytes(_messages)));
        Assert.Equal("new", Read(files, _messages));
    }

    [Fact]
    public void Launch_SealsWhatAnOlderVersionLeftOpen()
    {
        var conversations = Enumerable.Range(0, 5).Select(_ => Conversation()).ToArray();
        foreach (var path in conversations) Put(path, "talk");
        Put(_messages, "friend");
        var profile = Path.Combine(_paths.FriendsDirectory, "profile.json");
        Put(profile, "me");
        var copy = Conversation().Replace(".json", " copy.json", StringComparison.Ordinal);
        Put(copy, "copy");
        var broken = Conversation();
        File.WriteAllText(broken, "[\"half");
        string leftover = Conversation() + ".tmp", fresh = Conversation() + ".tmp";
        File.WriteAllText(leftover, "half");
        File.WriteAllText(fresh, "half");
        File.SetLastWriteTimeUtc(leftover, DateTime.UtcNow.AddHours(-2));

        var files = Files(With(KeyA));
        files.SealOldFiles();
        Assert.All(conversations, path => Assert.Equal(Json("talk"), OnDisk(path, KeyA)));
        Assert.Equal(Json("friend"), OnDisk(_messages, KeyA));
        Assert.False(SealedFile.IsSealed(File.ReadAllBytes(profile)));
        Assert.False(SealedFile.IsSealed(File.ReadAllBytes(copy)));
        Assert.Equal("[\"half", File.ReadAllText(broken));
        Assert.False(File.Exists(leftover));
        Assert.True(File.Exists(fresh));

        var before = File.ReadAllBytes(conversations[0]);
        files.SealOldFiles();
        Assert.Equal(before, File.ReadAllBytes(conversations[0]));
    }

    [Fact]
    public void Launch_LeavesAnOpenFileAsItIsWhenItCannotBeSealed()
    {
        var path = Conversation();
        Put(path, "still here");
        var before = File.ReadAllBytes(path);
        var isFull = true;
        var files = Files(With(KeyA), () => isFull);
        files.SealOldFiles();
        Assert.Equal(before, File.ReadAllBytes(path));
        var locked = Files(Locked());
        locked.SealOldFiles();
        Assert.Equal("still here", Read(locked, path));
        Assert.Equal(before, File.ReadAllBytes(path));
        isFull = false;
        files.SealOldFiles();
        Assert.Equal(Json("still here"), OnDisk(path, KeyA));
    }

    // ---------------------------------------------------------------- files that can't be opened

    [Fact]
    public void ADamagedFile_IsKeptAsideAndTheNextSaveGoesBesideIt()
    {
        Put(_messages, "words", KeyA);
        var bytes = File.ReadAllBytes(_messages);
        bytes[25] ^= 1;
        File.WriteAllBytes(_messages, bytes);
        var files = Files(With(KeyA));
        Assert.Equal("SetAside", Read(files, _messages));
        var aside = Assert.Single(Names(_paths.FriendsDirectory));
        Assert.StartsWith("messages.json.bad-", aside);
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(_paths.FriendsDirectory, aside)));
        Assert.True(files.Save(_messages, Json("new")));
        Assert.Equal(2, Names(_paths.FriendsDirectory).Length);
    }

    [Fact]
    public void ASwappedFile_IsMovedAside()
    {
        string one = Conversation(), two = Conversation();
        Put(one, "one", KeyA);
        Put(two, "two", KeyA);
        File.Copy(two, one, overwrite: true);
        var files = Files(With(KeyA));
        Assert.Equal("SetAside", Read(files, one));
        Assert.Equal("two", Read(files, two));
        Assert.Single(files.SetAsideNames(_paths.ConversationsDirectory));
    }

    [Fact]
    public void ASaveThatNeverReadTheFile_DoesNotWriteOverOneItCannotOpen()
    {
        Put(_messages, "words", KeyB);
        Assert.True(Files(With(KeyA)).Save(_messages, Json("new")));
        Assert.Equal(Json("new"), OnDisk(_messages, KeyA));
        Assert.Equal(2, Names(_paths.FriendsDirectory).Length);
    }

    // ---------------------------------------------------------------- the key

    [Fact]
    public void WhenTheKeyIsGone_ANewOneIsMadeOnlyAfterEverySealedFileWasMovedAside()
    {
        string one = Conversation(), two = Conversation(), open = Conversation();
        Put(one, "one", KeyA);
        Put(two, "two", KeyA);
        Put(open, "open");
        Put(_messages, "friend", KeyA);
        var keys = Missing();
        var left = -1;
        keys.OnAdd = () => left = new[] { one, two, _messages }.Count(File.Exists);
        var files = Files(keys);
        Assert.Equal("SetAside", Read(files, one));
        Assert.Equal(0, keys.Added);
        Assert.True(files.Save(Conversation(), Json("new")));
        Assert.Equal(1, keys.Added);
        Assert.Equal(0, left);
        Assert.Equal(2, files.SetAsideNames(_paths.ConversationsDirectory).Count);
        Assert.Single(files.SetAsideNames(_paths.FriendsDirectory));
        Assert.Equal("open", Read(files, open));
    }

    [Fact]
    public void WhileTheKeyCannotBeRead_NothingIsWrittenMovedOrMade()
    {
        string old = Conversation(), added = Conversation();
        Put(old, "old", KeyA);
        var before = File.ReadAllBytes(old);
        var keys = Locked();
        var files = Files(keys);
        Assert.Equal("NotNow", Read(files, old));
        Assert.False(files.Save(added, Json("new")));
        Assert.False(files.Save(old, Json("over it")));
        Assert.False(files.IsSaved(added));
        files.Finish();
        Assert.Equal(0, keys.Added);
        Assert.Equal(before, File.ReadAllBytes(old));
        Assert.Equal([Path.GetFileName(old)], Names(_paths.ConversationsDirectory));
        Assert.Equal("new", Read(files, added));

        keys.Answer = new SealingKey.Found(KeyA);
        Assert.True(files.Save(_messages, Json("other")));
        Assert.Equal(Json("new"), OnDisk(added, KeyA));   // the next save, of any file, takes it along
        Assert.True(files.IsSaved(added));
    }

    [Fact]
    public void ARefusingKeyStore_IsNotAskedForEveryFile()
    {
        var paths = Enumerable.Range(0, 30).Select(_ => Conversation()).ToArray();
        foreach (var path in paths) Put(path, "old", KeyA);
        var keys = Locked();
        var files = Files(keys, pause: TimeSpan.FromMinutes(1));
        Assert.All(paths, path => Assert.Equal("NotNow", Read(files, path)));
        Assert.Equal(1, keys.Asked);
        files.Save(_messages, Json("new"));
        keys.Answer = new SealingKey.Found(KeyA);
        files.Finish();
        Assert.Equal(Json("new"), OnDisk(_messages, KeyA));   // quitting asks once more, whatever the pause
    }

    [Fact]
    public void TheKeyInTheStore_IsTheOneThatIsUsed()
    {
        var keys = Missing();
        keys.OnAdd = () => keys.Answer = new SealingKey.Found(KeyB);   // another copy of Thambi was quicker
        var files = Files(keys);
        Assert.True(files.Save(_messages, Json("1")));
        Assert.Equal(Json("1"), OnDisk(_messages, KeyB));

        keys.OnAdd = null;
        keys.Answer = new SealingKey.Missing();   // someone deleted it while Thambi runs
        Assert.True(files.Save(_messages, Json("2")));
        Assert.Equal(KeyB, Assert.IsType<SealingKey.Found>(keys.Answer).Bytes);

        keys.Answer = new SealingKey.Unavailable();
        Assert.True(files.Save(_messages, Json("3")));
        Assert.Equal(Json("3"), OnDisk(_messages, KeyB));
    }

    [Fact]
    public void AKeyTheStoreDidNotKeep_SealsNothing()
    {
        var files = Files(new Keys(new SealingKey.Missing()) { RefusesNewKeys = true });
        Assert.False(files.Save(_messages, Json("mine")));
        Assert.Empty(Names(_paths.FriendsDirectory));
        Assert.Equal("mine", Read(files, _messages));
    }

    [Fact]
    public void StartingAgain_KeepsTheOldFilesAndSavesWhatWaited()
    {
        var old = Conversation();
        Put(old, "old", KeyA);
        var keys = Locked();
        var files = Files(keys);
        Assert.False(files.Save(_messages, Json("waits")));
        Assert.True(files.StartAgain());
        Assert.Single(files.SetAsideNames(_paths.ConversationsDirectory));
        Assert.Equal(1, keys.Added);
        Assert.Equal("waits", Read(Files(keys), _messages));
        Assert.False(files.StartAgain());   // the key can be read now, so there is nothing to give up
        Assert.False(Files(With(KeyA)).StartAgain());
    }

    // ---------------------------------------------------------------- the disk

    [Fact]
    public void AFullDisk_KeepsTheOldFileAndTheNewWordsInMemory()
    {
        var isFull = false;
        var files = Files(With(KeyA), () => isFull);
        Assert.True(files.Save(_messages, Json("1")));
        isFull = true;
        Assert.False(files.Save(_messages, Json("2")));
        Assert.Equal(Json("1"), OnDisk(_messages, KeyA));
        Assert.Equal("2", Read(files, _messages));
        isFull = false;
        files.Finish();
        Assert.Equal(Json("2"), OnDisk(_messages, KeyA));
    }

    [Fact]
    public void HalfAReplacement_ChangesNothing()
    {
        Put(_messages, "whole", KeyA);
        File.WriteAllText(_messages + ".tmp", "THAMBI1\nhalf");   // the power went out
        var files = Files(With(KeyA));
        Assert.Equal("whole", Read(files, _messages));
        Assert.True(files.Save(_messages, Json("next")));
        Assert.Equal(["messages.json"], Names(_paths.FriendsDirectory));
    }

    // ---------------------------------------------------------------- deleting and erasing

    [Fact]
    public void DeletingAll_TakesWhatCouldNotBeOpenedAndNothingElse()
    {
        string one = Conversation(), damaged = Conversation(), mine = Path.Combine(_paths.ConversationsDirectory, "mine.json");
        var files = Files(With(KeyA));
        files.Save(one, Json("x"));
        files.Save(Conversation(), Json("y"));
        Put(damaged, "z", KeyB);
        Put(mine, "not Thambi's");
        Assert.Equal("SetAside", Read(files, damaged));
        Assert.True(files.Delete(one));
        Assert.Equal(3, Names(_paths.ConversationsDirectory).Length);
        Assert.True(files.DeleteAll(_paths.ConversationsDirectory));
        Assert.Equal(["mine.json"], Names(_paths.ConversationsDirectory));

        var keys = Locked();
        var locked = Files(keys);
        locked.Save(_messages, Json("waits"));
        Assert.True(locked.Delete(_messages));
        keys.Answer = new SealingKey.Found(KeyA);
        locked.Finish();
        Assert.False(File.Exists(_messages));
    }

    [Fact]
    public void AfterErasing_ALateSaveMakesNoKeyAndNoFile()
    {
        var keys = Missing();
        var files = Files(keys);
        files.Save(_messages, Json("1"));
        files.Forget();
        Assert.IsType<SealingKey.Missing>(keys.Answer);
        Directory.Delete(_paths.Root, recursive: true);
        Assert.False(files.Save(_messages, Json("late")));
        files.SealOldFiles();
        files.Finish();
        Assert.False(files.StartAgain());
        Assert.Equal(1, keys.Added);
        Assert.False(Directory.Exists(_paths.Root));
    }

    // ---------------------------------------------------------------- the key file

    /// <summary>Stands in for the Windows account: another account can't undo it.</summary>
    private sealed class Account(byte mask) : IAccountProtection
    {
        public bool IsRefusing { get; set; }
        public byte[] Protect(byte[] open) => [mask, .. open.Select(b => (byte)(b ^ mask))];
        public byte[] Unprotect(byte[] wrapped) => !IsRefusing && wrapped.Length > 0 && wrapped[0] == mask
            ? wrapped.Skip(1).Select(b => (byte)(b ^ mask)).ToArray()
            : throw new CryptographicException("refused");
    }

    [Fact]
    public void TheKeyFile_IsWrappedAddedOnceAndNeverReplaced()
    {
        Directory.CreateDirectory(_paths.Root);
        var account = new Account(90);
        var keys = new ConversationKeyFile(_paths.ConversationKeyFile, account);
        Assert.IsType<SealingKey.Missing>(keys.Look());
        keys.Add(KeyA);
        Assert.Equal(KeyA, Assert.IsType<SealingKey.Found>(keys.Look()).Bytes);
        keys.Add(KeyB);
        Assert.Equal(KeyA, Assert.IsType<SealingKey.Found>(keys.Look()).Bytes);
        Assert.Equal(["conversation.key"], Names(_paths.Root));

        account.IsRefusing = true;
        Assert.IsType<SealingKey.Unavailable>(keys.Look());
        Assert.IsType<SealingKey.Unavailable>(new ConversationKeyFile(_paths.ConversationKeyFile, new Account(91)).Look());
        account.IsRefusing = false;

        // Undone without an error, but not what was kept.
        var bytes = File.ReadAllBytes(_paths.ConversationKeyFile);
        bytes[5] ^= 1;
        File.WriteAllBytes(_paths.ConversationKeyFile, bytes);
        Assert.IsType<SealingKey.Unavailable>(keys.Look());

        keys.SetAside();
        Assert.IsType<SealingKey.Missing>(keys.Look());
        keys.Add(KeyB);
        Assert.Equal(2, Names(_paths.Root).Length);
        keys.Delete();
        Assert.Empty(Names(_paths.Root));
    }

    // ---------------------------------------------------------------- the stores on top

    private ConversationStore Conversations(ISealingKeyStore keys) =>
        new(_paths.ConversationsDirectory, new SettingsStore(Path.Combine(_paths.Root, "settings.json")), files: Files(keys));

    private static SavedConversation Talk(string question) => new()
    {
        Messages = [new ConversationMessage { IsStudent = true, Text = question }, new ConversationMessage { IsStudent = false, Text = "An answer." }],
    };

    [Fact]
    public async Task Conversations_AreSealedAndComeBack()
    {
        var keys = Missing();
        var store = Conversations(keys);
        await store.LoadAsync();
        store.Save(Talk("What is a heap?"));
        var path = Assert.Single(Directory.GetFiles(_paths.ConversationsDirectory));
        Assert.True(SealedFile.IsSealed(File.ReadAllBytes(path)));
        Assert.Null(store.Notice);

        var again = Conversations(keys);
        await again.LoadAsync();
        Assert.Equal("What is a heap?", Assert.Single(again.Conversations).Title);
        Assert.True(again.Delete(again.Conversations[0].Id));
        Assert.Empty(Directory.GetFiles(_paths.ConversationsDirectory));
    }

    [Fact]
    public async Task Conversations_WaitForAKeyThatCannotBeReadYet()
    {
        var keys = Missing();
        var first = Conversations(keys);
        await first.LoadAsync();
        first.Save(Talk("Old"));
        var key = keys.Answer;

        keys.Answer = new SealingKey.Unavailable();
        var store = Conversations(keys);
        await store.LoadAsync();
        Assert.Empty(store.Conversations);
        Assert.Equal(KeptConversationsNotice.NotOpenNow, store.Notice);
        store.Save(Talk("New"));
        Assert.Equal(KeptConversationsNotice.NotSaved, store.Notice);
        Assert.Single(store.Conversations);
        Assert.Single(Directory.GetFiles(_paths.ConversationsDirectory));

        keys.Answer = key;
        store.Save(Talk("Newer"));
        await store.LoadAsync();
        Assert.Equal(["New", "Newer", "Old"], store.Conversations.Select(c => c.Title).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(3, Directory.GetFiles(_paths.ConversationsDirectory).Length);
        Assert.Null(store.Notice);
    }

    [Fact]
    public async Task Conversations_ThatCannotBeOpened_AreSaidOnce()
    {
        Put(Conversation(), "x", KeyB);
        var store = Conversations(With(KeyA));
        await store.LoadAsync();
        Assert.Equal(KeptConversationsNotice.SetAside, store.Notice);
        store.DismissNotice();
        Assert.Null(store.Notice);
        var again = Conversations(With(KeyA));
        await again.LoadAsync();
        Assert.Null(again.Notice);

        Put(Conversation(), "y", KeyB);
        var third = Conversations(With(KeyA));
        await third.LoadAsync();
        Assert.Equal(KeptConversationsNotice.SetAside, third.Notice);
        Assert.True(third.DeleteAll());
        Assert.Null(third.Notice);
        Assert.Empty(Directory.GetFiles(_paths.ConversationsDirectory));
    }

    [Fact]
    public async Task OnlineMessages_AreAcknowledgedOnlyWhenTheyAreOnTheDisk()
    {
        const string myCode = "AAAA-BBBB", friendCode = "CCCC-DDDD";
        byte[] myKey = X25519.NewPrivateKey(), friendKey = X25519.NewPrivateKey();
        var secrets = new MemorySecrets();
        secrets.Write(SecretKind.ThambiCloud, "test-token-not-real");
        secrets.Write(SecretKind.ChatIdentity, Convert.ToBase64String(myKey));
        var settings = new SettingsStore(Path.Combine(_paths.Root, "settings.json"));
        settings.Update(s => s with { OnlineFriendsEnabled = true, OnlineFriendsName = "Asha" });
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") });
        var isFull = true;
        var keys = With(KeyA);
        using var store = new OnlineFriendsStore(_paths.FriendsDirectory, secrets, () => "https://chat.example.test", settings, handler: handler, files: Files(keys, () => isFull));
        OnlineChat.Event[] News(string id) =>
        [
            new OnlineChat.Event.Hello(new OnlineChat.FriendList(new OnlineChat.Me(myCode, "Asha", true),
                [new OnlineChat.Person(friendCode, "Bala", "friend", OnlineChat.KeyString(X25519.PublicKey(friendKey)), true, null)])),
            new OnlineChat.Event.Message(new OnlineChat.Incoming("s-" + id, friendCode,
                OnlineChat.Seal("hello", id, DateTimeOffset.UtcNow, friendKey, friendCode, X25519.PublicKey(myKey), myCode), DateTimeOffset.UtcNow.ToString("O"))),
        ];
        int Acknowledged() => handler.Requests.Count(r => r.Request.RequestUri!.AbsolutePath == "/v1/chat/ack");

        await store.ProcessAsync(News("p1"), CancellationToken.None);
        Assert.Single(store.Conversation(friendCode));
        Assert.Equal(0, Acknowledged());
        isFull = false;
        await store.ProcessAsync(News("p1"), CancellationToken.None);   // the server sends it again
        Assert.Single(store.Conversation(friendCode));
        Assert.Equal(1, Acknowledged());
        var path = Path.Combine(_paths.OnlineFriendsDirectory, "messages.json");
        Assert.Contains("hello", Encoding.UTF8.GetString(SealedFile.Open(File.ReadAllBytes(path), KeyA, "Online/messages.json") ?? []));

        using var again = new OnlineFriendsStore(_paths.FriendsDirectory, secrets, () => "https://chat.example.test", settings, handler: handler, files: Files(keys));
        Assert.Equal("hello", Assert.Single(again.Conversation(friendCode)).Text);
    }

    [Fact]
    public void WifiFriends_WaitUntilTheSavedOnesCanBeOpened()
    {
        var friend = JsonSerializer.Serialize(new[] { new { id = Guid.NewGuid().ToString("D"), name = "Bala", token = new string('t', 40), addedAt = 0L } });
        var path = Path.Combine(_paths.FriendsDirectory, "friends.json");
        File.WriteAllBytes(path, SealedFile.Seal(Encoding.UTF8.GetBytes(friend), KeyA, "friends.json"));
        var before = File.ReadAllBytes(path);
        var isOn = true;
        FriendsStore Open(ISealingKeyStore keys) => new(_paths.FriendsDirectory, new LanTransport(IPAddress.Loopback, discovery: false), () => isOn, on => isOn = on, "Asha", files: Files(keys));

        var keys = Locked();
        using (var store = Open(keys))
        {
            Assert.Empty(store.Friends);
            store.Send("hi", Guid.NewGuid());
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.False(File.Exists(_messages));
            Assert.False(File.Exists(Path.Combine(_paths.FriendsDirectory, "profile.json")));   // it never started
            keys.Answer = new SealingKey.Found(KeyA);
            store.SetName("Asha R");   // starts it again
            Assert.Equal("Bala", Assert.Single(store.Friends).Name);
        }
        File.WriteAllText(path, "not a list");
        using var damaged = Open(With(KeyA));
        Assert.True(damaged.WereSetAside);
        Assert.Contains(Names(_paths.FriendsDirectory), name => name.StartsWith("friends.json.bad-", StringComparison.Ordinal));
    }
}
