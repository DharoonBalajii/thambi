using System.Globalization;
using System.Text.RegularExpressions;
using Thambi.Core.Cloud;

namespace Thambi.Core.Privacy;

/// <summary>What the switch "Thambi can see my screen" says.</summary>
public sealed record EyeState
{
    public static readonly EyeState On = new(true, null);
    /// <summary>Off until the student turns it on.</summary>
    public static readonly EyeState Off = new(false, null);

    private EyeState(bool isOn, long? end)
    {
        IsOn = isOn;
        End = end;
    }

    /// <summary>Off until this moment, in whole seconds since 1970.</summary>
    public static EyeState OffUntil(long end) => new(false, end);

    public bool IsOn { get; }
    /// <summary>When an hour of "off" is over; null while the switch is on, and when it is off until turned on.</summary>
    public long? End { get; }
}

/// <summary>What the saved text means at one moment.</summary>
/// <param name="Write">Text to save now; null leaves what is saved alone.</param>
/// <param name="Introduces">The switch is known on this device from now on (the marker).</param>
/// <param name="IsForNow">Closed only because the saved text could not be asked for: ask again later.</param>
public sealed record EyeReading(EyeState State, string? Write = null, bool Introduces = false, bool IsForNow = false);

/// <summary>Thrown instead of a picture while the switch is off.</summary>
public sealed class ScreenEyeClosedException() : Exception(ScreenEye.ClosedStatus), IUserFacingError
{
    public string UserMessage => ScreenEye.ClosedStatus + ".";
}

/// <summary>
/// The rules behind the switch "Thambi can see my screen" (ScreenEye.swift on the Mac): what its
/// saved text means, when an hour of "off" is over, and what the student and the AI are told while
/// it is off.
///
/// When in doubt the eye is closed. A damaged, missing or strange text never opens it: the only
/// things that do are the student's own click, the end of the hour they chose, and the very first
/// start of a version that has the switch.
///
/// Pure, so it can be tested. The Mac has the same rules with the same test table: change both together.
/// </summary>
public static partial class ScreenEye
{
    // The saved text: "on", "off", or "off-until:1800003600".

    public const string OnText = "on";
    public const string OffText = "off";
    private const string TimedPrefix = "off-until:";
    /// <summary>Enough digits for any real date, few enough that no number overflows.</summary>
    private const int MostDigits = 12;

    /// <summary>"For 1 hour".</summary>
    public const long HourInSeconds = 3_600;
    /// <summary>Thambi never saves an end more than an hour ahead. One more than a day ahead means the
    /// text is damaged or the clock was set back, and then nobody can say when the hour is over.</summary>
    public const long FurthestEndInSeconds = 86_400;

    public static string TextFor(EyeState state)
    {
        if (state.IsOn) return OnText;
        return state.End is { } end ? TimedPrefix + end.ToString(CultureInfo.InvariantCulture) : OffText;
    }

    public static EyeState OffForAnHour(long now) => EyeState.OffUntil(now + HourInSeconds);

    /// <summary>What the saved text means at this moment. <paramref name="isIntroduced"/> is the marker:
    /// this device has had the switch before, so a missing text was removed by something and is not a
    /// first start.</summary>
    public static EyeReading Read(SecretLookup stored, long now, bool isIntroduced) => stored switch
    {
        SecretLookup.Found found => Meaning(found.Value, now) with { Introduces = !isIntroduced },
        SecretLookup.NotFound when isIntroduced => new EyeReading(EyeState.Off, OffText),
        // First start with the switch: Thambi worked with the screen before it had one.
        SecretLookup.NotFound => new EyeReading(EyeState.On, OnText, Introduces: true),
        // Could not be asked. Nothing is written over what is there.
        _ => new EyeReading(EyeState.Off, IsForNow: true),
    };

    private static EyeReading Meaning(string text, long now)
    {
        if (text == OnText) return new EyeReading(EyeState.On);
        if (text == OffText) return new EyeReading(EyeState.Off);
        if (TimedEnd(text) is not { } end || end - now > FurthestEndInSeconds) return new EyeReading(EyeState.Off, OffText);
        // The hour is over. "on" is saved, so setting the clock back can't close the eye again.
        return now >= end ? new EyeReading(EyeState.On, OnText) : new EyeReading(EyeState.OffUntil(end));
    }

    /// <summary>The end in "off-until:1800003600". Only digits, exactly as Thambi writes them.</summary>
    private static long? TimedEnd(string text)
    {
        if (!text.StartsWith(TimedPrefix, StringComparison.Ordinal)) return null;
        var digits = text[TimedPrefix.Length..];
        if (digits.Length is 0 or > MostDigits || !digits.All(char.IsAsciiDigit)) return null;
        var end = long.Parse(digits, CultureInfo.InvariantCulture);
        return end.ToString(CultureInfo.InvariantCulture) == digits ? end : null;
    }

    /// <summary>The same question while Thambi runs: null when nothing changed. The hour may be over, or the
    /// clock may have been set back so far that its end is out of reach (then: off until turned on).</summary>
    public static EyeReading? Refreshed(EyeState state, long now)
    {
        var reading = Read(new SecretLookup.Found(TextFor(state)), now, isIntroduced: true);
        return reading.State == state ? null : reading;
    }

    // Words the student reads.

    public const string Title = "Thambi can see my screen";
    public const string OffForAnHourTitle = "Off for 1 hour";
    public const string OffUntilTurnedOnTitle = "Off until I turn it on";
    public const string ClosedStatus = "Thambi can't see your screen";

    /// <summary>"Thambi can't see your screen until 4:35 pm", with the time as the student's settings write it.</summary>
    public static string StatusText(string? until) => string.IsNullOrEmpty(until) ? ClosedStatus : $"{ClosedStatus} until {until}";

    /// <summary>"4:35 pm": when an hour of "off" is over, written the way this PC writes times. Null when
    /// there is no end. An end is never more than a day ahead, so the time alone says which moment is
    /// meant.</summary>
    public static string? EndTime(EyeState state, TimeZoneInfo? zone = null, CultureInfo? culture = null) =>
        state.End is { } end
            ? TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(end), zone ?? TimeZoneInfo.Local).ToString("t", culture ?? CultureInfo.CurrentCulture)
            : null;

    // Words for the AI.

    /// <summary>Where the student finds the switch. The only words that differ on the Mac ("menu bar").</summary>
    public const string Place = "tray menu";

    /// <summary>Goes with a question about the switch itself while the eye is open, so the AI never says it
    /// switched something off. While the eye is closed every question carries the note of
    /// <see cref="MissingPicture.EyeClosed"/>.</summary>
    public const string SwitchPromptNote = $"\n\n(if i'm asking you to stop or start seeing my screen: only i can do that, by clicking, so don't say you did. in one short sentence tell me the switch \"{Title}\" is in the {Place}, then answer anything else i asked.)";

    private const string EyeWords = "(the |your |my )?(screen eye|eyes?|screen access|screen sharing|screen reading|screenshots)";

    [GeneratedRegex(
        @"\b(stop|quit|don't|dont|do not|never) (looking at|look at|watching|watch|seeing|see|reading|read|capturing|capture) (my|the) screen\b"
        + @"|\b(turn|switch) ((off|on) " + EyeWords + "|" + EyeWords + @" (off|on))\b"
        + @"|\b(close|shut|cover|open) your eyes?\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AboutTheSwitch();

    /// <summary>"Turn off the screen eye", "stop looking at my screen", "close your eyes".</summary>
    public static bool AsksAboutTheSwitch(string words) => AboutTheSwitch().IsMatch(words.Replace('\u2019', '\''));

    /// <summary>Said when the student asks Thambi to do something on the computer while the eye is closed.</summary>
    public const string CannotOperateLine = $"I can't do that while I can't see your screen. You can switch it on in the {Place}.";
}

/// <summary>Why a question goes to the AI without a picture of the screen. There is one way of answering
/// without a picture, and it has these two reasons.</summary>
public enum MissingPicture
{
    /// <summary>Today's pictures are used up.</summary>
    UsedUp,
    /// <summary>The student switched off "Thambi can see my screen".</summary>
    EyeClosed,
}

/// <param name="PicturesToSend">How many of the pictures taken may be sent.</param>
/// <param name="Missing">Null: the question goes with a picture, and Thambi may point and draw on the screen.</param>
public sealed record PicturePlan(int PicturesToSend, MissingPicture? Missing);

/// <summary>Everything that follows from a missing picture (MissingPicture in ScreenEye.swift on the Mac).</summary>
public static class MissingPictures
{
    /// <summary>The closed eye comes first: whatever was taken before it closed stays here.</summary>
    public static PicturePlan Plan(bool isEyeOpen, int picturesTaken, int? uploadsLeft)
    {
        if (!isEyeOpen) return new PicturePlan(0, MissingPicture.EyeClosed);
        var allowed = ThambiCloud.PicturesToSend(picturesTaken, uploadsLeft);
        return new PicturePlan(allowed, allowed == 0 && picturesTaken > 0 ? MissingPicture.UsedUp : null);
    }

    /// <summary>What the AI is told. Goes after the student's words, in the same message. Never in the
    /// instructions: those are kept by the AI service between questions, and one changed letter would
    /// cost them again.</summary>
    public static string PromptNote(this MissingPicture missing) =>
        missing == MissingPicture.UsedUp ? ThambiCloud.WithoutScreenPromptNote : EyeClosedPromptNote;

    private const string EyeClosedPromptNote = $"\n\n(no screenshot this time: i switched off \"{ScreenEye.Title}\", so you can't see my screen at all. answer from my words alone. don't guess what is on the screen, and don't use [POINT] or [MARK] tags. if my question needs the screen, say so in one short sentence and tell me the switch \"{ScreenEye.Title}\" is in the {ScreenEye.Place}. only i can turn it on.)";

    /// <summary>Everything that goes after the student's words with this question. What they drew on the
    /// screen (<paramref name="sketchNote"/>) only makes sense beside the picture it is drawn into.</summary>
    public static string NoteFor(string words, MissingPicture? missing, string? sketchNote)
    {
        if (missing == MissingPicture.EyeClosed) return EyeClosedPromptNote;
        return (missing?.PromptNote() ?? sketchNote ?? "") + (ScreenEye.AsksAboutTheSwitch(words) ? ScreenEye.SwitchPromptNote : "");
    }

    /// <summary>Said before the answer, so the student knows why. The closed eye is their own choice, so it
    /// is said once each time they switch it off; null when it was said already.</summary>
    public static string? SpokenNote(this MissingPicture missing, bool isClosedLineSaid)
    {
        if (missing == MissingPicture.UsedUp) return ThambiCloud.WithoutScreenSpokenNote;
        return isClosedLineSaid ? null : "I can't see your screen right now, so I'll answer from what you said. ";
    }
}
