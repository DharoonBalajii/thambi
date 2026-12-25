using Thambi.Core.Input;
using static Thambi.Core.Input.VirtualKeys;

namespace Thambi.Core.Tests;

/// <summary>The Windows keyboard quirks, tested here rather than found on a student's laptop.</summary>
public class KeyboardTests
{
    private readonly KeyboardStateMachine _machine = new();
    private uint _time = 1000;

    private IReadOnlyList<ShortcutSignal> Down(int vk, uint? time = null, bool fromThambi = false) =>
        _machine.Process(new KeyEvent(vk, true, time ?? (_time += 10), fromThambi));

    private IReadOnlyList<ShortcutSignal> Up(int vk) => _machine.Process(new KeyEvent(vk, false, _time += 10));

    [Fact]
    public void CtrlAlt_PressesAtOnceAndReleasesOnEitherKey()
    {
        Assert.Empty(Down(LeftControl));
        Assert.Equal([ShortcutSignal.Pressed, ShortcutSignal.InjectMenuMask], Down(LeftMenu));
        Assert.True(_machine.IsHeld);
        Assert.Equal([ShortcutSignal.Released], Up(LeftMenu));
        Assert.Empty(Up(LeftControl));
        Assert.False(_machine.IsHeld);
    }

    [Fact]
    public void AutoRepeat_AndOwnInjectedKeys_AreIgnored()
    {
        Down(LeftControl);
        Down(LeftMenu);
        Assert.Empty(Down(LeftMenu));          // auto-repeat
        Assert.Empty(Down(MenuMask, fromThambi: true));
        Assert.True(_machine.IsHeld);
    }

    [Fact]
    public void AltGr_IsNotCtrlAlt()
    {
        // Windows sends a phantom Left Ctrl with the same timestamp as Right Alt.
        Assert.Empty(Down(LeftControl, 5000));
        Assert.Empty(Down(RightMenu, 5000));
        Assert.False(_machine.IsHeld);
        Assert.Empty(Down(0x51)); // AltGr + Q (@ on German keyboards): no signal at all
        Up(0x51);
        Up(RightMenu);
        Up(LeftControl);
        // A real Ctrl + Right Alt afterwards still works.
        Down(LeftControl, 6000);
        Assert.Contains(ShortcutSignal.Pressed, Down(RightMenu, 6100));
    }

    [Fact]
    public void AnotherKey_CancelsAndNothingRestartsUntilReleased()
    {
        Down(LeftControl);
        Down(LeftMenu);
        Assert.Equal([ShortcutSignal.Cancelled], Down(0x2E)); // Ctrl + Alt + Del
        Assert.False(_machine.IsHeld);
        Up(0x2E);
        Assert.Empty(Up(LeftMenu));            // no Released after a cancel
        Assert.Empty(Down(LeftMenu));          // Ctrl still down: suppressed until all let go
        Up(LeftMenu);
        Up(LeftControl);
        Down(LeftControl);
        Assert.Contains(ShortcutSignal.Pressed, Down(LeftMenu));
    }

    [Fact]
    public void KeyTypedBeforeTheHold_StillSuppresses()
    {
        // A fast Ctrl + Alt + Del where the hold never began (machine set to Shift + Ctrl).
        var machine = new KeyboardStateMachine(PushToTalkShortcutOption.ShiftControl);
        machine.Process(new KeyEvent(LeftShift, true, 1));
        machine.Process(new KeyEvent(0x41, true, 2));
        Assert.Empty(machine.Process(new KeyEvent(LeftControl, true, 3)));
    }

    [Fact]
    public void CtrlAltT_OpensTheTypedBox()
    {
        Down(LeftControl);
        Down(LeftMenu);
        Assert.Equal([ShortcutSignal.Cancelled, ShortcutSignal.TypeQuestion], Down(T));
    }

    [Fact]
    public void CtrlAltX_ClearsTheMarks()
    {
        Down(LeftControl);
        Down(LeftMenu);
        Assert.Equal([ShortcutSignal.Cancelled, ShortcutSignal.ClearMarks], Down(X));
        Up(X);
        Up(LeftMenu);
        Up(LeftControl);
        Assert.Empty(Down(X)); // an ordinary x
        Up(X);
        // AltGr + X types a character on some keyboards.
        Down(LeftControl, 5000);
        Down(RightMenu, 5000);
        Assert.Empty(Down(X));
    }

    [Fact]
    public void PageKeys_AreOnlyReportedWhileSomebodyFollowsThePage()
    {
        const int Right = 0x27, Left = 0x25;
        Assert.Empty(Down(Right));
        Up(Right);
        _machine.FollowsPageKeys = true;
        Assert.Equal([ShortcutSignal.TurnsPage], Down(Right));
        Assert.Empty(Down(Right)); // held down
        Up(Right);
        Assert.Equal([ShortcutSignal.TurnsPage], Down(Space));
        Up(Space);
        Assert.Empty(Down(0x41));
        Up(0x41);
        Down(LeftMenu);
        Assert.Empty(Down(Left)); // Alt + Left goes back in a browser: the window tells of that by itself
    }

    [Fact]
    public void Escape_IsAlwaysReported()
    {
        Assert.Equal([ShortcutSignal.Escape], Down(Escape));
    }

    [Fact]
    public void WindowsKey_BlocksTheShortcut()
    {
        Down(LeftWindows);
        Down(LeftControl);
        Assert.Empty(Down(LeftMenu));
    }

    [Fact]
    public void SpaceOption_NeedsSpaceAndReleasesOnSpace()
    {
        var machine = new KeyboardStateMachine(PushToTalkShortcutOption.ShiftControlSpace);
        Assert.Empty(machine.Process(new KeyEvent(LeftShift, true, 1)));
        Assert.Empty(machine.Process(new KeyEvent(LeftControl, true, 2)));
        Assert.Equal([ShortcutSignal.Pressed], machine.Process(new KeyEvent(Space, true, 3))); // no Alt: no menu mask
        Assert.Empty(machine.Process(new KeyEvent(Space, true, 4)));                          // repeat
        Assert.Equal([ShortcutSignal.Released], machine.Process(new KeyEvent(Space, false, 5)));
    }

    [Fact]
    public void ShiftControl_RefusesAlt()
    {
        var machine = new KeyboardStateMachine(PushToTalkShortcutOption.ShiftControl);
        machine.Process(new KeyEvent(LeftShift, true, 1));
        Assert.Equal([ShortcutSignal.Pressed], machine.Process(new KeyEvent(RightControl, true, 2)));
        Assert.Equal([ShortcutSignal.Cancelled], machine.Process(new KeyEvent(LeftMenu, true, 3))); // Shift + Ctrl + Alt is another app's shortcut
    }

    [Fact]
    public void Resync_DropsKeysWhoseUpWasLost()
    {
        Down(LeftControl);
        Down(LeftMenu);
        Down(0x2E); // cancel; then the secure desktop swallows every key-up
        _machine.Resync(_ => false);
        Down(LeftControl);
        Assert.Contains(ShortcutSignal.Pressed, Down(LeftMenu));
    }

    [Fact]
    public void ChangingTheOption_DoesNotLeaveAHalfHold()
    {
        Down(LeftControl);
        Down(LeftMenu);
        _machine.ChangeOption(PushToTalkShortcutOption.ShiftControl);
        Assert.False(_machine.IsHeld);
        Assert.Empty(Down(LeftShift));
    }

    [Fact]
    public void GenericCodes_AreTreatedAsLeftKeys()
    {
        Down(Control);
        Assert.Contains(ShortcutSignal.Pressed, Down(Menu));
    }

    [Fact]
    public void Shift_CanMeanAStraightLine_OnlyWhenItIsNotATalkKey()
    {
        foreach (var option in PushToTalkShortcut.MenuOrder)
            Assert.Equal(option.MenuTitle().Contains("Shift", StringComparison.Ordinal), option.HoldsShift());
    }

    [Fact]
    public void StoredValues_RoundTrip()
    {
        foreach (var option in PushToTalkShortcut.MenuOrder)
            Assert.Equal(option, PushToTalkShortcut.FromStoredValue(option.ToString()));
        Assert.Equal(PushToTalkShortcut.Default, PushToTalkShortcut.FromStoredValue("nonsense"));
        Assert.Equal(PushToTalkShortcut.Default, PushToTalkShortcut.FromStoredValue(null));
    }
}
