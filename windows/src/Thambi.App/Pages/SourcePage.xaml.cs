using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Thambi.App.Controls;
using Thambi.Core.Library;
using Thambi.Platform.Windows.Hosting;
using Thambi.Platform.Windows.Ocr;
using Thambi.Services.Library;
using Windows.Storage.Pickers;

namespace Thambi.App.Pages;

/// <summary>
/// A file of the library at the page an answer used, with the passage marked (SourcePageView.swift):
/// the pages of a PDF drawn at the size they are shown, a photo beside the text read from it, and
/// slides, documents and notes as text. When the passage is not found nothing is marked. When the
/// file was moved, what Thambi kept of it is shown and the file can be chosen again.
/// </summary>
public sealed partial class SourcePage : Page, IShowsRequest
{
    private const double ZoomStep = 1.25;
    private const double SmallestZoom = 0.5;
    private const double LargestZoom = 4;
    /// <summary>Of a very long text only the part around the passage is shown, so that the page opens at once.</summary>
    private const int MostCharacters = 40_000;

    /// <summary>Back from another page makes this page anew: then it shows the same again.</summary>
    private static OpenSource? _last;

    private readonly DispatcherQueueTimer _redraw;
    private OpenSource? _source;
    private StudyMaterial? _material;
    /// <summary>Cancelled when another source is opened or the page is left.</summary>
    private CancellationTokenSource _opening = new();
    private CancellationTokenSource _drawing = new();
    private bool _isOpen;

    // What is shown: the pages of a PDF, a photo, or texts (one for each slide).
    private PdfPages? _pdf;
    private bool _isPhoto;
    private IReadOnlyList<string> _texts = [];
    private int _page = 1;
    private int _count = 1;

    /// <summary>The height of the picture as a part of its width. 0 while there is none.</summary>
    private double _shape;
    private double _zoom = 1;
    /// <summary>Where the passage stands on its page. Null until it was looked for.</summary>
    private IReadOnlyList<PageBox>? _boxes;
    private bool _showsText;
    /// <summary>The page whose text stands beside the picture, or 0. A new size of the picture doesn't change it.</summary>
    private int _textIsOfPage;
    private bool _hasScrolledToMark;

    public SourcePage()
    {
        InitializeComponent();
        _redraw = DispatcherQueue.CreateTimer();
        _redraw.Interval = TimeSpan.FromMilliseconds(250);
        _redraw.IsRepeating = false;
        _redraw.Tick += OnRedraw;
        ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(ColourMarks);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private static ThambiHost Host => App.Host;

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_isOpen) return;
        if ((_source ?? _last) is { } source) Show(source);
        else StatusText.Text = "Open a file from your library, or a source below an answer.";
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _isOpen = false;
        _redraw.Stop();
        _opening.Cancel();
        _drawing.Cancel();
        // A drawn book page is several megabytes.
        PageImage.Source = null;
        _pdf = null;
    }

    public void Show(object what)
    {
        if (what is not OpenSource source) return;
        _last = _source = source;
        _isOpen = true;
        _ = OpenAsync(source);
    }

    // ---- Opening ----

    /// <summary>Never throws: nobody waits for it.</summary>
    private async Task OpenAsync(OpenSource source)
    {
        _opening.Cancel();
        _drawing.Cancel();
        _opening = new CancellationTokenSource();
        var stop = _opening.Token;
        (_pdf, _isPhoto, _texts, _boxes) = (null, false, [], null);
        (_page, _count, _shape, _zoom) = (Math.Max(1, source.Page ?? 1), 1, 0, 1);
        (_showsText, _textIsOfPage, _hasScrolledToMark) = (false, 0, false);
        PageImage.Source = null;
        Marks.Children.Clear();
        TextPart.Children.Clear();
        ShowParts(picture: false, text: false);
        ToolsPart.Visibility = ProgramButton.Visibility = NoteButton.Visibility = ChooseButton.Visibility = Visibility.Collapsed;

        _material = Host.Library.Materials.FirstOrDefault(m => m.Id == source.MaterialId);
        if (_material is not { } material)
        {
            TitleText.Text = "Source";
            StatusText.Text = "This material was removed from your library.";
            if (source.Passage.Length > 0) await ShowTextAsync(source.Passage, "", "What Thambi read", stop);
            return;
        }
        TitleText.Text = material.Title;
        StatusText.Text = "Opening";
        try
        {
            var isThere = await Task.Run(() => File.Exists(material.SourcePath), stop);
            if (stop.IsCancellationRequested) return;
            NoteButton.Visibility = Shown(isThere && material.Kind == MaterialKind.Note);
            ProgramButton.Visibility = Shown(isThere && StudyLibrary.MayOpenInProgram(Path.GetExtension(material.SourcePath)));
            if (!isThere)
            {
                ChooseButton.Visibility = Shown(material.Kind != MaterialKind.Note);
                await ShowKeptAsync(material, source, "The original file has moved or was deleted. Showing what Thambi kept of it.", stop);
            }
            else if (material.Kind == MaterialKind.Pdf) await OpenPdfAsync(material, source, stop);
            else if (material.Kind == MaterialKind.Image) await OpenPhotoAsync(material, source, stop);
            else await OpenTextsAsync(material, source, stop);
        }
        catch (OperationCanceledException) { /* another source, or the page was left */ }
        catch (Exception error)
        {
            Host.Log.Warn($"A source could not be shown: {error.GetType().Name}");
            if (!stop.IsCancellationRequested) StatusText.Text = "This file couldn't be shown. It may be open in another program or damaged.";
        }
    }

    private async Task OpenPdfAsync(StudyMaterial material, OpenSource source, CancellationToken stop)
    {
        var pdf = await PdfPages.OpenAsync(material.SourcePath, Host.Log);
        if (stop.IsCancellationRequested) return;
        if (pdf is null)
        {
            await ShowKeptAsync(material, source, "This PDF couldn't be opened. It may be damaged or locked with a password. Showing what Thambi kept of it.", stop);
            return;
        }
        _pdf = pdf;
        _count = pdf.Count;
        _page = Math.Min(_page, _count);
        ShowParts(picture: true, text: false);
        ShowTools();
        await DrawAsync();
    }

    private async Task OpenPhotoAsync(StudyMaterial material, OpenSource source, CancellationToken stop)
    {
        try
        {
            // Read whole first, so that the file is not held open and can be moved or deleted.
            var bytes = await Task.Run(() => File.ReadAllBytes(material.SourcePath), stop);
            using var stream = new MemoryStream(bytes);
            // A photo of a phone has far more pixels than any window shows.
            var picture = new BitmapImage { DecodePixelWidth = 2_000 };
            await picture.SetSourceAsync(stream.AsRandomAccessStream());
            if (stop.IsCancellationRequested) return;
            if (picture.PixelWidth > 0) _shape = (double)picture.PixelHeight / picture.PixelWidth;
            PageImage.Source = picture;
            AutomationProperties.SetName(PageImage, $"Photo of {material.Title}");
            _isPhoto = true;
            StatusText.Text = LibraryText.Detail(material);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Host.Log.Warn($"A photo could not be shown: {error.GetType().Name}");
            StatusText.Text = "This photo couldn't be shown here. Showing the text Thambi read in it.";
        }
        if (stop.IsCancellationRequested) return;
        ShowParts(picture: _isPhoto, text: true);
        ShowTools();
        LayOut();
        var text = await Task.Run(() => SourceText.Kept(Host.Library, material.Id, null), stop);
        if (stop.IsCancellationRequested) return;
        await ShowTextAsync(text.Length > 0 ? text : "No text could be read in it. Read it with AI from its menu in your library.", source.Passage, "What Thambi read", stop);
    }

    private async Task OpenTextsAsync(StudyMaterial material, OpenSource source, CancellationToken stop)
    {
        IReadOnlyList<string> texts;
        try { texts = await Task.Run(() => SourceText.OfFileAsync(material, stop), stop); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Host.Log.Warn($"The text of a source could not be read: {error.GetType().Name}");
            await ShowKeptAsync(material, source, "This file couldn't be read. It may be open in another program or damaged. Showing what Thambi kept of it.", stop);
            return;
        }
        if (stop.IsCancellationRequested) return;
        _texts = texts;
        _count = Math.Max(1, texts.Count);
        _page = Math.Min(_page, _count);
        ShowTools();
        await ShowTextOfPageAsync();
    }

    /// <summary>The file can't be shown: the passages in the library are still there to read.</summary>
    private async Task ShowKeptAsync(StudyMaterial material, OpenSource source, string status, CancellationToken stop)
    {
        StatusText.Text = status;
        var text = await Task.Run(() => SourceText.Kept(Host.Library, material.Id, source.Page), stop);
        if (stop.IsCancellationRequested) return;
        if (text.Length == 0) text = source.Passage;
        await ShowTextAsync(text, source.Passage, source.Page is { } page ? $"What Thambi read on page {page}" : "What Thambi read", stop);
    }

    // ---- The picture of a page ----

    /// <summary>Draws the page at the size it is shown. Never throws: buttons and the timer start it.</summary>
    private async Task DrawAsync()
    {
        if (_pdf is not { } pdf || _source is not { } source || _material is not { } material) return;
        _drawing.Cancel();
        _drawing = new CancellationTokenSource();
        var stop = _drawing.Token;
        var number = _page;
        var width = ShownWidth();
        if (width <= 0) return; // not laid out yet: OnPictureAreaChanged comes
        var pixels = (int)Math.Clamp(Math.Round(width * (XamlRoot?.RasterizationScale ?? 1)), 200, 4_000);
        try
        {
            var drawn = await Task.Run(() => pdf.DrawAsync(number, pixels, stop), stop);
            if (stop.IsCancellationRequested) return;
            using var stream = new MemoryStream(drawn.Picture);
            var picture = new BitmapImage();
            await picture.SetSourceAsync(stream.AsRandomAccessStream());
            if (stop.IsCancellationRequested) return;
            _shape = drawn.Height / drawn.Width;
            PageImage.Source = picture;
            AutomationProperties.SetName(PageImage, $"Page {number} of {material.Title}");
            LayOut();

            if (_boxes is null && number == (source.Page ?? 1) && source.Passage.Length > 0)
            {
                StatusText.Text = "Looking for the passage";
                var boxes = await Task.Run(() => PassageOnPage.Boxes(material.SourcePath, number, source.Passage, drawn.Width, drawn.Height), stop);
                if (stop.IsCancellationRequested) return;
                _boxes = boxes;
                LayOut();
                // What can't be marked is shown as text beside the page.
                if (boxes.Count == 0) _showsText = true;
            }
            ShowPdfStatus(material, source);
            await ShowPdfTextAsync(material, source, stop);
        }
        catch (OperationCanceledException) { /* another page or size is on its way */ }
        catch (Exception error)
        {
            Host.Log.Warn($"A page could not be drawn: {error.GetType().Name}");
            if (stop.IsCancellationRequested) return;
            PageImage.Source = null;
            Marks.Children.Clear();
            StatusText.Text = $"Page {number} couldn't be drawn here. Open the file in the usual program to see it.";
        }
    }

    private void ShowPdfStatus(StudyMaterial material, OpenSource source)
    {
        var place = source.Page ?? 1;
        StatusText.Text = source.Passage.Length == 0 ? LibraryText.Detail(material)
            : _page != place ? $"The passage is on page {place}."
            : _boxes is { Count: > 0 } ? "The passage is highlighted."
            : material.PagesReadFromPictures > 0 || material.PagesReadWithAi.Contains(place) ? "Showing the page. The passage was read from a picture, so it can't be highlighted."
            : "Showing the page. The passage wasn't found in it word for word, so nothing is highlighted.";
    }

    private double ShownWidth() => Math.Max(0, PictureScroller.ActualWidth - 32) * _zoom;

    /// <summary>The picture and the marks at the size they have now. The picture is stretched until the sharp one is drawn.</summary>
    private void LayOut()
    {
        var width = ShownWidth();
        if (width <= 0 || _shape <= 0) return;
        var height = width * _shape;
        (Sheet.Width, Sheet.Height) = (width, height);
        Marks.Children.Clear();
        if (_pdf is null || _boxes is null || _page != (_source?.Page ?? 1)) return;
        foreach (var box in _boxes)
        {
            var mark = new Microsoft.UI.Xaml.Shapes.Rectangle
            {
                Style = (Style)Resources["PassageMarkStyle"],
                Width = Math.Max(1, (box.Right - box.Left) * width),
                Height = Math.Max(1, (box.Bottom - box.Top) * height),
            };
            Canvas.SetLeft(mark, box.Left * width);
            Canvas.SetTop(mark, box.Top * height);
            Marks.Children.Add(mark);
        }
        if (_hasScrolledToMark || Marks.Children.Count == 0) return;
        _hasScrolledToMark = true;
        ScrollTo((FrameworkElement)Marks.Children[0]);
    }

    /// <summary>After the page is laid out, or there is nowhere to scroll to yet.</summary>
    private void ScrollTo(FrameworkElement element) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,
        () => element.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.3, AnimationDesired = false }));

    private void OnPictureAreaChanged(object sender, SizeChangedEventArgs e)
    {
        LayOut();
        if (e.PreviousSize.Width > 0) DrawSoon();
        else _ = DrawAsync();
    }

    private async void OnRedraw(DispatcherQueueTimer sender, object args) => await DrawAsync();

    /// <summary>Not with every step of a window being made wider.</summary>
    private void DrawSoon()
    {
        if (_pdf is null) return;
        _redraw.Stop();
        _redraw.Start();
    }

    // ---- Text ----

    private async void OnToggleText(object sender, RoutedEventArgs e)
    {
        if (_material is not { } material || _source is not { } source) return;
        _showsText = !_showsText;
        try { await ShowPdfTextAsync(material, source, _opening.Token); }
        catch (OperationCanceledException) { }
    }

    /// <summary>The text of a PDF's page beside its picture: for a passage that can't be marked, and for who can't read the picture.</summary>
    private async Task ShowPdfTextAsync(StudyMaterial material, OpenSource source, CancellationToken stop)
    {
        TextButton.Content = _showsText ? "Hide the text" : "Show the text";
        ShowParts(picture: true, text: _showsText);
        var number = _page;
        if (!_showsText || _textIsOfPage == number) return;
        var text = await Task.Run(() => SourceText.Kept(Host.Library, material.Id, number), stop);
        if (stop.IsCancellationRequested || number != _page) return;
        await ShowTextAsync(text.Length > 0 ? text : "Thambi has no text of this page.", number == (source.Page ?? 1) ? source.Passage : "", $"What Thambi read on page {number}", stop);
        if (!stop.IsCancellationRequested) _textIsOfPage = number;
    }

    /// <summary>One slide, or a whole document.</summary>
    private async Task ShowTextOfPageAsync()
    {
        if (_source is not { } source || _material is not { } material || _page > _texts.Count) return;
        var isPlace = _page == Math.Min(source.Page ?? 1, _count);
        var isMarked = await ShowTextAsync(_texts[_page - 1], isPlace ? source.Passage : "", material.Kind == MaterialKind.Slides ? $"Slide {_page}" : "", _opening.Token);
        StatusText.Text = source.Passage.Length == 0 ? LibraryText.Detail(material)
            : !isPlace ? $"The passage is on slide {source.Page}."
            : isMarked ? "The passage is highlighted."
            : "The passage wasn't found word for word, so nothing is highlighted. The file may have changed since you added it.";
    }

    /// <summary>Shows a text with the passage marked and in view. True when it was found.</summary>
    private async Task<bool> ShowTextAsync(string text, string passage, string heading, CancellationToken stop)
    {
        var paragraphs = await Task.Run(() => PassageFinder.Paragraphs(text, passage, MostCharacters));
        if (stop.IsCancellationRequested) return false;
        ShowParts(picture: _pdf is not null || _isPhoto, text: true);
        TextHeading.Text = heading;
        TextHeading.Visibility = Shown(heading.Length > 0);
        TextPart.Children.Clear();
        TextBlock? marked = null;
        foreach (var paragraph in paragraphs)
        {
            var block = new TextBlock { Text = paragraph.Text, Style = (Style)Resources["SourceTextStyle"], Tag = paragraph };
            if (paragraph.MarkLength > 0)
            {
                Mark(block, paragraph);
                marked ??= block;
            }
            TextPart.Children.Add(block);
        }
        if (paragraphs.Count == 0) TextPart.Children.Add(new TextBlock { Text = "There is no text here.", Style = (Style)Application.Current.Resources["ThambiHintStyle"] });
        if (text.Length > MostCharacters)
            TextPart.Children.Add(new TextBlock { Text = "This is part of a long text. Open the file in the usual program to see all of it.", Style = (Style)Application.Current.Resources["ThambiHintStyle"] });
        if (marked is not null) ScrollTo(marked);
        else TextScroller.ChangeView(null, 0, null, true);
        return marked is not null;
    }

    private void Mark(TextBlock block, MarkedText paragraph)
    {
        block.TextHighlighters.Clear();
        var mark = new TextHighlighter { Background = MarkProbe.Background, Foreground = TextProbe.Foreground };
        mark.Ranges.Add(new TextRange { StartIndex = paragraph.MarkStart, Length = paragraph.MarkLength });
        block.TextHighlighters.Add(mark);
    }

    /// <summary>Marks in text have their colour from code, so they are made again for the other theme.</summary>
    private void ColourMarks()
    {
        foreach (var block in TextPart.Children.OfType<TextBlock>())
            if (block.Tag is MarkedText { MarkLength: > 0 } paragraph) Mark(block, paragraph);
    }

    // ---- Which page, and how large ----

    private void ShowParts(bool picture, bool text)
    {
        PictureScroller.Visibility = Shown(picture);
        TextScroller.Visibility = Shown(text);
        PictureColumn.Width = new GridLength(picture ? 2 : 0, GridUnitType.Star);
        TextColumn.Width = new GridLength(text ? 1 : 0, GridUnitType.Star);
    }

    private void ShowTools()
    {
        var isPicture = _pdf is not null || _isPhoto;
        ToolsPart.Visibility = Shown(isPicture || _count > 1);
        PlacePart.Visibility = Shown(_count > 1);
        ZoomPart.Visibility = Shown(isPicture);
        TextButton.Visibility = Shown(_pdf is not null);
        var name = _pdf is not null ? "Page" : "Slide";
        PlaceBox.Text = _page.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AutomationProperties.SetName(PlaceBox, $"{name} number");
        CountText.Text = $"of {_count}";
        PreviousButton.IsEnabled = _page > 1;
        NextButton.IsEnabled = _page < _count;
        SmallerButton.IsEnabled = _zoom > SmallestZoom;
        LargerButton.IsEnabled = _zoom < LargestZoom;
    }

    private void GoToPage(int page)
    {
        page = Math.Clamp(page, 1, _count);
        if (page == _page)
        {
            ShowTools(); // puts the right number back in the box
            return;
        }
        _page = page;
        ShowTools();
        Announcement.Say(PlaceBox, $"{(_pdf is not null ? "Page" : "Slide")} {_page} of {_count}");
        if (_pdf is null) _ = ShowTextOfPageSafelyAsync();
        else
        {
            Marks.Children.Clear();
            PictureScroller.ChangeView(null, 0, null, true);
            _ = DrawAsync();
        }
    }

    private async Task ShowTextOfPageSafelyAsync()
    {
        try { await ShowTextOfPageAsync(); }
        catch (Exception error) { Host.Log.Warn($"A slide could not be shown: {error.GetType().Name}"); }
    }

    private void OnPrevious(object sender, RoutedEventArgs e) => GoToPage(_page - 1);
    private void OnNext(object sender, RoutedEventArgs e) => GoToPage(_page + 1);

    private void OnPageKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != global::Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        GoToTypedPage();
    }

    private void OnPlaceBoxLeft(object sender, RoutedEventArgs e) => GoToTypedPage();

    private void GoToTypedPage() => GoToPage(int.TryParse(PlaceBox.Text, out var page) ? page : _page);

    private void OnSmaller(object sender, RoutedEventArgs e) => Zoom(_zoom / ZoomStep);
    private void OnFit(object sender, RoutedEventArgs e) => Zoom(1);
    private void OnLarger(object sender, RoutedEventArgs e) => Zoom(_zoom * ZoomStep);

    private void Zoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, SmallestZoom, LargestZoom);
        ShowTools();
        LayOut();
        DrawSoon();
    }

    // ---- Actions ----

    private void OnBack(object sender, RoutedEventArgs e) => App.Main.GoBack();

    private void OnOpenInProgram(object sender, RoutedEventArgs e)
    {
        if (_material is { } material && !Host.OpenInUsualProgram(material.SourcePath)) StatusText.Text = "Windows couldn't open this file.";
    }

    private void OnOpenNote(object sender, RoutedEventArgs e)
    {
        if (_material is { } material) App.Main.Open("notes", new OpenNote(material.SourcePath));
    }

    private async void OnChooseAgain(object sender, RoutedEventArgs e)
    {
        if (_material is not { } material || _source is not { } source) return;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            // The ending comes from the library's own list, and Windows takes only one that begins with a dot.
            picker.FileTypeFilter.Add(Path.GetExtension(material.SourcePath) is { Length: > 1 } ending ? ending : "*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Main));
            if (await picker.PickSingleFileAsync() is not { } file) return;
            var problem = await Host.Library.FileIsNowAtAsync(material.Id, file.Path);
            // The student may have opened something else meanwhile.
            if (!_isOpen || !ReferenceEquals(source, _source)) return;
            if (problem is null) Show(source);
            else StatusText.Text = problem;
        }
        catch (Exception error)
        {
            Host.Log.Warn($"A moved file could not be chosen again: {error.GetType().Name}");
            StatusText.Text = "That file couldn't be used. Check there is free space, then try again.";
        }
    }
}
