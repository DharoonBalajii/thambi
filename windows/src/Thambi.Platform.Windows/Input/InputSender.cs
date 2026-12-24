using System.Runtime.InteropServices;
using Thambi.Core;
using Thambi.Core.ComputerControl;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Input;

/// <summary>
/// Ordinary mouse and keyboard events, marked as Thambi's own so its shortcut ignores them. Nothing
/// is scripted behind the scenes: every move is visible. Windows drops events aimed at a program
/// that runs as administrator, which is why those are refused earlier.
/// </summary>
internal static class InputSender
{
    private static bool Send(params INPUT[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) == inputs.Length;

    private static INPUT Key(int virtualKey, bool isUp)
    {
        // Arrows, Home, End, Page Up/Down, Delete and the Windows keys share scan codes with the number pad.
        var isExtended = virtualKey is >= 0x21 and <= 0x28 or 0x2D or 0x2E or 0x5B or 0x5C;
        return new INPUT
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion { ki = new KEYBDINPUT { wVk = (ushort)virtualKey, dwFlags = (isUp ? KEYEVENTF_KEYUP : 0) | (isExtended ? KEYEVENTF_EXTENDEDKEY : 0), dwExtraInfo = LowLevelKeyboardHook.InjectedMarker } },
        };
    }

    private static INPUT Character(char character, bool isUp) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wScan = character, dwFlags = KEYEVENTF_UNICODE | (isUp ? KEYEVENTF_KEYUP : 0), dwExtraInfo = LowLevelKeyboardHook.InjectedMarker } },
    };

    private static INPUT Mouse(uint flags, int x = 0, int y = 0, int data = 0) => new()
    {
        type = INPUT_MOUSE,
        U = new InputUnion { mi = new MOUSEINPUT { dx = x, dy = y, mouseData = unchecked((uint)data), dwFlags = flags, dwExtraInfo = LowLevelKeyboardHook.InjectedMarker } },
    };

    public static void Press(ControlKeyCombo combo)
    {
        var inputs = new List<INPUT>();
        if (combo.Control) inputs.Add(Key(LowLevelKeyboardHook.VK_CONTROL, false));
        if (combo.Alt) inputs.Add(Key(LowLevelKeyboardHook.VK_MENU, false));
        if (combo.Shift) inputs.Add(Key(LowLevelKeyboardHook.VK_SHIFT, false));
        inputs.Add(Key(combo.VirtualKey, false));
        inputs.Add(Key(combo.VirtualKey, true));
        if (combo.Shift) inputs.Add(Key(LowLevelKeyboardHook.VK_SHIFT, true));
        if (combo.Alt) inputs.Add(Key(LowLevelKeyboardHook.VK_MENU, true));
        if (combo.Control) inputs.Add(Key(LowLevelKeyboardHook.VK_CONTROL, true));
        Send([.. inputs]);
    }

    public static void Backspace(int count)
    {
        for (var i = 0; i < count; i++) Send(Key(0x08, false), Key(0x08, true));
    }

    /// <summary>Types text as Unicode, whatever the keyboard layout. False when Windows refused it.</summary>
    public static async Task<bool> TypeAsync(string text, bool oneKeyAtATime, CancellationToken cancellationToken)
    {
        var plain = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var size = oneKeyAtATime ? 1 : 16;
        for (var start = 0; start < plain.Length; start += size)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!SendText(plain.Substring(start, Math.Min(size, plain.Length - start)))) return false;
            await Task.Delay(oneKeyAtATime ? 25 : 8, cancellationToken).ConfigureAwait(false);
        }
        return true;
    }

    /// <summary>One short piece of text in a single burst. False when Windows refused it.</summary>
    public static bool SendText(string piece)
    {
        var inputs = new List<INPUT>();
        foreach (var character in piece)
        {
            // A line break must arrive as the Enter key: programs ignore it as a character.
            var (down, up) = character is '\n' or '\r' ? (Key(LowLevelKeyboardHook.VK_RETURN, false), Key(LowLevelKeyboardHook.VK_RETURN, true))
                : (Character(character, false), Character(character, true));
            inputs.Add(down);
            inputs.Add(up);
        }
        return Send([.. inputs]);
    }

    public static void MoveTo(PointD point)
    {
        // Absolute moves are measured 0 to 65535 across all monitors together.
        double left = GetSystemMetrics(SM_XVIRTUALSCREEN), top = GetSystemMetrics(SM_YVIRTUALSCREEN);
        double width = Math.Max(2, GetSystemMetrics(SM_CXVIRTUALSCREEN)), height = Math.Max(2, GetSystemMetrics(SM_CYVIRTUALSCREEN));
        Send(Mouse(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
            (int)Math.Round((point.X - left) * 65535 / (width - 1)), (int)Math.Round((point.Y - top) * 65535 / (height - 1))));
    }

    public static async Task ClickAsync(PointD point, bool isDouble, CancellationToken cancellationToken)
    {
        MoveTo(point);
        // A short settle lets hover states and menus catch up before the press.
        await Task.Delay(90, cancellationToken).ConfigureAwait(false);
        for (var i = 0; i < (isDouble ? 2 : 1); i++)
        {
            if (i > 0) await Task.Delay(90, cancellationToken).ConfigureAwait(false);
            Send(Mouse(MOUSEEVENTF_LEFTDOWN));
            // Never left held down, whatever happens meanwhile.
            await Task.Delay(45, CancellationToken.None).ConfigureAwait(false);
            Send(Mouse(MOUSEEVENTF_LEFTUP));
        }
    }

    public static async Task ScrollAsync(PointD point, ScrollDirection direction, int amount, CancellationToken cancellationToken)
    {
        MoveTo(point);
        await Task.Delay(80, cancellationToken).ConfigureAwait(false);
        var isVertical = direction is ScrollDirection.Up or ScrollDirection.Down;
        var notch = direction is ScrollDirection.Up or ScrollDirection.Right ? 120 : -120;
        for (var i = 0; i < amount; i++)
        {
            Send(Mouse(isVertical ? MOUSEEVENTF_WHEEL : MOUSEEVENTF_HWHEEL, data: notch));
            await Task.Delay(15, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>An unassigned key: Windows lets the program that sent the last input bring a window forward.</summary>
    public static void EarnForeground() => Send(Key(0xE8, false), Key(0xE8, true));
}
