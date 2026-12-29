using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Thambi.Core.Library;
using Thambi.Services.Library;
using Windows.Storage.Pickers;

namespace Thambi.App.Pages;

/// <summary>Add, list and remove study materials; choose subjects to keep in memory.</summary>
public sealed partial class LibraryPage : Page
{
    private MainWindow? _window;

    public LibraryPage()
    {
        InitializeComponent();
        App.Host.Library.Changed += OnLibraryChanged;
        Unloaded += (_, _) => App.Host.Library.Changed -= OnLibraryChanged;
        Refresh();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e) => _window = e.Parameter as MainWindow;

    private void OnLibraryChanged() => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        var materials = App.Host.Library.Materials.OrderBy(m => m.Subject).ThenBy(m => m.Title).ToList();
        CountText.Text = materials.Count == 0 ? "Nothing added yet" : $"{materials.Count} item{(materials.Count == 1 ? "" : "s")}";
        MaterialsList.Items.Clear();
        foreach (var material in materials) MaterialsList.Items.Add(Row(material));

        SubjectToggles.Children.Clear();
        var kept = App.Host.Settings.Current.MemorySubjects;
        foreach (var subject in App.Host.Library.Subjects)
        {
            var box = new CheckBox { Content = subject, IsChecked = kept.Contains(subject) };
            box.Checked += (_, _) => SetKept(subject, true);
            box.Unchecked += (_, _) => SetKept(subject, false);
            SubjectToggles.Children.Add(box);
        }
    }

    private static void SetKept(string subject, bool keep) =>
        App.Host.Settings.Update(s => s with
        {
            MemorySubjects = keep ? s.MemorySubjects.Append(subject).Distinct().ToList() : s.MemorySubjects.Where(x => x != subject).ToList(),
        });

    private UIElement Row(StudyMaterial material)
    {
        var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = material.Title, TextTrimming = TextTrimming.CharacterEllipsis });
        var detail = material.PageCount > 0 && material.Kind is MaterialKind.Pdf or MaterialKind.Slides ? $"{material.Subject} · {material.PageCount} pages" : material.Subject;
        if (material.PagesReadFromPictures > 0) detail += $" · {material.PagesReadFromPictures} read from pictures";
        text.Children.Add(new TextBlock { Text = detail, Style = (Style)Application.Current.Resources["ThambiHintStyle"] });
        grid.Children.Add(text);
        var read = new Button { Content = "Read" };
        read.Click += async (_, _) =>
        {
            var pages = App.Host.Library.Passages(null, material.Id).GroupBy(item => item.Passage.Page)
                .Select(group => (Page: group.Key, Text: string.Join("\n\n", group.Select(item => item.Passage.Text)))).ToArray();
            if (pages.Length == 0) return;
            var selector = new ComboBox { ItemsSource = pages.Select(item => item.Page is { } n ? $"Page {n}" : "Full text").ToArray(), SelectedIndex = 0 };
            var body = new TextBlock { Text = pages[0].Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            var scroll = new ScrollViewer { MaxHeight = 320, Content = body };
            selector.SelectionChanged += (_, _) =>
            {
                if (selector.SelectedIndex < 0) return;
                body.Text = pages[selector.SelectedIndex].Text;
                scroll.ChangeView(null, 0, null);
            };
            var panel = new StackPanel { Spacing = 12, Children = { selector, scroll } };
            await new ContentDialog { XamlRoot = XamlRoot, Title = material.Title, Content = panel, CloseButtonText = "Close" }.ShowAsync();
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(read, 1);
        grid.Children.Add(read);
        var remove = new Button { Content = "Remove" };
        remove.Click += (_, _) => App.Host.Library.Remove(material.Id);
        Grid.SetColumn(remove, 2);
        grid.Children.Add(remove);
        return grid;
    }

    private async void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        foreach (var type in new[] { ".pdf", ".pptx", ".docx", ".txt", ".md", ".html", ".htm", ".png", ".jpg", ".jpeg" }) picker.FileTypeFilter.Add(type);
        if (_window is not null) WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(_window));
        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0) return;

        AddButton.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;
        var progress = new Progress<ImportProgress>(p =>
        {
            Progress.Value = p.Total == 0 ? 0 : (double)p.Done / p.Total;
            ProgressText.Text = p.CurrentFile.Length == 0 ? "Done" : $"Reading {p.CurrentFile}…";
        });
        try
        {
            var subject = string.IsNullOrWhiteSpace(SubjectBox.Text) ? null : SubjectBox.Text.Trim();
            var result = await App.Host.Library.AddFilesAsync(files.Select(f => f.Path).ToList(), subject, progress, CancellationToken.None);
            ProgressText.Text = result.Failed.Count == 0
                ? $"Added {result.Added.Count}."
                : $"Added {result.Added.Count}. Not added: " + string.Join("; ", result.Failed.Select(f => $"{f.File} ({f.Reason})"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An async void handler that throws takes the whole app down.
            ProgressText.Text = "Couldn't save to the library. Check there is free space, then try again.";
        }
        finally
        {
            AddButton.IsEnabled = true;
        }
    }
}
