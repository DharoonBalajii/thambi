using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;

namespace Thambi.App.Controls;

/// <summary>Tells Narrator something that is otherwise only seen, such as an answer that is ready. Silent when no such program is running.</summary>
internal static class Announcement
{
    /// <param name="from">A control on the page, one that is not hidden.</param>
    public static void Say(FrameworkElement from, string text) =>
        FrameworkElementAutomationPeer.FromElement(from)?.RaiseNotificationEvent(
            AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, text, "Thambi");
}
