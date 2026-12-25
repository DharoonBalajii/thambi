using Thambi.Core.Marks;

namespace Thambi.Core.Input;

/// <summary>The push-to-talk keys. The Windows counterparts of BuddyPushToTalkShortcut.ShortcutOption.</summary>
public enum PushToTalkShortcutOption
{
    /// <summary>Ctrl + Alt, held (the default; Control + Option on the Mac).</summary>
    ControlAlt,
    ShiftControl,
    ControlAltSpace,
    ShiftControlSpace,
}

public static class PushToTalkShortcut
{
    public const PushToTalkShortcutOption Default = PushToTalkShortcutOption.ControlAlt;

    /// <summary>The order shown in Settings, the default first.</summary>
    public static readonly IReadOnlyList<PushToTalkShortcutOption> MenuOrder =
        [PushToTalkShortcutOption.ControlAlt, PushToTalkShortcutOption.ShiftControl, PushToTalkShortcutOption.ControlAltSpace, PushToTalkShortcutOption.ShiftControlSpace];

    public static string MenuTitle(this PushToTalkShortcutOption option) => option switch
    {
        PushToTalkShortcutOption.ControlAlt => "Ctrl + Alt",
        PushToTalkShortcutOption.ShiftControl => "Shift + Ctrl",
        PushToTalkShortcutOption.ControlAltSpace => "Ctrl + Alt + Space",
        _ => "Shift + Ctrl + Space",
    };

    /// <summary>Shift is one of the keys that are held to talk, so it can't mean anything else meanwhile.</summary>
    public static bool HoldsShift(this PushToTalkShortcutOption option) => option is PushToTalkShortcutOption.ShiftControl or PushToTalkShortcutOption.ShiftControlSpace;

    /// <summary>How the shortcut is said in prompts and hints: "ctrl + alt".</summary>
    public static string DisplayText(this PushToTalkShortcutOption option) => option.MenuTitle().ToLowerInvariant();

    /// <summary>The saved shortcut for a stored value; anything unknown falls back to Ctrl + Alt.</summary>
    public static PushToTalkShortcutOption FromStoredValue(string? stored) =>
        Enum.TryParse<PushToTalkShortcutOption>(stored, ignoreCase: true, out var option) && Enum.IsDefined(option) ? option : Default;

    public const string TypeQuestionShortcutDisplayText = "Ctrl + Alt + T";
    public const string ClearMarksShortcutDisplayText = "Ctrl + Alt + X";
}

/// <summary>Virtual-key codes the state machine cares about (winuser.h).</summary>
public static class VirtualKeys
{
    public const int Escape = 0x1B;
    public const int Space = 0x20;
    public const int T = 0x54;
    public const int X = 0x58;
    public const int LeftWindows = 0x5B;
    public const int RightWindows = 0x5C;
    public const int Shift = 0x10;
    public const int Control = 0x11;
    public const int Menu = 0x12;
    public const int LeftShift = 0xA0;
    public const int RightShift = 0xA1;
    public const int LeftControl = 0xA2;
    public const int RightControl = 0xA3;
    public const int LeftMenu = 0xA4;
    public const int RightMenu = 0xA5;

    /// <summary>
    /// An unassigned key, injected once while the shortcut is held so the app in front does not
    /// treat the later Alt release as "open the menu bar" (the trick PowerToys and AutoHotkey use).
    /// </summary>
    public const int MenuMask = 0xE8;

    public static bool IsModifier(int vk) => vk is Shift or Control or Menu or LeftShift or RightShift or LeftControl or RightControl
        or LeftMenu or RightMenu or LeftWindows or RightWindows;
}

/// <summary>One key going down or up, as the low-level keyboard hook saw it.</summary>
/// <param name="TimeMs">The event's timestamp (KBDLLHOOKSTRUCT.time). AltGr shows up as two events with the same time.</param>
/// <param name="IsFromThambi">Injected by Thambi itself (marked in dwExtraInfo); never treated as the user's keys.</param>
public readonly record struct KeyEvent(int VirtualKey, bool IsDown, uint TimeMs, bool IsFromThambi = false);

public enum ShortcutSignal
{
    /// <summary>The shortcut is now held: start listening.</summary>
    Pressed,
    /// <summary>The shortcut was let go normally: stop listening and ask.</summary>
    Released,
    /// <summary>Another key was pressed while held (Ctrl + Alt + Del, an AltGr character, an app shortcut): drop the recording.</summary>
    Cancelled,
    /// <summary>Ctrl + Alt + T: open the typed-question box.</summary>
    TypeQuestion,
    /// <summary>Ctrl + Alt + X: take Thambi's marks off the screen.</summary>
    ClearMarks,
    /// <summary>A key that turns the page of a slideshow, while <see cref="KeyboardStateMachine.FollowsPageKeys"/>.</summary>
    TurnsPage,
    /// <summary>Escape anywhere: stop the answer, or else clear the marks. The key still reaches the app in front.</summary>
    Escape,
    /// <summary>The platform layer should inject <see cref="VirtualKeys.MenuMask"/> now.</summary>
    InjectMenuMask,
}

/// <summary>
/// Turns raw key events into push-to-talk signals. Pure, so every Windows keyboard quirk is
/// unit-tested here rather than discovered on a student's laptop:
///  • the hold starts the moment the keys are down (the microphone opens at once, as on the Mac);
///  • any other key while held cancels it, so Ctrl + Alt + Del, AltGr characters and app shortcuts
///    never send a question (T then opens the typed-question box, X clears Thambi's marks);
///  • AltGr (a synthetic Left Ctrl with the same timestamp as Right Alt) never counts as Ctrl + Alt;
///  • auto-repeat downs and Thambi's own injected keys are ignored;
///  • after a cancel, nothing starts again until the keys are let go;
///  • the hold never starts while another key is down, and a modifier that breaks it cancels it.
/// The hook callback must stay fast; this does a few set lookups per key.
/// </summary>
public sealed class KeyboardStateMachine
{
    private readonly HashSet<int> _down = [];
    private uint? _lastLeftControlDownTime;
    private bool _leftControlIsAltGrPhantom;
    private bool _isHeld;
    private bool _isSuppressedUntilRelease;

    public KeyboardStateMachine(PushToTalkShortcutOption option = PushToTalkShortcut.Default) => Option = option;

    public PushToTalkShortcutOption Option { get; private set; }
    public bool IsHeld => _isHeld;

    /// <summary>There are marks that belong to the page in front, so the keys that turn a slideshow's page
    /// matter. While false they are nobody's business and no signal is made of them.</summary>
    public bool FollowsPageKeys { get; set; }

    /// <summary>Changes the shortcut; a half-held old shortcut is not left "pressed".</summary>
    public void ChangeOption(PushToTalkShortcutOption option)
    {
        Option = option;
        _isHeld = false;
        _isSuppressedUntilRelease = _down.Count > 0;
    }

    /// <summary>
    /// Drops keys the OS no longer reports as down. Key-ups can be lost (Ctrl + Alt + Del switches
    /// to the secure desktop, a UAC prompt, a lock screen), which would leave a key "stuck" here.
    /// The hook calls this with GetAsyncKeyState before each modifier key-down.
    /// </summary>
    public void Resync(Func<int, bool> isPhysicallyDown)
    {
        _down.RemoveWhere(vk => !isPhysicallyDown(vk));
        if (!_down.Contains(VirtualKeys.LeftControl) || !_down.Contains(VirtualKeys.RightMenu)) _leftControlIsAltGrPhantom = false;
        if (!_down.Any(VirtualKeys.IsModifier)) _isSuppressedUntilRelease = false;
    }

    private bool IsControlDown => (_down.Contains(VirtualKeys.LeftControl) && !_leftControlIsAltGrPhantom) || _down.Contains(VirtualKeys.RightControl);
    private bool IsAltDown => _down.Contains(VirtualKeys.LeftMenu) || (_down.Contains(VirtualKeys.RightMenu) && !_leftControlIsAltGrPhantom);
    private bool IsShiftDown => _down.Contains(VirtualKeys.LeftShift) || _down.Contains(VirtualKeys.RightShift);
    private bool IsWindowsDown => _down.Contains(VirtualKeys.LeftWindows) || _down.Contains(VirtualKeys.RightWindows);

    /// <summary>A non-modifier key (other than <paramref name="except"/>) is down: the user is typing, not holding the shortcut.</summary>
    private bool IsOtherKeyDown(int except) => _down.Any(vk => vk != except && !VirtualKeys.IsModifier(vk));

    private bool UsesSpace => Option is PushToTalkShortcutOption.ControlAltSpace or PushToTalkShortcutOption.ShiftControlSpace;

    private bool ModifiersMatch => !IsWindowsDown && Option switch
    {
        PushToTalkShortcutOption.ControlAlt or PushToTalkShortcutOption.ControlAltSpace => IsControlDown && IsAltDown,
        _ => IsShiftDown && IsControlDown && !IsAltDown,
    };

    private static int Normalized(int vk) => vk switch
    {
        // Generic codes only appear from some injectors; treat them as the left key.
        VirtualKeys.Control => VirtualKeys.LeftControl,
        VirtualKeys.Menu => VirtualKeys.LeftMenu,
        VirtualKeys.Shift => VirtualKeys.LeftShift,
        _ => vk,
    };

    public IReadOnlyList<ShortcutSignal> Process(KeyEvent keyEvent)
    {
        if (keyEvent.IsFromThambi) return [];
        var vk = Normalized(keyEvent.VirtualKey);
        var signals = new List<ShortcutSignal>(2);

        if (keyEvent.IsDown)
        {
            if (!_down.Add(vk)) return signals; // auto-repeat

            if (vk == VirtualKeys.LeftControl) _lastLeftControlDownTime = keyEvent.TimeMs;
            if (vk == VirtualKeys.RightMenu && _down.Contains(VirtualKeys.LeftControl) && _lastLeftControlDownTime == keyEvent.TimeMs)
                _leftControlIsAltGrPhantom = true; // AltGr, not Ctrl + Alt

            if (vk == VirtualKeys.Escape) signals.Add(ShortcutSignal.Escape);

            if (!VirtualKeys.IsModifier(vk))
            {
                var isWithControlAndAlt = IsControlDown && IsAltDown && !IsWindowsDown;
                var isShortcutSpace = UsesSpace && vk == VirtualKeys.Space && !_isHeld && !_isSuppressedUntilRelease && ModifiersMatch && !IsOtherKeyDown(except: VirtualKeys.Space);
                if (isShortcutSpace)
                {
                    _isHeld = true;
                    signals.Add(ShortcutSignal.Pressed);
                    if (IsAltDown) signals.Add(ShortcutSignal.InjectMenuMask);
                    return signals;
                }
                if (_isHeld)
                {
                    _isHeld = false;
                    _isSuppressedUntilRelease = true;
                    signals.Add(ShortcutSignal.Cancelled);
                }
                else if (ModifiersMatch || (IsControlDown && IsAltDown))
                {
                    // Keys pressed with the modifiers before the hold began (Ctrl + Alt + Del typed fast).
                    _isSuppressedUntilRelease = true;
                }
                if (isWithControlAndAlt && vk == VirtualKeys.T) signals.Add(ShortcutSignal.TypeQuestion);
                if (isWithControlAndAlt && vk == VirtualKeys.X) signals.Add(ShortcutSignal.ClearMarks);
                if (FollowsPageKeys && MarkPersistence.TurnsThePage(vk) && !IsControlDown && !IsAltDown && !IsWindowsDown) signals.Add(ShortcutSignal.TurnsPage);
                return signals;
            }

            if (_isHeld && !ModifiersMatch)
            {
                // A modifier that breaks the combination (Alt added to Shift + Ctrl, the Windows key):
                // someone is typing another shortcut.
                _isHeld = false;
                _isSuppressedUntilRelease = true;
                signals.Add(ShortcutSignal.Cancelled);
                return signals;
            }
            if (!UsesSpace && !_isHeld && !_isSuppressedUntilRelease && ModifiersMatch && !IsOtherKeyDown(except: -1))
            {
                _isHeld = true;
                signals.Add(ShortcutSignal.Pressed);
                if (IsAltDown) signals.Add(ShortcutSignal.InjectMenuMask);
            }
            return signals;
        }

        // Key up.
        _down.Remove(vk);
        if (vk == VirtualKeys.RightMenu || (vk == VirtualKeys.LeftControl && !_down.Contains(VirtualKeys.RightMenu)))
        {
            if (!_down.Contains(VirtualKeys.LeftControl) || !_down.Contains(VirtualKeys.RightMenu)) _leftControlIsAltGrPhantom = false;
        }

        var stillHeld = UsesSpace ? _down.Contains(VirtualKeys.Space) && ModifiersMatch : ModifiersMatch;
        if (_isHeld && !stillHeld)
        {
            _isHeld = false;
            signals.Add(ShortcutSignal.Released);
        }
        if (_isSuppressedUntilRelease && !_down.Any(VirtualKeys.IsModifier)) _isSuppressedUntilRelease = false;
        return signals;
    }
}
