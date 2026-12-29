using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using SkiaSharp;
using Thambi.Core;
using Thambi.Core.Tags;
using Thambi.Services.Rendering;

namespace Thambi.App.Pages;

public sealed partial class BoardPage : Page
{
    private static readonly SKColor[] Palette = [new(76, 79, 220), new(7, 127, 112), new(192, 66, 50), new(25, 34, 57)];
    private readonly DispatcherTimer _replay = new() { Interval = TimeSpan.FromMilliseconds(850) };
    private readonly WriteableBitmap _pixels = new(StudyBoard.Width, StudyBoard.Height);
    private readonly List<PointD> _points = [];
    private MainWindow _window = null!;
    private StudyBoard Board => _window.Board;
    private uint? _pointer;
    private bool _updating;
    private bool _pending;
    private SKBitmap? _background;

    public BoardPage()
    {
        InitializeComponent();
        Tool.ItemsSource = new[] { "Pen", "Text" }.Concat(Enum.GetNames<MarkKind>()).ToArray();
        Ink.ItemsSource = new[] { "Indigo", "Teal", "Coral", "Ink" };
        Tool.SelectedIndex = Ink.SelectedIndex = 0;
        Tool.SelectionChanged += (_, _) => Caption.Visibility = Tool.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        Surface.Source = _pixels;
        Timeline.ValueChanged += (_, e) =>
        {
            if (_updating) return;
            Stop();
            Board.Seek((int)e.NewValue);
            Refresh();
        };
        _replay.Tick += (_, _) =>
        {
            Board.Seek(Board.Position + 1);
            if (Board.Position == Board.Count) Stop();
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            Stop();
            _pointer = null;
            _background?.Dispose();
            _background = null;
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _window = (MainWindow)e.Parameter;
        Refresh();
    }

    private void Stop()
    {
        _replay.Stop();
        Play.Content = Board.Position < Board.Count ? "Resume" : "Replay";
    }

    private void OnPlay(object sender, RoutedEventArgs e)
    {
        if (_replay.IsEnabled) { Stop(); return; }
        if (Board.Position == Board.Count) Board.Seek(0);
        Refresh();
        Play.Content = "Pause";
        _replay.Start();
    }

    private void OnUndo(object sender, RoutedEventArgs e) { Stop(); Board.Seek(Board.Position - 1); Refresh(); }
    private void OnRedo(object sender, RoutedEventArgs e) { Stop(); Board.Seek(Board.Position + 1); Refresh(); }
    private void OnClear(object sender, RoutedEventArgs e) { Stop(); Board.Add(null); Refresh(); }

    private PointD Position(PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(Surface).Position;
        var scale = Math.Min(Surface.ActualWidth / StudyBoard.Width, Surface.ActualHeight / StudyBoard.Height);
        return new PointD(Math.Clamp((p.X - Surface.ActualWidth / 2) / scale + StudyBoard.Width / 2, 0, StudyBoard.Width),
            Math.Clamp((p.Y - Surface.ActualHeight / 2) / scale + StudyBoard.Height / 2, 0, StudyBoard.Height));
    }

    private BoardStroke Stroke() => new(Tool.SelectedIndex < 2 ? null : Enum.Parse<MarkKind>((string)Tool.SelectedItem),
        Palette[Ink.SelectedIndex], _points.ToArray(), Tool.SelectedIndex == 1 ? Caption.Text.Trim() : "");

    private void OnPress(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer is not null || !e.GetCurrentPoint(Surface).Properties.IsLeftButtonPressed) return;
        if (Tool.SelectedIndex == 1 && string.IsNullOrWhiteSpace(Caption.Text)) { Caption.Focus(FocusState.Programmatic); return; }
        Stop();
        if (!Surface.CapturePointer(e.Pointer)) return;
        _pointer = e.Pointer.PointerId;
        _points.Clear();
        _points.Add(Position(e));
        e.Handled = true;
    }

    private void OnMove(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId) return;
        var point = Position(e);
        if (point.DistanceTo(_points[^1]) < 1) return;
        if (Tool.SelectedIndex > 0 && _points.Count > 1) _points[^1] = point;
        else _points.Add(point);
        if (_pending) return;
        _pending = DispatcherQueue.TryEnqueue(() =>
        {
            _pending = false;
            if (_pointer is not null) Paint(Stroke());
        });
    }

    private void OnRelease(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId) return;
        _pointer = null;
        Surface.ReleasePointerCapture(e.Pointer);
        if (Tool.SelectedIndex != 1) _points.Add(Position(e));
        if (Tool.SelectedIndex < 2 || _points[0].DistanceTo(_points[^1]) >= 3) Board.Add(Stroke());
        Refresh();
    }

    private void OnCancel(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId) return;
        _pointer = null;
        Refresh();
    }

    private void Paint(BoardStroke? draft = null)
    {
        // Reuse the committed layer during a drag, even on boards with many strokes.
        if (draft is null)
        {
            _background?.Dispose();
            _background = Board.Render();
        }
        _background ??= Board.Render();
        using var preview = draft is null ? null : StudyBoard.Preview(_background, draft);
        using (var pixels = _pixels.PixelBuffer.AsStream()) pixels.Write((preview ?? _background).GetPixelSpan());
        _pixels.Invalidate();
    }

    private void Refresh()
    {
        Paint();
        _updating = true;
        Timeline.Maximum = Math.Max(1, Board.Count);
        Timeline.Value = Board.Position;
        _updating = false;
        Undo.IsEnabled = Board.Position > 0;
        Redo.IsEnabled = Board.Position < Board.Count;
        Timeline.IsEnabled = Play.IsEnabled = Board.Count > 0;
        if (!_replay.IsEnabled) Play.Content = Board.Position < Board.Count ? "Resume" : "Replay";
        Counter.Text = $"Step {Board.Position} of {Board.Count}";
    }

    private async void OnLayout(object sender, RoutedEventArgs e)
    {
        Stop();
        var layout = new ComboBox { ItemsSource = new[] { "Mind map", "Before and after", "Bar chart" }, SelectedIndex = 0 };
        var input = new TextBox { Header = "One item per line", AcceptsReturn = true, MinHeight = 120, MaxLength = 300 };
        var help = new TextBlock { Text = "Enter a topic and two to six branches. For a comparison enter two items. For bars enter two to six positive numbers.",
            TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Spacing = 10, Children = { layout, help, input } };
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Start a diagram", Content = panel,
            PrimaryButtonText = "Create", CloseButtonText = "Cancel" };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (Board.CreateDiagram((BoardDiagram)layout.SelectedIndex, input.Text)) return;
            args.Cancel = true;
            help.Text = "Check the number of lines and use up to 16 characters per label. Charts need positive numbers.";
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) Refresh();
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        Stop();
        try
        {
            var picker = new global::Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = "Thambi board" };
            picker.FileTypeChoices.Add("PNG image", [".png"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(_window));
            if (await picker.PickSaveFileAsync() is not { } file) return;
            using var bitmap = Board.Render(scale: 2);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            await global::Windows.Storage.FileIO.WriteBytesAsync(file, png.ToArray());
            Hint.Text = "Saved " + file.Name;
        }
        catch (Exception) { Hint.Text = "Could not save the board. Choose a different location."; }
    }
}
