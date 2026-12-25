using System.Text;
using System.Text.Json;

namespace Thambi.Core.Privacy;

/// <summary>
/// What may leave this PC, as a rule (NetworkDoor.swift on the Mac): why Thambi opens a connection,
/// the exact addresses that purpose may reach, and the switch that closes it. Pure, so both apps are
/// held to the same table of tests (Tests/fixtures/door). The door itself is NetworkGate in
/// Thambi.Services: it asks this rule before every request and every redirect.
///
/// A few connections are opened by a library, by Windows, or by Thambi on this PC itself, and have
/// no web address to check. <see cref="KnownExceptions"/> is the whole list, with the reason for
/// each. A test reads the source and fails when any other file opens a connection of its own.
/// </summary>
public static class NetworkDoor
{
    // ---- Why a connection is opened ----

    /// <summary>The order is the order of the rows on the "What leaves this PC" page.</summary>
    public enum Purpose
    {
        /// <summary>Questions, screenshots, passages, quizzes, cards, page reading and today's limits.</summary>
        Answers,
        /// <summary>The student's voice while the talk keys are held.</summary>
        Speech,
        SignIn,
        Friends,
        Phone,
        /// <summary>Thambi's voice and the speech model it hears with, downloaded once.</summary>
        VoiceModel,
        CrashReports,
        /// <summary>A model running on this PC. Not in Thambi for Windows; here so both apps keep one table.</summary>
        LocalModel,
        /// <summary>Friends on the same Wi-Fi. PCs find each other, not a web address, so no address
        /// ever passes for this one. It is here for its switch and its row on the page.</summary>
        LocalNetwork,
    }

    /// <summary>Two purposes have parts that open at different times.</summary>
    public enum Use
    {
        Normal,
        /// <summary>Phone: the pairing code, the list of phones and "Delete synced data", when the student
        /// opens "Connect phone". Deleting works while sending is switched off.</summary>
        Pairing,
        /// <summary>Phone: notes and cards. Needs its own switch, off until the student turns it on.</summary>
        Sync,
        /// <summary>Friends: taking the student's profile off the server. It must work after online
        /// friends has been switched off, or the profile could never be removed.</summary>
        Leaving,
    }

    public static readonly IReadOnlyList<Purpose> Purposes = Enum.GetValues<Purpose>();

    /// <summary>The name kept on disk, the same on both sides, so it never changes.</summary>
    public static string Id(Purpose purpose) => purpose switch
    {
        Purpose.Answers => "answers",
        Purpose.Speech => "speech",
        Purpose.SignIn => "signIn",
        Purpose.Friends => "friends",
        Purpose.Phone => "phone",
        Purpose.VoiceModel => "voiceModel",
        Purpose.CrashReports => "crashReports",
        Purpose.LocalModel => "localModel",
        Purpose.LocalNetwork => "localNetwork",
        _ => throw new ArgumentOutOfRangeException(nameof(purpose)),
    };

    // ---- Where it may go ----

    /// <param name="Port">Null means any port, which only a model on this PC has.</param>
    public readonly record struct Address(string Scheme, string Host, int? Port)
    {
        public static Address Https(string host) => new("https", host, 443);
    }

    /// <summary>The addresses that are not fixed here: the app knows them from its own settings.</summary>
    /// <param name="Cloud">Thambi Cloud.</param>
    /// <param name="SignIn">The account service. Null on Windows: the browser goes there, not Thambi.</param>
    /// <param name="CrashReports">Sentry's address, built into the app.</param>
    public sealed record Places(IReadOnlyList<Address> Cloud, Address? SignIn = null, Address? CrashReports = null);

    public const string SpeechHost = "streaming.assemblyai.com";
    /// <summary>GitHub, and the two hosts it sends a release download on to.</summary>
    public static readonly IReadOnlyList<string> DownloadHosts = ["github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"];
    public static readonly IReadOnlyList<string> ThisComputer = ["127.0.0.1", "localhost", "::1"];

    /// <summary>Every address a purpose may reach.</summary>
    public static IReadOnlyList<Address> Addresses(Purpose purpose, Places places)
    {
        var addresses = new List<Address>();
        switch (purpose)
        {
            case Purpose.Answers:
            case Purpose.Friends:
            case Purpose.Phone:
                addresses.AddRange(places.Cloud);
                break;
            case Purpose.Speech:
                addresses.AddRange(places.Cloud);
                addresses.Add(Address.Https(SpeechHost));
                addresses.Add(new Address("wss", SpeechHost, 443));
                break;
            case Purpose.SignIn:
                addresses.AddRange(places.Cloud);
                if (places.SignIn is { } signIn) addresses.Add(signIn);
                break;
            case Purpose.VoiceModel:
                addresses.AddRange(DownloadHosts.Select(Address.Https));
                break;
            case Purpose.CrashReports:
                if (places.CrashReports is { } reports) addresses.Add(reports);
                break;
            case Purpose.LocalModel:
                foreach (var host in ThisComputer)
                {
                    addresses.Add(new Address("http", host, null));
                    addresses.Add(new Address("https", host, null));
                }
                break;
            case Purpose.LocalNetwork:
                break;
        }
        return addresses;
    }

    /// <summary>
    /// The scheme, host and port an address really goes to, or null when it has none. One that
    /// carries a user name ("https://api.example@evil.example/") has none on purpose: that is how a
    /// link is made to look like it goes somewhere else. Capitals are the same host; nothing else is
    /// tidied, so a dot at the end or a letter from another alphabet never becomes an allowed host.
    /// </summary>
    public static Address? AddressOf(Uri? uri)
    {
        if (uri is not { IsAbsoluteUri: true } || uri.UserInfo.Length > 0 || uri.Port <= 0) return null;
        if (uri.Host.Length == 0 || !Ascii.IsValid(uri.Host)) return null;
        // An IPv6 address is written in brackets in a URL; IdnHost is the same address without them.
        var host = uri.HostNameType == UriHostNameType.IPv6 ? uri.IdnHost : uri.Host;
        return new Address(uri.Scheme.ToLowerInvariant(), host.ToLowerInvariant(), uri.Port);
    }

    // ---- The switches ----

    /// <summary>The settings that open and close a purpose. All closed is the starting point, so a
    /// switch that could not be read closes its purpose.</summary>
    public sealed record Switches
    {
        /// <summary>"Hear questions on this PC": no voice is sent.</summary>
        public bool HearsOnDevice { get; init; }
        public bool OnlineFriends { get; init; }
        public bool WifiFriends { get; init; }
        public bool CrashReports { get; init; }
        public bool PhoneSync { get; init; }
        public bool PrivateMode { get; init; }
    }

    /// <summary>Whether a purpose is open, whatever the address.</summary>
    public static bool IsOpen(Purpose purpose, Use use, Switches switches) => (purpose, use) switch
    {
        (Purpose.Answers or Purpose.SignIn or Purpose.VoiceModel or Purpose.LocalModel, Use.Normal) => true,
        (Purpose.Phone, Use.Pairing) or (Purpose.Friends, Use.Leaving) => true,
        (Purpose.Speech, Use.Normal) => !switches.HearsOnDevice && !switches.PrivateMode,
        (Purpose.Friends, Use.Normal) => switches.OnlineFriends && !switches.PrivateMode,
        (Purpose.Phone, Use.Sync) => switches.PhoneSync && !switches.PrivateMode,
        (Purpose.CrashReports, Use.Normal) => switches.CrashReports && !switches.PrivateMode,
        (Purpose.LocalNetwork, Use.Normal) => switches.WifiFriends && !switches.PrivateMode,
        // A part the purpose does not have.
        _ => false,
    };

    // ---- The answer ----

    public enum Refusal
    {
        /// <summary>The purpose may not reach this address.</summary>
        WrongAddress,
        /// <summary>The student has it switched off, or private mode is on.</summary>
        SwitchedOff,
        /// <summary>The privacy policy has not been agreed to. Then nothing goes, whatever it is for.
        /// The door itself says so (NetworkGate): the rules here are about purposes.</summary>
        NotAgreed,
    }

    /// <summary>What the student is told.</summary>
    public static string Sentence(Refusal refusal) => refusal switch
    {
        Refusal.SwitchedOff => "This is switched off. You can change it in What leaves this PC.",
        Refusal.NotAgreed => "Thambi sends nothing before you have agreed to the privacy policy. Open Thambi to read it.",
        _ => "Thambi stopped a connection to an address it doesn't use.",
    };

    /// <summary>Null when the request may go. A wrong address is named first, whatever the switches say.</summary>
    public static Refusal? RefusalFor(Purpose purpose, Use use, Uri? uri, Switches switches, Places places)
    {
        if (AddressOf(uri) is not { } target || !Addresses(purpose, places).Any(allowed => Matches(allowed, target))) return Refusal.WrongAddress;
        return IsOpen(purpose, use, switches) ? null : Refusal.SwitchedOff;
    }

    public static bool Allows(Purpose purpose, Use use, Uri? uri, Switches switches, Places places) =>
        RefusalFor(purpose, use, uri, switches, places) is null;

    private static bool Matches(Address allowed, Address target) =>
        allowed.Scheme == target.Scheme && allowed.Host == target.Host && (allowed.Port is null || allowed.Port == target.Port);

    /// <summary>
    /// Whether a redirect may be followed (null) or not. The new address must be one the purpose
    /// lists. A request that carries the student's sign-in stays on the address it was sent to, and
    /// a model on this PC has no reason to send Thambi anywhere else.
    /// </summary>
    public static Refusal? RedirectRefusal(Purpose purpose, Use use, Uri? from, Uri? to, bool carriesSignIn, Switches switches, Places places)
    {
        if (purpose == Purpose.LocalModel) return Refusal.WrongAddress;
        if (carriesSignIn && (AddressOf(from) is not { } start || AddressOf(to) != start)) return Refusal.WrongAddress;
        return RefusalFor(purpose, use, to, switches, places);
    }

    // ---- Connections the door does not make ----

    /// <param name="Files">The only source files that may open it.</param>
    public sealed record KnownException(string Name, Purpose Purpose, IReadOnlyList<string> Files, string Reason);

    public static readonly IReadOnlyList<KnownException> KnownExceptions =
    [
        new("Sentry", Purpose.CrashReports, ["CrashReports.cs"],
            "Sentry's own library has to be running inside the app to catch a crash. It starts only while crash reports are on."),
        new("Browser sign-in", Purpose.SignIn, ["ThambiHost.cs"],
            "Signing in opens Thambi's page in the student's own browser, which shows Clerk's sign-in."),
        new("Sign-in answer", Purpose.SignIn, ["LoopbackSignin.cs"],
            "The browser hands the finished sign-in back to Thambi on this PC. It listens on 127.0.0.1 only while the student signs in."),
        new("Same Wi-Fi friends", Purpose.LocalNetwork, ["LanTransport.cs"],
            "PCs on the same Wi-Fi find each other and connect directly. There is no web address to check."),
        new("Windows speech recognition", Purpose.Speech, ["WindowsSpeechTranscriber.cs"],
            "Windows does the listening while Thambi's own speech model is not on this PC. It can send the voice to Microsoft, and the page says so."),
    ];

    // ---- Last used ----

    /// <summary>
    /// The saved times with this purpose used now, or null when nothing has to be written. Only the
    /// minute is kept (whole seconds since 1970), never what was sent or how often. Whatever else
    /// was in the saved value and can't be right is dropped.
    /// </summary>
    public static IReadOnlyDictionary<string, long>? Remembering(Purpose purpose, DateTimeOffset now, IReadOnlyDictionary<string, JsonElement>? saved)
    {
        var minute = now.ToUnixTimeSeconds() / 60 * 60;
        if (SavedSeconds(purpose, saved) == minute) return null;
        var times = new Dictionary<string, long>();
        foreach (var known in Purposes)
            if (SavedSeconds(known, saved) is { } seconds) times[Id(known)] = seconds;
        times[Id(purpose)] = minute;
        return times;
    }

    public static DateTimeOffset? LastUsed(Purpose purpose, IReadOnlyDictionary<string, JsonElement>? saved) =>
        SavedSeconds(purpose, saved) is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;

    /// <summary>A whole number of seconds, after 1970 and before 2100. Anything else was not written by Thambi.</summary>
    private static long? SavedSeconds(Purpose purpose, IReadOnlyDictionary<string, JsonElement>? saved) =>
        saved is not null && saved.TryGetValue(Id(purpose), out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out var seconds) && seconds is >= 1 and <= 4_102_444_800 ? seconds : null;

    public static string LastUsedText(DateTimeOffset? last, DateTimeOffset now)
    {
        if (last is not { } time) return "Not used yet";
        var seconds = (now - time).TotalSeconds;
        // A minute ahead can be rounding; more means the clock was set back since.
        if (seconds < -60) return "Used before the clock was changed";
        var minutes = (int)(Math.Max(0, seconds) / 60);
        if (minutes < 1) return "Last used just now";
        if (minutes < 60) return $"Last used {Count(minutes, "minute")} ago";
        if (minutes < 24 * 60) return $"Last used {Count(minutes / 60, "hour")} ago";
        return $"Last used {Count(minutes / (24 * 60), "day")} ago";
    }

    private static string Count(int number, string word) => $"{number} {word}{(number == 1 ? "" : "s")}";

    // ---- The words on the page ----

    /// <summary>The two sentences at the top of "What leaves this PC".</summary>
    public const string PageIntroduction = "Your questions, and the screenshot or passages that go with them, are sent to Thambi Cloud and then to the AI provider. Nothing else leaves this PC unless it is listed here.";

    public static string Title(Purpose purpose) => purpose switch
    {
        Purpose.Answers => "Answers",
        Purpose.Speech => "Spoken questions",
        Purpose.SignIn => "Signing in",
        Purpose.Friends => "Online friends",
        Purpose.Phone => "Your phone",
        Purpose.VoiceModel => "Thambi's voice and hearing",
        Purpose.CrashReports => "Crash reports",
        Purpose.LocalModel => "Answers made on this PC",
        Purpose.LocalNetwork => "Friends on the same Wi-Fi",
        _ => throw new ArgumentOutOfRangeException(nameof(purpose)),
    };

    /// <summary>What is sent, and to whom.</summary>
    public static string Sentence(Purpose purpose, bool sendsToPhone = false) => purpose switch
    {
        Purpose.Answers => "What you ask, and the screenshot, passages or pages that go with it, go to Thambi Cloud, which passes them to the AI provider.",
        Purpose.Speech => "What you say while you hold the talk keys goes to AssemblyAI, which turns it into text.",
        Purpose.SignIn => "You sign in in your browser, with Clerk, which keeps Thambi accounts. Thambi Cloud gets your account number and username.",
        Purpose.Friends => "Your name, who your friends are, when you are online and your sealed messages go through Thambi Cloud. Only your friend can open a message.",
        Purpose.Phone => sendsToPhone
            ? "The notes, flashcards and dates you chose go to Thambi Cloud, where your phone fetches them."
            : "Thambi Cloud makes the code that connects your phone and keeps the list of your phones.",
        Purpose.VoiceModel => "Thambi downloads its voice, and what it needs to hear you by itself, from GitHub once. After that both work on this PC.",
        Purpose.CrashReports => "When Thambi crashes, the kind of error and where in its code it happened go to Sentry. Never your screen, questions or files.",
        Purpose.LocalModel => "Questions go to a model running on this PC and stay here.",
        Purpose.LocalNetwork => "People nearby who turned this on see your name. Your study status and messages go straight to friends you accepted, not over the internet.",
        _ => throw new ArgumentOutOfRangeException(nameof(purpose)),
    };

    /// <summary>Why a row has no switch. Null when it has one.</summary>
    public static string? WithoutSwitch(Purpose purpose) => purpose switch
    {
        Purpose.Answers => "Needed to answer",
        Purpose.SignIn => "Only when you sign in",
        Purpose.Phone => "Only when you connect a phone",
        Purpose.VoiceModel => "Nothing of yours is sent",
        Purpose.LocalModel => "Stays on this PC",
        _ => null,
    };
}
