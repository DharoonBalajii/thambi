namespace Thambi.Core.Privacy;

/// <summary>The two documents the student agrees to. They ship with the app in its Legal folder.</summary>
public enum LegalDocument { Privacy, Terms }

/// <summary>
/// The agreement asked for before first use (ThambiPrivacy.swift): the Privacy Policy and the Terms
/// of Use come with the app and must be agreed to, and a new version asks again. The number agreed
/// to is kept in settings.json. Files need nothing here: %LOCALAPPDATA% is this Windows user's own.
/// </summary>
public static class ThambiPrivacy
{
    /// <summary>
    /// The same number as currentVersion in ThambiPrivacy.swift; a test compares the two. Raise both
    /// whenever Legal/PRIVACY.md or Legal/TERMS.md changes in a way people must see.
    /// </summary>
    public const int CurrentVersion = 10;

    /// <param name="acceptedVersion">What settings.json holds; 0 when nothing was ever agreed to.</param>
    public static bool HasAccepted(int acceptedVersion) => acceptedVersion >= CurrentVersion;

    public static string Title(this LegalDocument document) => document switch
    {
        LegalDocument.Privacy => "Privacy Policy",
        _ => "Terms of Use",
    };

    public static string FileName(this LegalDocument document) => document switch
    {
        LegalDocument.Privacy => "PRIVACY.md",
        _ => "TERMS.md",
    };

    public const string MissingDocumentText = "This document is missing from the app. Read it in the project's Legal folder.";

    public const string ConsentTitle = "Before you start";
    public const string ConsentFooter = "By continuing you agree to both.";
    public const string QuitTitle = "Quit";
    public const string AgreeTitle = "Agree and continue";

    /// <summary>What the agreement says before the two documents, in the Mac's order and words for this PC.</summary>
    public static readonly IReadOnlyList<string> ConsentPoints =
    [
        "Your materials, notes, flashcards and messages stay on this PC. Thambi has no analytics and no advertising.",
        "When you ask something, your question and the few passages it needs go through Thambi Cloud to the AI service. The server keeps only counts and cost.",
        "A spoken question sends its audio to the speech service and one picture of your screen to the AI service. You can have questions heard on this PC instead.",
        "Friends is off until you turn it on. On the same Wi-Fi it works directly between PCs. Online friends goes through the Thambi server, locked so that the server can't read your messages.",
        "Answers come from an AI model and can be wrong. Check what matters, and follow your college's rules on your own work.",
    ];
}
