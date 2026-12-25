namespace Thambi.Core.Study;

/// <summary>What the Ask page says when saved conversations can't be opened or saved (KeptConversationsNotice.swift).</summary>
public enum KeptConversationsNotice { NotSaved, NotOpenNow, SetAside }

public static class KeptConversationsNotices
{
    /// <summary>The most pressing one, or null.</summary>
    /// <param name="setAside">The names of the files that were moved aside.</param>
    /// <param name="dismissed">Those the student was told about before.</param>
    public static KeptConversationsNotice? Choose(bool canSave, bool canOpen, IReadOnlyCollection<string> setAside, IReadOnlyCollection<string> dismissed)
    {
        if (!canSave) return KeptConversationsNotice.NotSaved;
        if (!canOpen) return KeptConversationsNotice.NotOpenNow;
        return setAside.Except(dismissed, StringComparer.OrdinalIgnoreCase).Any() ? KeptConversationsNotice.SetAside : null;
    }

    public static string Words(this KeptConversationsNotice notice) => notice switch
    {
        KeptConversationsNotice.NotSaved => "Thambi can't save this conversation right now. It stays here until you quit, and Thambi tries again after your next question.",
        KeptConversationsNotice.NotOpenNow => "Your saved conversations can't be opened right now. Nothing is lost. Thambi tries again when you come back to this page.",
        _ => "Some saved conversations could not be opened. They were kept in Thambi's folder.",
    };

    /// <summary>The other two go away by themselves.</summary>
    public static bool CanBeDismissed(this KeptConversationsNotice notice) => notice == KeptConversationsNotice.SetAside;
}
