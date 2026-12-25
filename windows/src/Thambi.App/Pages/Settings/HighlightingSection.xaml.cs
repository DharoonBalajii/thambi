using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Thambi.Core.Input;
using Thambi.Core.Marks;
using Thambi.Platform.Windows.Capture;
using Thambi.Services.Rendering;

namespace Thambi.App.Pages.SettingsSections;

/// <summary>
/// Settings: how Thambi's marks look and how long they stay (HighlightingSettings.swift). A small slide
/// shows every change at once. It is painted by the same code as the marks on the screen, off the UI
/// thread, and only while something on it moves.
/// </summary>
public sealed partial class HighlightingSection : UserControl
{
    private readonly DispatcherQueueTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private IReadOnlyList<ShownMark> _marks = [];
    /// <summary>What the slide shows now.</summary>
    private MarkOptions _shown = MarkOptions.Usual;
    private bool _increaseContrast;
    private bool _isPainting;
    /// <summary>False while the section itself sets the choices.</summary>
    private bool _isReady;

    public HighlightingSection()
    {
        InitializeComponent();
        foreach (var color in Enum.GetValues<MarkColor>()) ColorChoices.Items.Add(color.Title());
        foreach (var style in Enum.GetValues<MarkStyle>()) StyleChoices.Items.Add(style.Title());
        foreach (var line in Enum.GetValues<MarkLine>()) LineChoices.Items.Add(line.Title());
        foreach (var keep in Enum.GetValues<MarkKeep>()) KeepBox.Items.Add(keep.Title());
        ClearingText.Text = $"Clear marks with Escape or {PushToTalkShortcut.ClearMarksShortcutDisplayText}. While marks are on the screen, the menu of Thambi's icon next to the clock can also save them as a picture, drawn on the screenshot of your question.";
        ShowChoices();

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(16);
        _timer.Tick += (_, _) => Paint();
        Loaded += (_, _) => DrawAgain();
        Unloaded += (_, _) => _timer.Stop();
    }

    private void ShowChoices()
    {
        _isReady = false;
        var marks = App.Host.Settings.MarkOptions;
        ColorChoices.SelectedIndex = (int)marks.Color;
        StyleChoices.SelectedIndex = (int)marks.Style;
        LineChoices.SelectedIndex = (int)marks.Line;
        BlinkToggle.IsOn = marks.Blinks;
        KeepBox.SelectedIndex = (int)marks.Keep;
        PreferToggle.IsOn = marks.PrefersMarks;
        _isReady = true;
    }

    // Moving from one choice to another can report "none" in between, so an index below 0 says nothing.

    private void OnColorChosen(object sender, SelectionChangedEventArgs e)
    {
        if (ColorChoices.SelectedIndex is >= 0 and var index) Change(marks => marks with { Color = (MarkColor)index });
    }

    private void OnStyleChosen(object sender, SelectionChangedEventArgs e)
    {
        if (StyleChoices.SelectedIndex is >= 0 and var index) Change(marks => marks with { Style = (MarkStyle)index });
    }

    private void OnLineChosen(object sender, SelectionChangedEventArgs e)
    {
        if (LineChoices.SelectedIndex is >= 0 and var index) Change(marks => marks with { Line = (MarkLine)index });
    }

    private void OnKeepChosen(object sender, SelectionChangedEventArgs e)
    {
        if (KeepBox.SelectedIndex is >= 0 and var index) Change(marks => marks with { Keep = (MarkKeep)index });
    }

    private void OnBlinkToggled(object sender, RoutedEventArgs e) => Change(marks => marks with { Blinks = BlinkToggle.IsOn });

    private void OnPreferToggled(object sender, RoutedEventArgs e) => Change(marks => marks with { PrefersMarks = PreferToggle.IsOn });

    private void Change(Func<MarkOptions, MarkOptions> change)
    {
        if (!_isReady) return;
        var before = App.Host.Settings.MarkOptions;
        if (change(before) == before) return;
        try
        {
            App.Host.Settings.Update(settings => settings with { Marks = change(settings.Marks) });
            ProblemText.Visibility = Visibility.Collapsed;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ProblemText.Text = "That couldn't be saved. Check there is free space on this PC, then try again.";
            ProblemText.Visibility = Visibility.Visible;
            ShowChoices();
        }
        // How long marks stay, and when they are used, can't be seen on the slide.
        var marks = App.Host.Settings.MarkOptions;
        if (marks with { Keep = _shown.Keep, PrefersMarks = _shown.PrefersMarks } != _shown) DrawAgain();
    }

    // ------------------------------------------------------------------ the slide

    /// <summary>The marks are drawn from the beginning, one after the other, as in an answer.</summary>
    private void DrawAgain()
    {
        _shown = App.Host.Settings.MarkOptions;
        _increaseContrast = Monitors.IncreaseContrast();
        _marks = MarkSample.Shown(MarkSample.Usual(), _shown, Monitors.ReduceMotion(), _clock.Elapsed.TotalSeconds + 0.1, 0.4);
        _timer.Start();
    }

    private async void Paint()
    {
        if (_isPainting) return; // the next tick comes soon enough
        _isPainting = true;
        try
        {
            var (marks, options, contrast, time) = (_marks, _shown, _increaseContrast, _clock.Elapsed.TotalSeconds);
            var scale = XamlRoot?.RasterizationScale ?? 1;
            using var bitmap = await Task.Run(() => MarkSample.Render(marks, time, options, scale, isDark: false, increaseContrast: contrast));
            if (Preview.Source is not WriteableBitmap picture || picture.PixelWidth != bitmap.Width || picture.PixelHeight != bitmap.Height)
                picture = new WriteableBitmap(bitmap.Width, bitmap.Height);
            bitmap.Bytes.CopyTo(picture.PixelBuffer);
            picture.Invalidate();
            Preview.Source = picture;
            // This picture was the last one, unless a choice was made while it was painted.
            if (ReferenceEquals(marks, _marks) && marks.All(mark => mark.Timeline.IsSettled(time))) _timer.Stop();
        }
        catch (Exception error)
        {
            _timer.Stop();
            App.Host.Log.Warn($"The highlighting sample could not be shown: {error.GetType().Name}");
        }
        finally { _isPainting = false; }
    }
}
