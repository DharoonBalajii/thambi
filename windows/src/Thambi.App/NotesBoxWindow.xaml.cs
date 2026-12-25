using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Thambi.App.Controls;
using Thambi.Core;
using Thambi.Core.Design;
using Thambi.Core.Notes;
using Thambi.Platform.Windows.Capture;
using Thambi.Platform.Windows.Hosting;
using Thambi.Platform.Windows.Shell;
using Thambi.Services.Library;
using Windows.Graphics;

namespace Thambi.App;

/// <summary>
/// A note in a small window above the other apps (NotesPanelController.swift), to read while working
/// in one of them. There is one: another note takes the place of the first. It is left out of
/// screenshots like Thambi's other windows, and opens where the student left it. It only shows; the
/// note is changed on the Notes page, and the box shows that as soon as it is saved.
/// </summary>
public sealed partial class NotesBoxWindow : Window
{
    private const int FirstWidth = 380, FirstHeight = 440, SmallestWidth = 240, SmallestHeight = 160, Gap = 20;

    private readonly ThambiHost _host;
    private readonly DispatcherQueueTimer _rememberPlace;
    private readonly DispatcherQueueTimer _copied;
    /// <summary>Null when it could not be saved: then this box is where it can be read and copied.</summary>
    private Guid? _id;
    private string _title = "", _text = "";
    private bool _wasPlaced;

    public NotesBoxWindow(ThambiHost host)
    {
        _host = host;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = presenter.IsMinimizable = false;
        }
        FloatingWindow.LeaveOutOfPictures(WinRT.Interop.WindowNative.GetWindowHandle(this));
        ShowAppearance();

        _rememberPlace = DispatcherQueue.CreateTimer();
        _rememberPlace.Interval = TimeSpan.FromSeconds(1);
        _rememberPlace.IsRepeating = false;
        _rememberPlace.Tick += OnTimeToRemember;
        _copied = DispatcherQueue.CreateTimer();
        _copied.Interval = TimeSpan.FromSeconds(2);
        _copied.IsRepeating = false;
        _copied.Tick += OnCopiedWasRead;

        AppWindow.Changed += OnWindowChanged;
        AppWindow.Closing += OnClosing;
        // These two come from any thread.
        host.Settings.Changed += _ => DispatcherQueue.TryEnqueue(ShowAppearance);
        host.Desk.Changed += () => DispatcherQueue.TryEnqueue(Follow);
    }

    private void ShowAppearance() => (Root.RequestedTheme, AppWindow.TitleBar.PreferredTheme) = MainWindow.ThemesOf(_host.Settings.Current.Appearance);

    /// <param name="takesKeyboard">False when the student is working in another app at this moment.</param>
    public void ShowNote(Guid? id, string title, string text, bool takesKeyboard)
    {
        _id = id;
        Fill(title, text);
        TextPart.ChangeView(null, 0, null, true);
        if (!AppWindow.IsVisible) Place();
        AppWindow.Show(takesKeyboard);
        if (takesKeyboard) Activate();
    }

    private void Fill(string title, string text)
    {
        (_title, _text) = (title, text);
        TitleText.Text = title;
        Title = title;
        Reader.Markdown = text;
    }

    /// <summary>The note was changed on the Notes page. Only what is saved is shown, so not every key is.</summary>
    private void Follow()
    {
        if (_id is null || !AppWindow.IsVisible || _host.Desk.Current is not { IsEdited: false } note || note.Id != _id) return;
        var title = string.IsNullOrWhiteSpace(note.Title) ? NoteFileRules.UntitledTitle : note.Title.Trim();
        if (title != _title || note.Text != _text) Fill(title, note.Text);
    }

    // ---- Where it is ----

    private void Place()
    {
        var place = FloatingPlace.Remembered(_host.Settings.Current.NotesBoxPlace);
        var (x, y) = FloatingWindow.PointerPosition();
        // The screen that has most of it, or the nearest one when that screen is gone. The first time, the one with the pointer.
        var screen = place is { } known ? DisplayArea.GetFromRect(Pixels(known), DisplayAreaFallback.Nearest)
            : DisplayArea.GetFromPoint(new PointInt32(x, y), DisplayAreaFallback.Primary);
        var area = new RectD(screen.WorkArea.X, screen.WorkArea.Y, screen.WorkArea.Width, screen.WorkArea.Height);
        // Windows counts in pixels here, and this window may never have been on that screen.
        var scale = Monitors.At(area.Center)?.Scale ?? 1;
        var smallest = new SizeD(SmallestWidth * scale, SmallestHeight * scale);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
            (presenter.PreferredMinimumWidth, presenter.PreferredMinimumHeight) = ((int)smallest.Width, (int)smallest.Height);
        var wanted = place ?? new RectD(area.X + Gap * scale, area.Y + Gap * scale, FirstWidth * scale, FirstHeight * scale);
        _wasPlaced = true;
        AppWindow.MoveAndResize(Pixels(FloatingPlace.Within(wanted, area, smallest)));
    }

    private static RectInt32 Pixels(RectD place) => new((int)place.X, (int)place.Y, (int)place.Width, (int)place.Height);

    private void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        // Raised many times while the student drags it.
        if (!_wasPlaced || !sender.IsVisible || !(args.DidPositionChange || args.DidSizeChange)) return;
        _rememberPlace.Stop();
        _rememberPlace.Start();
    }

    private void OnTimeToRemember(DispatcherQueueTimer sender, object args) => RememberPlace();

    private void RememberPlace()
    {
        _rememberPlace.Stop();
        if (_host.IsErasing) return;
        int[] place = [AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height];
        if (place.SequenceEqual(_host.Settings.Current.NotesBoxPlace)) return;
        try { _host.Settings.Update(settings => settings with { NotesBoxPlace = place }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _host.Log.Warn($"The place of the notes box could not be saved: {error.GetType().Name}");
        }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        // Hidden, not closed: it opens again with the next note.
        args.Cancel = true;
        if (_rememberPlace.IsRunning) RememberPlace();
        sender.Hide();
    }

    // ---- What can be done with it ----

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        var isCopied = ClipboardCopy.CopyFormatted(NoteFileRules.Document(_title, _text));
        CopyButton.Content = isCopied ? "Copied" : "Couldn't copy";
        Announcement.Say(CopyButton, isCopied ? "Copied" : "Couldn't copy. Try again.");
        _copied.Stop();
        _copied.Start();
    }

    private void OnCopiedWasRead(DispatcherQueueTimer sender, object args) => CopyButton.Content = "Copy";

    private void OnLink(object? sender, string address) => _host.OpenNoteLink(address);
}
