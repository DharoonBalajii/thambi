using Thambi.Core;
using Thambi.Platform.Windows.Capture;
using Thambi.Platform.Windows.Interop;
using Thambi.Services.Rendering;

namespace Thambi.Platform.Windows.Overlay;

/// <summary>
/// Shows the sentence being spoken at the bottom of the screen the pointer is on. Never takes
/// clicks or the keyboard, and is left out of Thambi's screenshots. Off until switched on.
/// </summary>
public sealed class CaptionsPresenter : IDisposable
{
    private readonly Win32Thread _thread = new("Thambi captions");
    private readonly IThambiLog _log;
    private LayeredWindow? _window;

    public CaptionsPresenter(IThambiLog? log = null) => _log = log ?? NullLog.Instance;

    public void Show(string? caption) => _thread.Post(() =>
    {
        try
        {
            if (string.IsNullOrWhiteSpace(caption) || Monitors.At(Monitors.CursorPosition()) is not { } monitor)
            {
                _window?.Hide();
                return;
            }
            var width = monitor.Bounds.Width / monitor.Scale;
            using var bitmap = (CaptionRenderer.NeedsShaping(caption) ? ShapedCaption.Render(caption, width, monitor.Scale) : null) ?? CaptionRenderer.Render(caption, width, monitor.Scale);
            _window ??= new LayeredWindow();
            _window.Show(bitmap, (int)Math.Round(monitor.Bounds.Center.X - bitmap.Width / 2.0),
                (int)Math.Round(monitor.Bounds.Bottom - CaptionRenderer.DistanceFromBottom * monitor.Scale - bitmap.Height));
        }
        catch (Exception error) { _log.Warn($"Caption could not be shown: {error.GetType().Name}"); }
    });

    public void Dispose()
    {
        _thread.Post(() => _window?.Dispose());
        _thread.Dispose();
    }
}
