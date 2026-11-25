using System.Runtime.InteropServices;
using System.Threading.Channels;
using Thambi.Core;
using Thambi.Core.Input;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Input;

/// <summary>
/// The global push-to-talk shortcut (the Mac's GlobalPushToTalkShortcutMonitor). A listen-only
/// WH_KEYBOARD_LL hook on its own thread and message loop: it never swallows a key, it only feeds
/// <see cref="KeyboardStateMachine"/> and posts the resulting signals to a channel, so the callback
/// stays far below LowLevelHooksTimeout (Windows silently unhooks slow callbacks).
/// </summary>
public sealed class LowLevelKeyboardHook : IDisposable
{
    /// <summary>Marks keys Thambi injects, so the hook ignores them (the Mac's syntheticEventMarker).</summary>
    internal static readonly UIntPtr InjectedMarker = new(0x5448_414D); // "THAM"
    private const uint InjectMenuMaskMessage = WM_APP + 2;

    private readonly KeyboardStateMachine _machine;
    private readonly Channel<ShortcutSignal> _signals = Channel.CreateUnbounded<ShortcutSignal>(new UnboundedChannelOptions { SingleReader = true });
    private readonly IThambiLog _log;
    private readonly Thread _thread;
    private readonly LowLevelKeyboardProc _callback; // kept alive: the OS holds only a raw pointer
    private readonly Task _reader;
    private IntPtr _hook;
    private uint _threadId;
    private readonly ManualResetEventSlim _started = new();

    /// <summary>Raised in order, on a thread-pool thread, for every signal.</summary>
    public event Action<ShortcutSignal>? Signal;

    public LowLevelKeyboardHook(PushToTalkShortcutOption option, IThambiLog? log = null)
    {
        _machine = new KeyboardStateMachine(option);
        _log = log ?? NullLog.Instance;
        _callback = HookCallback;
        _thread = new Thread(Run) { IsBackground = true, Name = "Thambi keyboard hook", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        _started.Wait(TimeSpan.FromSeconds(5));
        _reader = Task.Run(ReadSignalsAsync);
    }

    public bool IsInstalled => _hook != IntPtr.Zero;

    /// <summary>Settings changed the shortcut.</summary>
    public void ChangeOption(PushToTalkShortcutOption option) => PostToHookThread(() => _machine.ChangeOption(option));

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
                    // Key-ups can be lost (Ctrl + Alt + Del, UAC, lock screen): drop stuck keys first.
                    if (isDown && VirtualKeys.IsModifier(vk)) _machine.Resync(key => (GetAsyncKeyState(key) & 0x8000) != 0);
                    var signals = _machine.Process(new KeyEvent(vk, isDown, data.time, data.dwExtraInfo == InjectedMarker));
                    foreach (var signal in signals)
                    {
                        // Injecting from inside the callback re-enters the hook; do it from the loop instead.
                        if (signal == ShortcutSignal.InjectMenuMask) PostThreadMessage(_threadId, InjectMenuMaskMessage, IntPtr.Zero, IntPtr.Zero);
                        else _signals.Writer.TryWrite(signal);
                    }
                }
            }
            catch (Exception)
            {
                // Never let an exception escape into the OS callback; the key still goes through.
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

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
        await foreach (var signal in _signals.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { Signal?.Invoke(signal); }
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
