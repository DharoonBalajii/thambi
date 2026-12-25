using System.Runtime.InteropServices;
using System.Threading.Channels;
using Thambi.Core;
using Thambi.Core.Dictation;
using Thambi.Core.Input;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Input;

/// <summary>
/// The global push-to-talk shortcut (the Mac's GlobalPushToTalkShortcutMonitor). A
/// WH_KEYBOARD_LL hook on its own thread and message loop: it feeds <see cref="KeyboardStateMachine"/>
/// and posts the resulting signals to a channel, so the callback stays far below LowLevelHooksTimeout
/// (Windows silently unhooks slow callbacks). It swallows no key, except a plain Enter or Escape
/// that <see cref="Interceptor"/> takes while a "do it for me" task runs, and an Escape that takes
/// back a stroke while the student draws (<see cref="EscapeWhileHeld"/>).
/// </summary>
public sealed class LowLevelKeyboardHook : IDisposable
{
    /// <summary>Marks keys Thambi injects, so the hook ignores them (the Mac's syntheticEventMarker).</summary>
    internal static readonly UIntPtr InjectedMarker = new(0x5448_414D); // "THAM"
    private const uint InjectMenuMaskMessage = WM_APP + 2;

    private readonly KeyboardStateMachine _machine;
    private readonly DictationKeyMachine _dictation;
    private readonly Channel<(ShortcutSignal Signal, bool IsDictation)> _signals = Channel.CreateUnbounded<(ShortcutSignal, bool)>(new UnboundedChannelOptions { SingleReader = true });
    private readonly IThambiLog _log;
    private readonly Thread _thread;
    private readonly LowLevelKeyboardProc _callback; // kept alive: the OS holds only a raw pointer
    private readonly Task _reader;
    private IntPtr _hook;
    private uint _threadId;
    private readonly ManualResetEventSlim _started = new();

    /// <summary>Raised in order, on a thread-pool thread, for every signal.</summary>
    public event Action<ShortcutSignal>? Signal;

    /// <summary>The same, for the keys held to dictate into the app in front.</summary>
    public event Action<ShortcutSignal>? DictationSignal;

    public LowLevelKeyboardHook(PushToTalkShortcutOption option, DictationShortcutOption dictation = DictationShortcutOption.Off, IThambiLog? log = null)
    {
        _machine = new KeyboardStateMachine(option);
        _dictation = new DictationKeyMachine(dictation);
        _log = log ?? NullLog.Instance;
        _callback = HookCallback;
        _thread = new Thread(Run) { IsBackground = true, Name = "Thambi keyboard hook", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        _started.Wait(TimeSpan.FromSeconds(5));
        _reader = Task.Run(ReadSignalsAsync);
    }

    /// <summary>
    /// Offered a plain Enter or Escape press typed by a person. True keeps it from the app in front,
    /// so approving a step can never also press Enter in a document. Must return at once.
    /// </summary>
    public Func<int, bool>? Interceptor { get; set; }
    private int _swallowedKey;

    /// <summary>Offered an Escape press while the talk keys are held. True when the student is drawing and it
    /// took a stroke back: then it does not cancel the question, and no program sees it. Must return at once.</summary>
    public Func<bool>? EscapeWhileHeld { get; set; }
    private bool _isEscapeTaken;

    /// <summary>Whether the keys that turn a slideshow's page matter just now. Asked for every key, so it must
    /// answer from memory.</summary>
    public Func<bool>? IsPageFollowed { get; set; }

    public bool IsInstalled => _hook != IntPtr.Zero;

    /// <summary>Settings changed the shortcut.</summary>
    public void ChangeOption(PushToTalkShortcutOption option, DictationShortcutOption dictation) => PostToHookThread(() =>
    {
        if (_machine.Option != option) _machine.ChangeOption(option);
        if (_dictation.Option != dictation) _dictation.ChangeOption(dictation);
    });

    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _hookThreadWork = new();
    private const uint RunWorkMessage = WM_APP + 3;

    private void PostToHookThread(Action action)
    {
        _hookThreadWork.Enqueue(action);
        PostThreadMessage(_threadId, RunWorkMessage, IntPtr.Zero, IntPtr.Zero);
    }

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _callback, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) _log.Warn($"Keyboard hook could not be installed ({Marshal.GetLastWin32Error()})");
        _started.Set();

        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            switch (message.message)
            {
                case InjectMenuMaskMessage:
                    InjectMenuMask();
                    break;
                case RunWorkMessage:
                    while (_hookThreadWork.TryDequeue(out var work)) work();
                    break;
                default:
                    TranslateMessage(ref message);
                    DispatchMessage(ref message);
                    break;
            }
        }
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            try
            {
                var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                var message = (int)wParam;
                var isDown = message is WM_KEYDOWN or WM_SYSKEYDOWN;
                var isUp = message is WM_KEYUP or WM_SYSKEYUP;
                if (isDown || isUp)
                {
                    var vk = (int)data.vkCode;
                    var isOurs = data.dwExtraInfo == InjectedMarker;
                    if (vk == VK_ESCAPE && !isOurs && TakesEscape(isDown)) return 1;
                    _machine.FollowsPageKeys = IsPageFollowed?.Invoke() == true;
                    // Key-ups can be lost (Ctrl + Alt + Del, UAC, lock screen): drop stuck keys first.
                    if (isDown && VirtualKeys.IsModifier(vk))
                    {
                        _machine.Resync(key => (GetAsyncKeyState(key) & 0x8000) != 0);
                        _dictation.Resync(key => (GetAsyncKeyState(key) & 0x8000) != 0);
                    }
                    var key = new KeyEvent(vk, isDown, data.time, isOurs);
                    foreach (var signal in _machine.Process(key)) Send(signal, isDictation: false);
                    foreach (var signal in _dictation.Process(key)) Send(signal, isDictation: true);
                    if (ShouldSwallow(vk, isDown, (data.flags & LLKHF_INJECTED) != 0)) return 1;
                }
            }
            catch (Exception)
            {
                // Never let an exception escape into the OS callback; the key still goes through.
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private void Send(ShortcutSignal signal, bool isDictation)
    {
        // Injecting from inside the callback re-enters the hook; do it from the loop instead.
        if (signal == ShortcutSignal.InjectMenuMask) PostThreadMessage(_threadId, InjectMenuMaskMessage, IntPtr.Zero, IntPtr.Zero);
        else _signals.Writer.TryWrite((signal, isDictation));
    }

    /// <summary>The whole press belongs to the drawing: down, held and up again.</summary>
    private bool TakesEscape(bool isDown)
    {
        if (_isEscapeTaken)
        {
            _isEscapeTaken = isDown;
            return true;
        }
        _isEscapeTaken = isDown && _machine.IsHeld && EscapeWhileHeld?.Invoke() == true;
        return _isEscapeTaken;
    }

    private bool ShouldSwallow(int vk, bool isDown, bool isInjected)
    {
        if (vk is not (VK_RETURN or VK_ESCAPE)) return false;
        // Another program pressing Enter is not the student saying yes.
        if (isInjected) return false;
        if (!isDown)
        {
            if (_swallowedKey != vk) return false;
            _swallowedKey = 0;
            return true;
        }
        if (_swallowedKey == vk) return true; // held down: the repeats go nowhere either
        foreach (var modifier in (ReadOnlySpan<int>)[VK_CONTROL, VK_MENU, VK_SHIFT, VK_LWIN, VK_RWIN])
            if ((GetAsyncKeyState(modifier) & 0x8000) != 0) return false;
        if (Interceptor?.Invoke(vk) != true) return false;
        _swallowedKey = vk;
        return true;
    }

    internal const int VK_RETURN = 0x0D, VK_ESCAPE = 0x1B, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

    /// <summary>
    /// Presses and releases the unassigned key 0xE8, so the Alt release that ends the hold is not
    /// "Alt on its own" and the app in front does not open its menu bar (PowerToys does the same).
    /// </summary>
    private static void InjectMenuMask()
    {
        var inputs = new INPUT[2];
        for (var i = 0; i < 2; i++)
        {
            inputs[i].type = INPUT_KEYBOARD;
            inputs[i].U.ki = new KEYBDINPUT
            {
                wVk = VirtualKeys.MenuMask,
                dwFlags = i == 0 ? 0 : KEYEVENTF_KEYUP,
                dwExtraInfo = InjectedMarker,
            };
        }
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private async Task ReadSignalsAsync()
    {
        await foreach (var (signal, isDictation) in _signals.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { (isDictation ? DictationSignal : Signal)?.Invoke(signal); }
            catch (Exception error) { _log.Warn($"Shortcut handler failed: {error.GetType().Name}"); }
        }
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
        _signals.Writer.TryComplete();
        _started.Dispose();
    }
}
