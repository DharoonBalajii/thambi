namespace Thambi.Core.Privacy;

/// <summary>
/// Private mode, as a rule (PrivateMode.swift on the Mac): one switch that closes everything Thambi
/// can do without, remembers what was open, and puts it back when it is switched off. Questions
/// still go to Thambi Cloud, or Thambi could not answer. <see cref="PrivateModeControl"/> does the
/// closing and opening. Pure, so both apps are held to the same table of tests.
/// </summary>
public static class PrivateMode
{
    /// <summary>What private mode closes, in the order it is saved.</summary>
    public enum Item
    {
        /// <summary>Spoken questions heard by the cloud service (closed: heard on this PC).</summary>
        CloudHearing,
        /// <summary>Dictated words tidied by the AI (closed: tidied on this PC).</summary>
        CloudTidying,
        CrashReports,
        OnlineFriends,
        WifiFriends,
        PhoneSync,
        /// <summary>Thambi seeing the screen.</summary>
        ScreenEye,
    }

    public static readonly IReadOnlyList<Item> Items = Enum.GetValues<Item>();

    /// <summary>The name in the saved text, the same on both sides, so it never changes.</summary>
    public static string Id(Item item) => item switch
    {
        Item.CloudHearing => "hear",
        Item.CloudTidying => "tidy",
        Item.CrashReports => "crash",
        Item.OnlineFriends => "online",
        Item.WifiFriends => "wifi",
        Item.PhoneSync => "phone",
        Item.ScreenEye => "eye",
        _ => throw new ArgumentOutOfRangeException(nameof(item)),
    };

    /// <summary>Off, or on with what was open when it was switched on.</summary>
    /// <param name="Before">Null while private mode is off.</param>
    public readonly record struct State(IReadOnlySet<Item>? Before)
    {
        public static State Off => new(null);
        public static State On(IEnumerable<Item> before) => new(before.ToHashSet());
        public bool IsOn => Before is not null;
    }

    // ---- Kept between launches ----

    /// <summary>"off", or "on hear=1 tidy=0 crash=1 online=0 wifi=0 phone=0 eye=1", where 1 was open before.</summary>
    public static string TextFor(State state) => state.Before is not { } before
        ? "off"
        : "on" + string.Concat(Items.Select(item => $" {Id(item)}={(before.Contains(item) ? 1 : 0)}"));

    /// <summary>
    /// Nothing saved is off, which is how a new PC starts. Text that can't be read counts as on with
    /// nothing remembered: something was private, and guessing could open what the student closed.
    /// An item the text does not name was not known then, so it stays closed.
    /// </summary>
    public static (State State, bool WasDamaged) Read(string? text)
    {
        if (text is null or "off") return (State.Off, false);
        var damaged = (State.On([]), true);
        var words = text.Split(' ');
        if (words[0] != "on") return damaged;
        var before = new HashSet<Item>();
        var seen = new HashSet<string>();
        foreach (var word in words.Skip(1))
        {
            var halves = word.Split('=');
            if (halves.Length != 2 || halves[1] is not ("0" or "1") || !seen.Add(halves[0])) return damaged;
            var known = Items.Where(item => Id(item) == halves[0]).ToList();
            if (known.Count == 0) return damaged;
            if (halves[1] == "1") before.Add(known[0]);
        }
        return (State.On(before), false);
    }

    // ---- Switching ----

    /// <summary>Switching it on. Switched on already, it keeps what it remembered the first time: by
    /// now everything is closed, and that is not what the student had.</summary>
    public static State SwitchedOn(State state, IEnumerable<Item> openNow) => state.IsOn ? state : State.On(openNow);

    /// <summary>What opens again when the student switches private mode off with its own switch: all of it.</summary>
    public static IReadOnlySet<Item> ReopenedBySwitchingOff(State state) => state.Before ?? new HashSet<Item>();

    /// <summary>
    /// What opens again when private mode ends because the student opened one thing by hand. That one
    /// is opened by the student's own press, so it is not in the answer. Neither is the screen:
    /// Thambi sees it again only by its own switch, or by switching private mode itself off.
    /// </summary>
    public static IReadOnlySet<Item> ReopenedByOpening(Item item, State state) =>
        (state.Before ?? new HashSet<Item>()).Where(other => other != item && other != Item.ScreenEye).ToHashSet();

    // ---- Words ----

    public const string Title = "Private mode";
    public const string Explanation = "Your questions still go to Thambi Cloud to be answered. Private mode stops everything else.";
    /// <summary>Two things the student starts by hand keep working, and the page says so.</summary>
    public const string StillWorks = "Signing in and connecting a phone still work when you open them.";
    /// <summary>Until the screen switch is there to be closed, the page must not promise that it is.</summary>
    public const string ScreenStillSent = "A spoken question still sends a picture of your screen.";
    /// <summary>After text that could not be read.</summary>
    public const string CouldNotRead = "Thambi couldn't read how private mode was set, so it is on. Nothing will be switched back on when you turn it off.";
    /// <summary>The settings file can't be written (a full disk). The Mac has no such moment.</summary>
    public const string CouldNotSave = "Thambi couldn't save that change. Check that your disk isn't full, then try again.";

    /// <summary>"Private mode is now off because you turned on online friends." Then what that did to
    /// the rest, so nothing opens or stays shut without a word.</summary>
    public static string EndedNotice(Item item, State state)
    {
        var sentences = new List<string> { $"Private mode is now off because you {Act(item)}." };
        if (ReopenedByOpening(item, state).Count > 0) sentences.Add("Your other switches are back to how they were.");
        if (item != Item.ScreenEye && state.Before is { } before && before.Contains(Item.ScreenEye)) sentences.Add("Thambi still can't see your screen.");
        return string.Join(" ", sentences);
    }

    private static string Act(Item item) => item switch
    {
        Item.CloudHearing => "stopped hearing questions on this PC",
        Item.CloudTidying => "chose AI to tidy up what you dictate",
        Item.CrashReports => "turned on crash reports",
        Item.OnlineFriends => "turned on online friends",
        Item.WifiFriends => "turned on friends on the same Wi-Fi",
        Item.PhoneSync => "turned on sending to your phone",
        Item.ScreenEye => "let Thambi see your screen",
        _ => throw new ArgumentOutOfRangeException(nameof(item)),
    };
}
