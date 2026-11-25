using Thambi.Core.ComputerControl;
using Thambi.Core.Dictation;

namespace Thambi.Platform.Windows.Input;

/// <summary>Types dictated words into the app in front, as if they came from the keyboard. The clipboard is left alone.</summary>
internal sealed class WindowsTextTyper(IControlDevice device) : ITextTyper
{
    public bool IsPasswordFocused => device.IsPasswordFocused;

    public async Task<bool> TypeAsync(string text, CancellationToken cancellationToken)
    {
        // Windows drops what is typed into a program running as administrator.
        if (device.FrontApp is null or { IsElevated: true }) return false;
        // The held keys must be up, or the first letters would be shortcuts.
        for (var i = 0; i < 20 && AnyModifierDown(); i++) await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        return await InputSender.TypeAsync(text, oneKeyAtATime: false, cancellationToken).ConfigureAwait(false);
    }

    private static bool AnyModifierDown()
    {
        foreach (var key in (ReadOnlySpan<int>)[LowLevelKeyboardHook.VK_CONTROL, LowLevelKeyboardHook.VK_MENU, LowLevelKeyboardHook.VK_SHIFT, LowLevelKeyboardHook.VK_LWIN, LowLevelKeyboardHook.VK_RWIN])
            if ((Interop.NativeMethods.GetAsyncKeyState(key) & 0x8000) != 0) return true;
        return false;
    }
}
