using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Interop;

/// <summary>
/// A thread with its own Win32 message loop, for windows that must keep working whatever the
/// WinUI thread is doing: the overlay and the tray icon. Work is posted to it with <see cref="Post"/>;
/// each window created on it gets its messages through <see cref="RegisterHandler"/>.
/// </summary>
internal sealed class Win32Thread : IDisposable
{
    public const string WindowClassName = "ThambiWin32Window";
    private const uint InvokeMessage = WM_APP + 1;

    // One window class for the whole process; its procedure must outlive every window.
    private static readonly WndProc SharedProcedure = Dispatch;
    private static readonly ConcurrentDictionary<IntPtr, Func<uint, IntPtr, IntPtr, IntPtr?>> Handlers = new();
    private static readonly object ClassGate = new();
    private static bool _classRegistered;

    private readonly Thread _thread;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly ManualResetEventSlim _ready = new();
    private IntPtr _messageWindow;
    private Exception? _startupError;

    public Win32Thread(string name)
    {
        _thread = new Thread(Run) { IsBackground = true, Name = name };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
        if (_startupError is not null) throw new InvalidOperationException("Could not start the window thread", _startupError);
    }

    /// <summary>The hidden message-only window; also the tray icon's callback window.</summary>
    public IntPtr MessageWindow => _messageWindow;

    /// <summary>Messages for <see cref="MessageWindow"/> other than posted work (timers, tray callbacks).</summary>
    public Func<uint, IntPtr, IntPtr, IntPtr?>? MessageHandler { get; set; }

    public bool IsCurrent => Environment.CurrentManagedThreadId == _thread.ManagedThreadId;

    public static void EnsureWindowClass()
    {
        lock (ClassGate)
        {
            if (_classRegistered) return;
            var windowClass = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(SharedProcedure),
                hInstance = GetModuleHandle(null),
                lpszClassName = WindowClassName,
            };
            if (RegisterClassEx(ref windowClass) == 0) throw new InvalidOperationException($"RegisterClassEx failed ({Marshal.GetLastWin32Error()})");
            _classRegistered = true;
        }
    }

    /// <summary>Routes a window's messages to <paramref name="handler"/>; return null to let Windows handle one.</summary>
    public static void RegisterHandler(IntPtr hwnd, Func<uint, IntPtr, IntPtr, IntPtr?> handler) => Handlers[hwnd] = handler;

    public static void UnregisterHandler(IntPtr hwnd) => Handlers.TryRemove(hwnd, out _);

    /// <summary>Runs <paramref name="action"/> on this thread (at once if already on it).</summary>
    public void Post(Action action)
    {
        if (IsCurrent)
        {
            action();
            return;
        }
        _work.Enqueue(action);
        PostMessage(_messageWindow, InvokeMessage, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Runs <paramref name="function"/> on this thread and waits for its result.</summary>
    public T Invoke<T>(Func<T> function)
    {
        if (IsCurrent) return function();
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try { completion.SetResult(function()); }
            catch (Exception error) { completion.SetException(error); }
        });
        return completion.Task.GetAwaiter().GetResult();
    }

    private void Run()
    {
        try
        {
            EnsureWindowClass();
            _messageWindow = CreateWindowEx(0, WindowClassName, "Thambi", 0, 0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            if (_messageWindow == IntPtr.Zero) throw new InvalidOperationException($"CreateWindowEx failed ({Marshal.GetLastWin32Error()})");
            RegisterHandler(_messageWindow, (message, wParam, lParam) =>
            {
                if (message != InvokeMessage) return MessageHandler?.Invoke(message, wParam, lParam);
                while (_work.TryDequeue(out var action))
                {
                    try { action(); }
                    catch (Exception) { /* one failed overlay frame must not end the loop */ }
                }
                return IntPtr.Zero;
            });
        }
        catch (Exception error)
        {
            _startupError = error;
            _ready.Set();
            return;
        }
        _ready.Set();

        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }
        UnregisterHandler(_messageWindow);
    }

    private static IntPtr Dispatch(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (Handlers.TryGetValue(hwnd, out var handler) && handler(message, wParam, lParam) is { } handled) return handled;
        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    public void Dispose()
    {
        if (_messageWindow == IntPtr.Zero) return;
        Post(() =>
        {
            DestroyWindow(_messageWindow);
            PostQuitMessage(0);
        });
        _thread.Join(TimeSpan.FromSeconds(2));
        _ready.Dispose();
    }
}
