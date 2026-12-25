using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Thambi.Core;
using Thambi.Core.Ask;
using Thambi.Core.Pointing;
using Thambi.Core.Privacy;
using Thambi.Services.Rendering;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Capture;

/// <summary>
/// Screenshots of the monitors a question needs, side by side (the Mac's
/// CompanionScreenCaptureUtility). Windows.Graphics.Capture takes one frame per monitor; if it is
/// not available (Windows 10 before 1903, remote sessions, a GPU driver refusing it) GDI BitBlt is
/// used instead. Thambi's own windows use WDA_EXCLUDEFROMCAPTURE, so neither path sees them.
/// Password managers, "Never capture" programs, private browser windows and a program with a
/// password field in use are painted over before the picture is encoded (Core.Privacy.ScreenPrivacy).
///
/// This is the only class that looks at the screen, and it asks the switch "Thambi can see my screen"
/// itself, before it does anything: whoever wants a picture gets a <see cref="ScreenEyeClosedException"/>
/// while the switch is off. A test reads the source and fails if another file takes pictures.
/// </summary>
public sealed class WindowsScreenCapturer : IScreenCapturer, IDisposable
{
    private readonly IScreenEye _eye;
    private readonly IThambiLog _log;
    private readonly Func<PrivacyRules> _rules;
    private readonly SemaphoreSlim _gate = new(1, 1);
    /// <summary>The ones nobody uses now. A device can't be used by two captures at once, so there are as
    /// many as monitors were ever taken side by side.</summary>
    private readonly ConcurrentBag<IDirect3DDevice> _devices = new();
    private volatile bool _graphicsCaptureFailed;
    private bool _borderlessRequested;

    public WindowsScreenCapturer(IScreenEye eye, IThambiLog? log = null, Func<PrivacyRules>? rules = null)
    {
        _eye = eye;
        _log = log ?? NullLog.Instance;
        _rules = rules ?? (() => PrivacyRules.Default);
        PrivateWindows.WarmUp();
    }

    public Task<IReadOnlyList<ScreenCapture>> CaptureAllAsync(int maxDimension, CancellationToken cancellationToken) => TakeAsync(null, maxDimension, cancellationToken);

    public Task<IReadOnlyList<ScreenCapture>> CaptureAsync(IReadOnlyList<RectD> monitors, int maxDimension, CancellationToken cancellationToken) => TakeAsync(monitors, maxDimension, cancellationToken);

    /// <param name="wanted">In the order the pictures come back. Null for every monitor, the cursor's first.</param>
    private async Task<IReadOnlyList<ScreenCapture>> TakeAsync(IReadOnlyList<RectD>? wanted, int maxDimension, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Before anything is looked at, the list of open windows too.
            _eye.RequireOpen();
            var cursorMonitor = Monitors.At(Monitors.CursorPosition());
            bool HasCursor(MonitorInfo monitor) => cursorMonitor is not null && monitor.Handle == cursorMonitor.Handle;
            var all = Monitors.All();
            var monitors = wanted is null
                ? all.OrderByDescending(HasCursor).ThenBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y).ToArray()
                : wanted.Select(bounds => all.FirstOrDefault(m => m.Bounds == bounds)).OfType<MonitorInfo>().ToArray();

            // May ask the student something the first time, so it comes before the windows are looked through.
            await RequestBorderlessOnceAsync().ConfigureAwait(false);
            // Found once for all monitors, just before the pictures are taken.
            var rules = _rules();
            var hidden = await Task.Run(() => PrivateWindows.Find(rules, _log), cancellationToken).ConfigureAwait(false);
            // Side by side: with two monitors the second one doesn't wait for the first.
            var pictures = await Task.WhenAll(monitors.Select(monitor => Task.Run(async () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                _eye.RequireOpen();
                var (width, height) = ScreenMapping.ScreenshotSize((int)monitor.Bounds.Width, (int)monitor.Bounds.Height, maxDimension);
                var (here, leftOut) = ScreenPrivacy.OnMonitor(hidden, monitor.Bounds);
                var jpeg = await CaptureMonitorAsync(monitor, width, height, here, cancellationToken).ConfigureAwait(false);
                return jpeg is null ? null : new ScreenCapture(jpeg, "", HasCursor(monitor), monitor.Bounds, monitor.Scale, width, height) { LeftOutNote = ScreenPrivacy.LeftOutNote(leftOut) };
            }, cancellationToken))).ConfigureAwait(false);
            // Switched off while they were being taken: those pictures go nowhere.
            _eye.RequireOpen();
            // Labels count the monitors that could be captured.
            var captures = pictures.OfType<ScreenCapture>().ToArray();
            return captures.Select((capture, i) => capture with { Label = ScreenChoice.Label(i, captures.Length, capture.IsCursorScreen) }).ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Asks Windows how the monitors stand, which says nothing about what is on them.</summary>
    public ScreenPlaces Places()
    {
        var cursorMonitor = Monitors.At(Monitors.CursorPosition());
        var all = Monitors.All();
        var withCursor = Enumerable.Range(0, all.Count).Where(i => all[i].Handle == cursorMonitor?.Handle).Select(i => (int?)i).FirstOrDefault();
        return new ScreenPlaces(all.Select(monitor => monitor.Bounds).ToArray(), withCursor);
    }

    private async Task<byte[]?> CaptureMonitorAsync(MonitorInfo monitor, int width, int height, IReadOnlyList<RectD> hidden, CancellationToken cancellationToken)
    {
        if (!_graphicsCaptureFailed && GraphicsCaptureSession.IsSupported())
        {
            try
            {
                return await CaptureWithGraphicsCaptureAsync(monitor, width, height, hidden, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (OperationCanceledException)
            {
                // Our own 2-second frame wait ran out (sleeping monitor, remote session, protected
                // content): BitBlt this time, and try Graphics.Capture again next question.
                _log.Warn("Graphics.Capture gave no frame in time, using BitBlt");
            }
            catch (Exception error)
            {
                _graphicsCaptureFailed = true; // don't retry a failing path on every question
                _log.Warn($"Graphics.Capture failed, using BitBlt: {error.GetType().Name}");
            }
        }
        // The first way can take two seconds to give up. Outside the blocks above and below, which would
        // take the refusal for a broken graphics driver.
        _eye.RequireOpen();
        try
        {
            return CaptureWithBitBlt(monitor, width, height, hidden);
        }
        catch (Exception error)
        {
            _log.Warn($"BitBlt capture failed: {error.GetType().Name}");
            return null;
        }
    }

    // ------------------------------------------------------------------ Windows.Graphics.Capture

    private async Task<byte[]> CaptureWithGraphicsCaptureAsync(MonitorInfo monitor, int width, int height, IReadOnlyList<RectD> hidden, CancellationToken cancellationToken)
    {
        if (!_devices.TryTake(out var device)) device = GraphicsCaptureInterop.CreateDevice();
        try
        {
            return await CaptureOnAsync(device, monitor, width, height, hidden, cancellationToken).ConfigureAwait(false);
        }
        finally { _devices.Add(device); }
    }

    private static async Task<byte[]> CaptureOnAsync(IDirect3DDevice device, MonitorInfo monitor, int width, int height, IReadOnlyList<RectD> hidden, CancellationToken cancellationToken)
    {
        var item = GraphicsCaptureInterop.CreateItemForMonitor(monitor.Handle);
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
        using var session = pool.CreateCaptureSession(item);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348))
        {
            try { session.IsBorderRequired = false; } catch (Exception) { /* not granted: the border shows for a moment */ }
        }
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) session.IsCursorCaptureEnabled = true;

        var arrived = new TaskCompletionSource<Direct3D11CaptureFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        pool.FrameArrived += (sender, _) =>
        {
            var frame = sender.TryGetNextFrame();
            if (frame is not null && !arrived.TrySetResult(frame)) frame.Dispose();
        };
        session.StartCapture();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        using var frame = await arrived.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Premultiplied);
        var pixelWidth = bitmap.PixelWidth;
        var pixelHeight = bitmap.PixelHeight;
        var length = pixelWidth * pixelHeight * 4;
        // Lent, not made anew for each question: a 4K screen is 33 MB.
        var pixels = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            bitmap.CopyToBuffer(pixels.AsBuffer(0, length));
            ScreenPrivacy.Paint(pixels.AsSpan(0, length), pixelWidth, pixelHeight, pixelWidth * 4, monitor.Bounds, hidden);
            return ScreenshotEncoder.Encode(pixels.AsSpan(0, length), pixelWidth, pixelHeight, pixelWidth * 4, width, height);
        }
        finally
        {
            // What was on the screen doesn't stay behind in it.
            ArrayPool<byte>.Shared.Return(pixels, clearArray: true);
        }
    }

    private async Task RequestBorderlessOnceAsync()
    {
        if (_borderlessRequested) return;
        _borderlessRequested = true;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348)) return;
        try
        {
            // Only granted to packaged apps with the graphicsCaptureWithoutBorder capability.
            await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless);
        }
        catch (Exception error) { _log.Info($"Borderless capture not available: {error.GetType().Name}"); }
    }

    // ------------------------------------------------------------------ GDI BitBlt

    private static unsafe byte[] CaptureWithBitBlt(MonitorInfo monitor, int width, int height, IReadOnlyList<RectD> hidden)
    {
        var physicalWidth = (int)monitor.Bounds.Width;
        var physicalHeight = (int)monitor.Bounds.Height;
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var header = BITMAPINFOHEADER.TopDown32(physicalWidth, physicalHeight);
        var dib = CreateDIBSection(screen, ref header, DIB_RGB_COLORS, out var bits, IntPtr.Zero, 0);
        try
        {
            if (dib == IntPtr.Zero) throw new InvalidOperationException($"CreateDIBSection failed ({Marshal.GetLastWin32Error()})");
            var previous = SelectObject(memory, dib);
            var copied = BitBlt(memory, 0, 0, physicalWidth, physicalHeight, screen, (int)monitor.Bounds.X, (int)monitor.Bounds.Y, SRCCOPY | CAPTUREBLT);
            SelectObject(memory, previous);
            if (!copied) throw new InvalidOperationException($"BitBlt failed ({Marshal.GetLastWin32Error()})");
            var span = new Span<byte>((void*)bits, physicalWidth * physicalHeight * 4);
            ScreenPrivacy.Paint(span, physicalWidth, physicalHeight, physicalWidth * 4, monitor.Bounds, hidden);
            return ScreenshotEncoder.Encode(span, physicalWidth, physicalHeight, physicalWidth * 4, width, height);
        }
        finally
        {
            if (dib != IntPtr.Zero) DeleteObject(dib);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    public void Dispose()
    {
        while (_devices.TryTake(out var device)) device.Dispose();
        _gate.Dispose();
    }
}
