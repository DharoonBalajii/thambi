using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Thambi.Core.Library;
using Thambi.Core.Study;
using VirtualKey = Windows.System.VirtualKey;

namespace Thambi.App.Controls;

/// <summary>
/// Ctrl + K (CommandPalette.swift): go anywhere and find anything, by name, and passages in the
/// materials by what they say. All of it is on this PC. Which results show, and in which order, is
/// in PaletteList.cs; what there is to find is in <see cref="CommandPaletteEntries"/>.
/// </summary>
public sealed partial class CommandPalette : UserControl
{
    private const int MostPassages = 5;
    /// <summary>Not on every key: looking through a big library takes a moment.</summary>
    private static readonly TimeSpan PauseBeforePassages = TimeSpan.FromMilliseconds(220);

    private readonly List<(PaletteEntry Entry, Button Row)> _rows = [];
    private IReadOnlyList<PaletteEntry> _entries = [];
    private int _selection;
    /// <summary>Goes up with every search and when the box closes, so that a late result is thrown away.</summary>
    private int _search;
    private bool _isNaming;
    /// <summary>Enter came before the names for what was typed were found.</summary>
    private bool _runsWhenFound;
    /// <summary>Where the keyboard was, to go back to.</summary>
    private Control? _before;

    public CommandPalette() => InitializeComponent();

    public bool IsOpen => Visibility == Visibility.Visible;

    public void Open()
    {
        if (IsOpen) return;
        _before = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as Control : null;
        _entries = CommandPaletteEntries.All();
        QueryBox.Text = "";
        Visibility = Visibility.Visible;
        _ = SearchAsync();
        // After the layout: what was hidden until now can't take the keyboard yet.
        DispatcherQueue.TryEnqueue(() => QueryBox.Focus(FocusState.Programmatic));
        _ = AddConversationsAsync();
    }

    public void Close()
    {
        if (!IsOpen) return;
        _search++;
        _runsWhenFound = false;
        Visibility = Visibility.Collapsed;
        _rows.Clear();
        Results.Children.Clear();
        _before?.Focus(FocusState.Programmatic);
        _before = null;
    }

    /// <summary>They are read from the disk the first time, which must not hold up the box.</summary>
    private async Task AddConversationsAsync()
    {
        var conversations = App.Host.Conversations.LoadAsync();
        if (conversations.IsCompletedSuccessfully) return;
        try { await conversations; }
        catch (Exception error)
        {
            App.Host.Log.Warn($"The conversations could not be read for the search: {error.GetType().Name}");
            return;
        }
        if (!IsOpen) return;
        _entries = CommandPaletteEntries.All();
        if (QueryBox.Text.Length > 0) await SearchAsync();
    }

    // ---- Searching ----

    private void OnQueryChanged(object sender, TextChangedEventArgs e)
    {
        if (IsOpen) _ = SearchAsync();
    }

    private async Task SearchAsync()
    {
        var search = ++_search;
        var query = QueryBox.Text;
        var entries = _entries;
        _isNaming = true;
        try
        {
            // There can be thousands of cards.
            var named = await Task.Run(() => PaletteList.Named(query, entries));
            if (search != _search) return;
            var looksInside = query.Trim().Length >= PaletteList.MinimumPassageQuery;
            _isNaming = false;
            _rows.Clear();
            Results.Children.Clear();
            _selection = 0;
            Add(named);
            Select(0);
            Scroller.ChangeView(null, 0, null, true);
            ShowStatus(looksInside);
            if (_runsWhenFound)
            {
                _runsWhenFound = false;
                if (_rows.Count > 0)
                {
                    Run(_rows[0].Entry);
                    return;
                }
            }
            if (!looksInside) return;

            await Task.Delay(PauseBeforePassages);
            if (search != _search) return;
            var (sources, isRelevant) = await App.Host.Library.FindSourcesAsync(query.Trim(), null, MostPassages, CancellationToken.None);
            if (search != _search) return;
            Add(PaletteList.Passages(query, sources, isRelevant).Select(source => CommandPaletteEntries.Passage(query, source)));
            // The choice stays where the student moved it. Without names the first passage is it.
            Select(_selection);
            ShowStatus(isLooking: false);
        }
        catch (Exception error)
        {
            App.Host.Log.Warn($"The search could not finish: {error.GetType().Name}");
            if (search != _search) return;
            _isNaming = false;
            ShowStatus(isLooking: false);
        }
    }

    private void ShowStatus(bool isLooking)
    {
        StatusText.Text = isLooking ? "Looking through your materials" : "Nothing found";
        StatusText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_rows.Count == 0 && !isLooking) Announcement.Say(QueryBox, StatusText.Text);
    }

    // ---- The rows ----

    private static Style StyleNamed(string key) => (Style)Application.Current.Resources[key];

    private void Add(IEnumerable<PaletteEntry> entries)
    {
        foreach (var entry in entries)
        {
            if (_rows.Count == 0 || _rows[^1].Entry.Group != entry.Group)
            {
                var heading = new TextBlock { Text = entry.Group.Title(), Style = StyleNamed("ThambiHintStyle"), Margin = new Thickness(10, _rows.Count == 0 ? 0 : 10, 10, 2) };
                AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
                Results.Children.Add(heading);
            }
            var row = Row(entry);
            var index = _rows.Count;
            row.Click += (_, _) => Run(entry);
            // Reached with Tab. A click needs no choosing, and must not change the row while it is pressed.
            row.GotFocus += (_, _) =>
            {
                if (row.FocusState == FocusState.Keyboard) Select(index);
            };
            _rows.Add((entry, row));
            Results.Children.Add(row);
        }
    }

    private static Button Row(PaletteEntry entry)
    {
        var content = new Grid { ColumnSpacing = 12 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(new TextBlock { Text = entry.Title, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        if (entry.Detail.Length > 0)
        {
            // The back of a card can be a paragraph: one line of it.
            var detail = new TextBlock
            {
                Text = entry.Detail,
                Style = StyleNamed("ThambiHintStyle"),
                MaxWidth = 220,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(detail, 1);
            content.Children.Add(detail);
        }
        var row = new Button { Content = content, Style = StyleNamed("ThambiRowButtonStyle") };
        AutomationProperties.SetName(row, Spoken(entry));
        return row;
    }

    private static string Spoken(PaletteEntry entry) =>
        entry.Detail.Length > 0 ? $"{entry.Title}, {entry.Detail}, {entry.Group.Title()}" : $"{entry.Title}, {entry.Group.Title()}";

    private void Select(int index)
    {
        if (index < 0 || index >= _rows.Count) return;
        if (_selection < _rows.Count) _rows[_selection].Row.Style = StyleNamed("ThambiRowButtonStyle");
        _selection = index;
        _rows[index].Row.Style = StyleNamed("ThambiChosenRowButtonStyle");
    }

    private void Run(PaletteEntry entry)
    {
        // First, so that the page it goes to can take the keyboard.
        Close();
        try { entry.Run(); }
        catch (Exception error)
        {
            App.Host.Log.Warn($"A search result could not be opened: {error.GetType().Name}");
            App.Main.ShowNotice("That couldn't be opened.");
        }
    }

    // ---- Keys ----

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape:
                Close();
                break;
            case VirtualKey.Down:
                Move(1);
                break;
            case VirtualKey.Up:
                Move(-1);
                break;
            // On a row that was reached with Tab, Enter presses that row by itself.
            case VirtualKey.Enter when QueryBox.FocusState != FocusState.Unfocused:
                if (_isNaming) _runsWhenFound = true;
                else if (_selection < _rows.Count) Run(_rows[_selection].Entry);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Move(int by)
    {
        if (_rows.Count == 0) return;
        Select(Math.Clamp(_selection + by, 0, _rows.Count - 1));
        var (entry, row) = _rows[_selection];
        row.StartBringIntoView();
        // The keyboard stays in the box, so Narrator is told what is chosen.
        if (QueryBox.FocusState != FocusState.Unfocused) Announcement.Say(QueryBox, Spoken(entry));
        else row.Focus(FocusState.Keyboard);
    }

    private void OnOutsideTapped(object sender, TappedRoutedEventArgs e) => Close();
}
