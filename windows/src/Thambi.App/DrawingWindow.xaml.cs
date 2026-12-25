using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Drawing;
using Thambi.Services.Rendering;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Windows.UI.ViewManagement;

namespace Thambi.App;

/// <summary>
/// Shows the picture Thambi described. 3D pictures turn with a drag and zoom with the wheel; they
/// also turn by themselves unless Windows animations are off. Pictures are drawn off the UI thread.
/// The window is made for the first drawing. Closing it lets go of the picture and the 3D scene.
/// </summary>
public sealed partial class DrawingWindow : Window
{
    private readonly DrawingBoard _board;
    private readonly DispatcherQueueTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly bool _mayAnimate = new UISettings().AnimationsEnabled;
    private SceneGraph? _scene;
    private SceneCamera _camera = SceneCamera.Start;
    private bool _isRendering;
    private bool _renderAgain;
    private bool _isShown;

    public DrawingWindow(DrawingBoard board)
    {
        _board = board;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleText);
        MainWindow.FirstSize(AppWindow, 620, 520);
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsAlwaysOnTop = true;
        AppWindow.Closing += (window, args) =>
        {
            // Hidden, not closed: the next drawing opens in the same place.
            args.Cancel = true;
            window.Hide();
            _isShown = false;
            _timer.Stop();
            _scene = null;
            Picture.Source = null;
        };
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(50);
        _timer.Tick += (_, _) =>
        {
            // Nobody sees it turn in the taskbar.
            if (AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized }) Render();
        };
        Root.ActualThemeChanged += (_, _) => Render();
        _board.Changed += isNew => DispatcherQueue.TryEnqueue(() => OnBoardChanged(isNew));
        // The drawing it is made for came before it could listen.
        OnBoardChanged(isNew: true);
    }

    private void OnBoardChanged(bool isNew)
    {
        if (_board.Drawing is not { } drawing) return;
        if (isNew)
        {
            _scene = SceneBuilder.Build(drawing.Content);
            _camera = SceneCamera.Start;
            _clock.Restart();
            TitleText.Text = drawing.Title.Length > 0 ? drawing.Title : "Drawing";
            Title = TitleText.Text;
            CopyButton.Content = "Copy";
            // Shown without taking the keyboard from what the student is doing.
            AppWindow.Show(activateWindow: false);
            _isShown = true;
            if (_scene is not null && _mayAnimate) _timer.Start();
            else _timer.Stop();
        }
        Render();
    }

    private async void Render()
    {
        if (!_isShown || _board.Drawing is not { } drawing || Stage.ActualWidth < 20 || Stage.ActualHeight < 20) return;
        if (_isRendering)
        {
            _renderAgain = true;
            return;
        }
        _isRendering = true;
        try
        {
            var scale = Root.XamlRoot?.RasterizationScale ?? 1;
            var size = new SizeD(Stage.ActualWidth, Stage.ActualHeight);
            var isDark = Root.ActualTheme == ElementTheme.Dark;
            var parts = _board.PartsShown;
            var (camera, scene, time) = (_camera, _scene, _clock.Elapsed.TotalSeconds);
            if (scene is not null && _mayAnimate && scene.TurnsSlowly) camera = camera with { Yaw = camera.Yaw - time * 2 * Math.PI / 50 };
            using var bitmap = await Task.Run(() =>
            {
                if (scene is not null && _mayAnimate) scene.SetTime(time);
                return DrawingRenderer.Render(drawing, size, new DrawingRenderer.Options { IsDark = isDark, Scale = scale, PartsShown = parts, Camera = camera }, scene);
            });
            // Closed while it was being drawn.
            if (!_isShown) return;
            var picture = Picture.Source as WriteableBitmap;
            if (picture is null || picture.PixelWidth != bitmap.Width || picture.PixelHeight != bitmap.Height)
                picture = new WriteableBitmap(bitmap.Width, bitmap.Height);
            bitmap.Bytes.CopyTo(picture.PixelBuffer);
            picture.Invalidate();
            Picture.Source = picture;
            Picture.Width = size.Width;
            Picture.Height = size.Height;
            Picture.Stretch = Microsoft.UI.Xaml.Media.Stretch.Fill;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Picture, "Drawing: " + TitleText.Text);
        }
        catch (Exception error)
        {
            App.Host.Log.Warn($"Drawing could not be shown: {error.GetType().Name}");
        }
        finally
        {
            _isRendering = false;
            if (_renderAgain)
            {
                _renderAgain = false;
                Render();
            }
        }
    }

    private void OnStageSizeChanged(object sender, SizeChangedEventArgs e) => Render();

    private void OnDragged(object sender, ManipulationDeltaRoutedEventArgs e)
    {
        if (_scene is null) return;
        _camera = _camera.Dragged(e.Delta.Translation.X, e.Delta.Translation.Y);
        Render();
    }

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        if (_scene is null) return;
        _camera = _camera.Zoomed(e.GetCurrentPoint(Stage).Properties.MouseWheelDelta > 0 ? 1.1 : 1 / 1.1);
        Render();
    }

    private byte[]? CurrentPng()
    {
        if (_board.Drawing is not { } drawing) return null;
        var natural = DrawingRenderer.NaturalSize(drawing.Content);
        var size = new SizeD(Math.Max(600, natural.Width + 32), Math.Max(450, natural.Height + 32));
        return DrawingRenderer.Png(drawing, size, new DrawingRenderer.Options { IsDark = Root.ActualTheme == ElementTheme.Dark, Scale = 2, Camera = _camera });
    }

    private async void OnCopy(object sender, RoutedEventArgs e)
    {
        try
        {
            if (CurrentPng() is not { } png) return;
            var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(png.AsBuffer());
            stream.Seek(0);
            var package = new DataPackage();
            package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
            CopyButton.Content = ClipboardCopy.Copy(package) ? "Copied" : "Try again";
        }
        catch (Exception error)
        {
            App.Host.Log.Warn($"Drawing could not be copied: {error.GetType().Name}");
            CopyButton.Content = "Try again";
        }
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        SaveButton.Content = "Save";
        try
        {
            if (CurrentPng() is not { } png) return;
            var picker = new global::Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = System.IO.Path.GetFileNameWithoutExtension(_board.SuggestedFileName) };
            picker.FileTypeChoices.Add("Picture", [".png"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (await picker.PickSaveFileAsync() is { } file) await global::Windows.Storage.FileIO.WriteBytesAsync(file, png);
        }
        catch (Exception error)
        {
            // The picker is already open, or the disk is full.
            App.Host.Log.Warn($"Drawing could not be saved: {error.GetType().Name}");
            SaveButton.Content = "Try again";
        }
    }
}
