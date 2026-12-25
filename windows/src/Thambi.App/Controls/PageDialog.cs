using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Thambi.App.Controls;

/// <summary>Questions over a page. Windows shows one at a time, and a second one would close the app with an error: here it counts as "no".</summary>
internal static class PageDialog
{
    public static async Task<ContentDialogResult> ShowAsync(FrameworkElement page, ContentDialog dialog)
    {
        // The student may have gone to another page while this one was being prepared.
        if (page.XamlRoot is not { } root || !page.IsLoaded) return ContentDialogResult.None;
        dialog.XamlRoot = root;
        dialog.RequestedTheme = page.ActualTheme;
        try { return await dialog.ShowAsync(); }
        catch (Exception error) when (error is COMException or InvalidOperationException) { return ContentDialogResult.None; }
    }

    /// <summary>For what can't be undone: Enter and Esc both mean no.</summary>
    public static async Task<bool> ConfirmAsync(FrameworkElement page, string title, string text, string yes, string no = "Cancel") =>
        await ShowAsync(page, new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = yes,
            CloseButtonText = no,
            DefaultButton = ContentDialogButton.Close,
        }) == ContentDialogResult.Primary;
}
