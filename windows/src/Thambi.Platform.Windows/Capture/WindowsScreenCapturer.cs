using System.Runtime.InteropServices;
using Thambi.Core;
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
/// Screenshots of every monitor for a question, cursor monitor first (the Mac's
/// CompanionScreenCaptureUtility). Windows.Graphics.Capture takes one frame per monitor; if it is
/// not available (Windows 10 before 1903, remote sessions, a GPU driver refusing it) GDI BitBlt is
/// used instead. Thambi's own windows use WDA_EXCLUDEFROMCAPTURE, so neither path sees them.
/// Password managers, "Never capture" programs, private browser windows and a program with a
/// password field in use are painted over before the picture is encoded (Core.Privacy.ScreenPrivacy).
/// </summary>
public sealed class WindowsScreenCapturer : IScreenCapturer, IDisposable
{
    private readonly IThambiLog _log;
    private readonly Func<PrivacyRules> _rules;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IDirect3DDevice? _device;
    private bool _graphicsCaptureFailed;
    private bool _borderlessRequested;

    public WindowsScreenCapturer(IThambiLog? log = null, Func<PrivacyRules>? rules = null)
    {
        _log = log ?? NullLog.Instance;
        _rules = rules ?? (() => PrivacyRules.Default);
        PrivateWindows.WarmUp();
    }

    internal async Task<byte[]?> CaptureBrowserAsync(IntPtr window, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var rules = _rules();
            if (PrivateWindows.BrowserBounds(window, rules) is not { IsEmpty: false } bounds) return null;
            var hidden = PrivateWindows.Find(rules, _log);
            if (PrivateWindows.BrowserBounds(window, rules) != bounds) return null;
            var monitor = Monitors.All().MaxBy(m =>
            {
                var part = m.Bounds.Intersect(bounds);
                return part.Width * part.Height;
            });
            if (monitor is null) return null;
            var visible = monitor.Bounds.Intersect(bounds);
            var (areas, _) = ScreenPrivacy.OnMonitor(hidden, monitor.Bounds);
            if (visible.IsEmpty || ScreenPrivacy.Subtract(visible, areas).Count == 0) return null;
            var mask = ScreenPrivacy.Subtract(monitor.Bounds, [bounds]);
            mask.AddRange(areas);
            var (width, height) = ScreenMapping.ScreenshotSize((int)monitor.Bounds.Width, (int)monitor.Bounds.Height, 1600);
            var jpeg = await CaptureMonitorAsync(monitor, width, height, mask, token).ConfigureAwait(false);
            return PrivateWindows.BrowserBounds(window, _rules()) == bounds ? jpeg : null;
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<ScreenCapture>> CaptureAllAsync(int maxDimension, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var cursor = Monitors.CursorPosition();
            var cursorMonitor = Monitors.At(cursor);
            var monitors = Monitors.All()
                .OrderByDescending(m => cursorMonitor is not null && m.Handle == cursorMonitor.Handle)
                .ThenBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y)
                .ToList();

            // Found once for all monitors, just before the pictures are taken.
            var rules = _rules();
            var hidden = await Task.Run(() => PrivateWindows.Find(rules, _log), cancellationToken).ConfigureAwait(false);
            var captures = new List<ScreenCapture>();
            for (var index = 0; index < monitors.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var monitor = monitors[index];
                var (width, height) = ScreenMapping.ScreenshotSize((int)monitor.Bounds.Width, (int)monitor.Bounds.Height, maxDimension);
                var (here, leftOut) = ScreenPrivacy.OnMonitor(hidden, monitor.Bounds);
                var jpeg = await CaptureMonitorAsync(monitor, width, height, here, cancellationToken).ConfigureAwait(false);
                if (jpeg is null) continue;
                var isCursor = index == 0 && cursorMonitor is not null;
                captures.Add(new ScreenCapture(jpeg, ScreenMapping.LabelFor(captures.Count, monitors.Count, isCursor), isCursor,
                    monitor.Bounds, monitor.Scale, width, height) { LeftOutNote = ScreenPrivacy.LeftOutNote(leftOut) });
            }
            // Labels count monitors that were captured, so fix them if one failed.
            if (captures.Count != monitors.Count)
                captures = captures.Select((c, i) => c with { Label = ScreenMapping.LabelFor(i, captures.Count, c.IsCursorScreen) }).ToList();
            return captures;
        }
        finally
        {
            _gate.Release();
        }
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
        _device ??= GraphicsCaptureInterop.CreateDevice();
        await RequestBorderlessOnceAsync().ConfigureAwait(false);

        var item = GraphicsCaptureInterop.CreateItemForMonitor(monitor.Handle);
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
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
        var pixels = new byte[pixelWidth * pixelHeight * 4];
        var buffer = new global::Windows.Storage.Streams.Buffer((uint)pixels.Length);
        bitmap.CopyToBuffer(buffer);
        using (var reader = global::Windows.Storage.Streams.DataReader.FromBuffer(buffer))
            reader.ReadBytes(pixels);
        ScreenPrivacy.Paint(pixels, pixelWidth, pixelHeight, pixelWidth * 4, monitor.Bounds, hidden);
        return ScreenshotEncoder.Encode(pixels, pixelWidth, pixelHeight, pixelWidth * 4, width, height);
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
        _device?.Dispose();
        _gate.Dispose();
    }
}
