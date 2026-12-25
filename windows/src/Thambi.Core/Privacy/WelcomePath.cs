namespace Thambi.Core.Privacy;

/// <summary>The steps of the welcome, in order. The name is what settings.json holds.</summary>
public enum WelcomeStep { About, Privacy, SignIn, Microphone, Shortcut, FirstFile, Done }

/// <summary>
/// What Thambi opens with (OnboardingWindow.swift and ConsentSheet on the Mac): the welcome on a PC
/// that never had Thambi, only the agreement on one that did and has not agreed to this version, and
/// otherwise neither. The privacy step is the one that can't be skipped.
/// </summary>
public static class WelcomePath
{
    public enum Opening { None, Welcome, Privacy }

    /// <param name="saved">Null on a PC with settings from before there was a welcome.</param>
    /// <param name="acceptedVersion">What settings.json holds; 0 when nothing was ever agreed to.</param>
    public static Opening AtStart(WelcomeStep? saved, int acceptedVersion)
    {
        if (saved is { } step && step != WelcomeStep.Done) return Opening.Welcome;
        return ThambiPrivacy.HasAccepted(acceptedVersion) ? Opening.None : Opening.Privacy;
    }

    /// <summary>Where a welcome that was left in the middle goes on. Never past the agreement while that is open.</summary>
    public static WelcomeStep ComesBackTo(WelcomeStep saved, int acceptedVersion)
    {
        if (saved == WelcomeStep.Done) return WelcomeStep.About;
        return saved > WelcomeStep.Privacy && !ThambiPrivacy.HasAccepted(acceptedVersion) ? WelcomeStep.Privacy : saved;
    }

    public static bool MayGoOn(WelcomeStep step, int acceptedVersion) => step != WelcomeStep.Privacy || ThambiPrivacy.HasAccepted(acceptedVersion);

    public static WelcomeStep After(WelcomeStep step) => step >= WelcomeStep.FirstFile ? WelcomeStep.Done : step + 1;

    public static WelcomeStep Before(WelcomeStep step) => step == WelcomeStep.About ? WelcomeStep.About : step - 1;

    /// <summary>"Step 2 of 6"</summary>
    public static string Place(WelcomeStep step) => $"Step {Math.Min((int)step, (int)WelcomeStep.FirstFile) + 1} of {(int)WelcomeStep.Done}";
}
