using System.Runtime.InteropServices;
using Thambi.Core;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Capture;

/// <summary>One display: where it is in physical virtual-screen pixels, and its scale (DPI / 96).</summary>
public sealed record MonitorInfo(IntPtr Handle, RectD Bounds, double Scale, string DeviceName)
{
    /// <summary>A physical virtual-screen point to this monitor's logical units (from its top-left).</summary>
    public PointD ToLocal(PointD physical) => new((physical.X - Bounds.X) / Scale, (physical.Y - Bounds.Y) / Scale);

    /// <summary>A logical point on this monitor to physical virtual-screen pixels.</summary>
    public PointD ToPhysical(PointD local) => new(Bounds.X + local.X * Scale, Bounds.Y + local.Y * Scale);
}

/// <summary>Monitor enumeration, cursor and DPI. Needs per-monitor DPI awareness v2 (set in the app manifest).</summary>
public static class Monitors
{
    public static IReadOnlyList<MonitorInfo> All()
    {
        var handles = new List<IntPtr>();
        MonitorEnumProc callback = (IntPtr monitor, IntPtr _, ref RECT _, IntPtr _) =>
        {
            handles.Add(monitor);
            return true;
        };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return handles.Select(Describe).Where(m => m is not null).Select(m => m!).ToList();
    }

    public static MonitorInfo? Describe(IntPtr handle)
    {
        var info = new MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<MONITORINFOEX>(), szDevice = "" };
        if (!GetMonitorInfo(handle, ref info)) return null;
        var rect = info.rcMonitor;
        var scale = GetDpiForMonitor(handle, MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0 ? dpiX / 96.0 : 1.0;
        return new MonitorInfo(handle, new RectD(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top), scale, info.szDevice);
    }

    public static PointD CursorPosition() => GetCursorPos(out var point) ? new PointD(point.X, point.Y) : new PointD(0, 0);

    public static MonitorInfo? At(PointD physical) =>
        Describe(MonitorFromPoint(new POINT((int)Math.Round(physical.X), (int)Math.Round(physical.Y)), MONITOR_DEFAULTTONEAREST));

    /// <summary>"Show animations in Windows" off means reduce motion (the Mac's accessibility setting).</summary>
    public static bool ReduceMotion() => SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out var enabled, 0) && enabled == 0;
}
