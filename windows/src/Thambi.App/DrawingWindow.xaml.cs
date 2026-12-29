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
/// </summary>
public sealed partial class DrawingWindow : Window
{
    private readonly DrawingBoard _board;
    private readonly DispatcherQueueTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly UISettings _uiSettings = new();
    private bool MayAnimate => _uiSettings.AnimationsEnabled && !App.Host.Settings.Current.LowPower;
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
        AppWindow.Resize(new global::Windows.Graphics.SizeInt32(620, 520));
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsAlwaysOnTop = true;
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1.0 / 60);
        _timer.Tick += (_, _) =>
        {
            // Skip busy frames instead of queuing another render behind a slow one.
            if (!MayAnimate) { _timer.Stop(); return; }
            if (!_isRendering) Render();
        };
        AppWindow.Closing += (window, args) =>
        {
            // Hidden, not closed: the next drawing opens in the same place.
            args.Cancel = true;
            window.Hide();
            _isShown = false;
            _timer.Stop();
        };
        Root.ActualThemeChanged += (_, _) => Render();
        _board.Changed += isNew => DispatcherQueue.TryEnqueue(() => OnBoardChanged(isNew));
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
            if (_scene is not null && MayAnimate) _timer.Start();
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
            if (scene is not null && MayAnimate && scene.TurnsSlowly) camera = camera with { Yaw = camera.Yaw - time * 2 * Math.PI / 50 };
            using var bitmap = await Task.Run(() =>
            {
                if (scene is not null && MayAnimate) scene.SetTime(time);
                return DrawingRenderer.Render(drawing, size, new DrawingRenderer.Options { IsDark = isDark, Scale = scale, PartsShown = parts, Camera = camera }, scene);
            });
            if (!_isShown || scene != _scene || drawing != _board.Drawing) return;
            var picture = Picture.Source as WriteableBitmap;
            if (picture is null || picture.PixelWidth != bitmap.Width || picture.PixelHeight != bitmap.Height)
                picture = new WriteableBitmap(bitmap.Width, bitmap.Height);
            // Avoid allocating a full managed pixel array on every animation frame.
            using (var pixels = picture.PixelBuffer.AsStream()) pixels.Write(bitmap.GetPixelSpan());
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
        if (CurrentPng() is not { } png) return;
        var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(png.AsBuffer());
        stream.Seek(0);
        var package = new DataPackage();
        package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
        Clipboard.SetContent(package);
        CopyButton.Content = "Copied";
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (CurrentPng() is not { } png) return;
        var picker = new global::Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = System.IO.Path.GetFileNameWithoutExtension(_board.SuggestedFileName) };
        picker.FileTypeChoices.Add("Picture", [".png"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        if (await picker.PickSaveFileAsync() is { } file) await global::Windows.Storage.FileIO.WriteBytesAsync(file, png);
    }
}
