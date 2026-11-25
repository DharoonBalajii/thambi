using Thambi.Core.Input;

namespace Thambi.Core.Dictation;

/// <summary>The keys held to dictate into the app in front. Always with the Windows key, which the ask shortcut never uses.</summary>
public enum DictationShortcutOption { Off, ControlWindows, AltWindows, ShiftWindows }

public static class DictationShortcut
{
    public static readonly IReadOnlyList<DictationShortcutOption> MenuOrder =
        [DictationShortcutOption.Off, DictationShortcutOption.ControlWindows, DictationShortcutOption.AltWindows, DictationShortcutOption.ShiftWindows];

    public static string MenuTitle(this DictationShortcutOption option) => option switch
    {
        DictationShortcutOption.ControlWindows => "Ctrl + Windows",
        DictationShortcutOption.AltWindows => "Alt + Windows",
        DictationShortcutOption.ShiftWindows => "Shift + Windows",
        _ => "Off",
    };
}

/// <summary>
/// Raw keys to dictation signals: exactly the chosen modifiers down means Pressed; any other key
/// while they are held means it was some other shortcut (Windows + Shift + S), so Cancelled.
/// </summary>
public sealed class DictationKeyMachine(DictationShortcutOption option = DictationShortcutOption.Off)
{
    private readonly HashSet<int> _down = [];
    private bool _isHeld;
    private bool _isSuppressedUntilRelease;

    public DictationShortcutOption Option { get; private set; } = option;

    public void ChangeOption(DictationShortcutOption option)
    {
        Option = option;
        _isHeld = false;
        _isSuppressedUntilRelease = _down.Count > 0;
    }

    /// <summary>Drops keys the OS no longer reports as down (a lock screen swallows key-ups).</summary>
    public void Resync(Func<int, bool> isPhysicallyDown)
    {
        _down.RemoveWhere(vk => !isPhysicallyDown(vk));
        if (_down.Count == 0) _isSuppressedUntilRelease = false;
    }

    private bool Any(int left, int right, int either) => _down.Contains(left) || _down.Contains(right) || _down.Contains(either);

    private bool ModifiersMatch
    {
        get
        {
            var control = Any(VirtualKeys.LeftControl, VirtualKeys.RightControl, VirtualKeys.Control);
            var alt = Any(VirtualKeys.LeftMenu, VirtualKeys.RightMenu, VirtualKeys.Menu);
            var shift = Any(VirtualKeys.LeftShift, VirtualKeys.RightShift, VirtualKeys.Shift);
            var windows = _down.Contains(VirtualKeys.LeftWindows) || _down.Contains(VirtualKeys.RightWindows);
            return windows && Option switch
            {
                DictationShortcutOption.ControlWindows => control && !alt && !shift,
                DictationShortcutOption.AltWindows => alt && !control && !shift,
                DictationShortcutOption.ShiftWindows => shift && !control && !alt,
                _ => false,
            };
        }
    }

    public IReadOnlyList<ShortcutSignal> Process(KeyEvent key)
    {
        if (key.IsFromThambi) return [];
        if (key.IsDown)
        {
            if (!_down.Add(key.VirtualKey)) return [];
            if (!VirtualKeys.IsModifier(key.VirtualKey) || (_isHeld && !ModifiersMatch))
            {
                var wasHeld = _isHeld;
                _isHeld = false;
                _isSuppressedUntilRelease = true;
                return wasHeld ? [ShortcutSignal.Cancelled] : [];
            }
            if (_isHeld || _isSuppressedUntilRelease || !ModifiersMatch) return [];
            _isHeld = true;
            // So letting go of the Windows key does not open the Start menu.
            return [ShortcutSignal.Pressed, ShortcutSignal.InjectMenuMask];
        }
        _down.Remove(key.VirtualKey);
        if (!_down.Any(VirtualKeys.IsModifier)) _isSuppressedUntilRelease = false;
        if (!_isHeld || ModifiersMatch) return [];
        _isHeld = false;
        return [ShortcutSignal.Released];
    }
}
