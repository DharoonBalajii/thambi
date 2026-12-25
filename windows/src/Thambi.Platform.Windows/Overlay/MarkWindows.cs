using Thambi.Core;
using Thambi.Core.Marks;
using Thambi.Platform.Windows.Capture;
using Thambi.Platform.Windows.Interop;
using Thambi.Services.Rendering;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Overlay;

/// <summary>
/// The windows Thambi's marks are shown in. Each mark has one of its own, as large as the mark, so a
/// moving one is cheap to draw and the others are left alone; a spotlight has a second one that
/// darkens the rest of its monitor. The small "Clear" button near kept marks is the only window here
/// that takes a click, and it never takes the keyboard. Belongs to the overlay's thread.
/// </summary>
internal sealed class MarkWindows(MarkController marks, Action clear) : IDisposable
{
    private sealed class Picture : IDisposable
    {
        public LayeredWindow? Mark { get; set; }
        public LayeredWindow? Dim { get; set; }
        /// <summary>What it showed when it was last drawn, once nothing about it moves.</summary>
        public (ShownMark Shown, MarkOptions Options, bool Contrast)? Still { get; set; }

        public void Dispose()
        {
            Mark?.Dispose();
            Dim?.Dispose();
        }
    }

    private readonly Dictionary<Guid, Picture> _pictures = [];
    private LayeredWindow? _chip;
    private (string Title, int X, int Y, double Scale, bool IsUnderMouse, bool Contrast)? _shownChip;
    private bool _isUnderMouse;
    private bool _increaseContrast;

    /// <summary>The monitor a mark is on. Its handle is not known here and not needed.</summary>
    public static MonitorInfo MonitorOf(RectD bounds, SizeD screen) => new(IntPtr.Zero, bounds, screen.Width > 0 ? bounds.Width / screen.Width : 1, "");

    /// <summary>Draws what has changed since the last time. True when a window came up, so the order of the
    /// windows has to be put right (<see cref="Raise"/>).</summary>
    public bool Draw(double time, bool increaseContrast)
    {
        _increaseContrast = increaseContrast;
        var isNew = false;
        foreach (var shown in marks.Marks) isNew |= Draw(shown, time);
        if (_pictures.Count > marks.Marks.Count)
        {
            var there = marks.Marks.Select(shown => shown.Mark.Id).ToHashSet();
            foreach (var id in _pictures.Keys.Where(id => !there.Contains(id)).ToList())
            {
                _pictures[id].Dispose();
                _pictures.Remove(id);
            }
        }
        return DrawChip() || isNew;
    }

    private bool Draw(ShownMark shown, double time)
    {
        if (!_pictures.TryGetValue(shown.Mark.Id, out var picture)) _pictures[shown.Mark.Id] = picture = new Picture();
        var now = (shown, marks.Options, _increaseContrast);
        if (picture.Still == now) return false;
        picture.Still = shown.Timeline.IsSettled(time) ? now : null;

        var frame = shown.Timeline.Frame(time);
        if (frame.Drawn <= 0 || frame.Opacity <= 0)
        {
            picture.Mark?.Hide();
            picture.Dim?.Hide();
            return false;
        }
        var isNew = false;
        var monitor = MonitorOf(shown.Mark.Monitor, shown.Mark.ScreenSize);
        if (MarkPainter.DimOpacity(shown, frame, marks.Options) is > 0 and var dark)
        {
            if (picture.Dim is { IsVisible: true } dim) dim.SetOpacity(dark);
            else
            {
                using var black = MarkPainter.RenderDim(shown, monitor.Scale);
                (picture.Dim ??= new LayeredWindow()).Show(black, (int)monitor.Bounds.X, (int)monitor.Bounds.Y, dark);
                isNew = true;
            }
        }
        var region = MarkPainter.Region(shown, monitor.Scale);
        var corner = monitor.ToPhysical(new PointD(region.X, region.Y));
        using var bitmap = MarkPainter.Render(shown, frame, marks.Options, monitor.Scale, _increaseContrast);
        picture.Mark ??= new LayeredWindow();
        isNew |= !picture.Mark.IsVisible;
        picture.Mark.Show(bitmap, (int)Math.Round(corner.X), (int)Math.Round(corner.Y));
        return isNew;
    }

    /// <summary>Darkened screens at the back, so a spotlight never darkens another mark, then the marks.
    /// The buddy comes above them, and the button above him (<see cref="RaiseChip"/>).</summary>
    public void Raise()
    {
        foreach (var picture in _pictures.Values) if (picture.Dim is { IsVisible: true } dim) dim.Raise();
        foreach (var shown in marks.Marks)
            if (_pictures.TryGetValue(shown.Mark.Id, out var picture) && picture.Mark is { IsVisible: true } mark) mark.Raise();
    }

    public void RaiseChip()
    {
        if (_chip is { IsVisible: true }) _chip.Raise();
    }

    // The button.

    private bool DrawChip()
    {
        if (marks.ChipTitle is not { } title || marks.Newest is not { } newest || marks.ChipRect(MarkChipRenderer.Size(title)) is not { } place)
        {
            _chip?.Hide();
            _shownChip = null;
            _isUnderMouse = false;
            return false;
        }
        var monitor = MonitorOf(newest.Mark.Monitor, newest.Mark.ScreenSize);
        var corner = monitor.ToPhysical(new PointD(place.X, place.Y));
        var chip = (title, (int)Math.Round(corner.X), (int)Math.Round(corner.Y), monitor.Scale, _isUnderMouse, _increaseContrast);
        if (_shownChip == chip) return false;
        if (_chip is null)
        {
            _chip = new LayeredWindow(clickThrough: false);
            Win32Thread.RegisterHandler(_chip.Handle, OnChipMessage);
        }
        var isNew = !_chip.IsVisible;
        using var bitmap = MarkChipRenderer.Render(title, monitor.Scale, _isUnderMouse, _increaseContrast);
        _chip.Show(bitmap, chip.Item2, chip.Item3);
        _shownChip = chip;
        return isNew;
    }

    private IntPtr? OnChipMessage(uint message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case WM_MOUSEACTIVATE:
                return new IntPtr(MA_NOACTIVATE); // the program in front keeps the keyboard
            case WM_SETCURSOR:
                SetCursor(LoadCursor(IntPtr.Zero, new IntPtr(IDC_HAND)));
                return new IntPtr(1);
            case WM_MOUSEMOVE when !_isUnderMouse && _chip is { } chip:
                var leaving = new TRACKMOUSEEVENT { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = TME_LEAVE, hwndTrack = chip.Handle };
                // Without word of the mouse leaving, the button would stay lit.
                if (TrackMouseEvent(ref leaving)) ShowUnderMouse(true);
                return IntPtr.Zero;
            case WM_MOUSELEAVE:
                ShowUnderMouse(false);
                return IntPtr.Zero;
            case WM_LBUTTONDOWN:
                return IntPtr.Zero;
            case WM_LBUTTONUP:
                clear();
                return IntPtr.Zero;
            default:
                return null;
        }
    }

    private void ShowUnderMouse(bool isUnderMouse)
    {
        _isUnderMouse = isUnderMouse;
        try { DrawChip(); }
        catch (Exception) { /* it only looks a little different */ }
    }

    public void Dispose()
    {
        foreach (var picture in _pictures.Values) picture.Dispose();
        _pictures.Clear();
        if (_chip is null) return;
        Win32Thread.UnregisterHandler(_chip.Handle);
        _chip.Dispose();
        _chip = null;
    }
}
