using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Thambi.Core.Notes;
using Thambi.Core.Study;
using Thambi.Services.Rendering;
using Windows.UI.ViewManagement;

namespace Thambi.App.Controls;

/// <summary>
/// Shows an answer or a note: headings, lists, tables, code and formulas, with text that can be
/// selected. While an answer is being written only its last part is made again. A link is never
/// opened here: the page decides in <see cref="LinkClicked"/>.
/// </summary>
public sealed partial class MarkdownView : UserControl
{
    /// <summary>The first line of a list item starts this far in, for each level.</summary>
    private const double LevelIndent = 20;
    private const double FormulaSize = 17;

    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.Register(
        nameof(Markdown), typeof(string), typeof(MarkdownView), new PropertyMetadata("", (view, _) => ((MarkdownView)view).Update()));

    private readonly UISettings _settings = new();
    /// <summary>What is shown: one element in <c>Parts</c> for each.</summary>
    private IReadOnlyList<AnswerPart> _shown = [];

    /// <summary>The student clicked a link. The address is a web page or an e-mail address, checked by the notes rules.</summary>
    public event EventHandler<string>? LinkClicked;

    public MarkdownView()
    {
        InitializeComponent();
        // Formulas are pictures: they are drawn again for the other theme, once the colours have changed.
        ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(DrawFormulas);
        Loaded += (_, _) => DrawFormulas();
    }

    public string Markdown
    {
        get => (string)GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value ?? "");
    }

    private Style StyleNamed(string key) => (Style)Resources[key];

    private void Update()
    {
        var parts = AnswerParts.Split(Markdown ?? "");
        var same = AnswerParts.SameAtStart(_shown, parts);
        while (Parts.Children.Count > same) Parts.Children.RemoveAt(Parts.Children.Count - 1);
        foreach (var part in parts.Skip(same)) Parts.Children.Add(Element(part));
        _shown = parts;
    }

    private UIElement Element(AnswerPart part) => part switch
    {
        AnswerPart.Code code => CodeBox(code.Text),
        AnswerPart.Formula formula => FormulaBox(formula.Latex),
        AnswerPart.Prose prose => ProseBlock(prose.Markdown),
        _ => new StackPanel(),
    };

    // ---------------------------------------------------------------- text

    private StackPanel ProseBlock(string markdown)
    {
        var panel = new StackPanel { Spacing = 6 };
        foreach (var line in NotesMarkdown.Lines(markdown))
        {
            switch (line.Kind)
            {
                case NoteLineKind.Heading:
                    var heading = TextFrom(line.Runs, "AnswerHeadingStyle");
                    AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level3);
                    panel.Children.Add(heading);
                    break;
                case NoteLineKind.Bullet: panel.Children.Add(ListItem("\u2022", line)); break;
                case NoteLineKind.Numbered: panel.Children.Add(ListItem(line.Number + ".", line)); break;
                case NoteLineKind.Table: panel.Children.Add(Table(line)); break;
                case NoteLineKind.Paragraph: panel.Children.Add(TextFrom(line.Runs, "AnswerTextStyle")); break;
                case NoteLineKind.Spacer: break;
            }
        }
        return panel;
    }

    private Grid ListItem(string marker, NoteLine line)
    {
        var grid = new Grid { Margin = new Thickness(line.Level * LevelIndent, 0, 0, 0), ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 12 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock { Text = marker, Style = StyleNamed("AnswerMarkerStyle") });
        var text = TextFrom(line.Runs, "AnswerTextStyle");
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }

    private Grid Table(NoteLine line)
    {
        var grid = new Grid();
        var columns = line.TableRows[0].Count;
        for (var column = 0; column < columns; column++)
        {
            // Wide where the text is long, but no column is squeezed to nothing.
            var longest = line.TableRows.Max(row => NotesMarkdown.PlainText(row[column]).Length);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Clamp(longest, 8, 40), GridUnitType.Star) });
        }
        for (var row = 0; row < line.TableRows.Count; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var column = 0; column < columns; column++)
            {
                var text = TextFrom(line.TableRows[row][column], "AnswerTextStyle");
                if (row == 0 && line.HasHeader) text.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                var cell = new Border { Style = StyleNamed("AnswerCellStyle"), Child = text };
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                grid.Children.Add(cell);
            }
        }
        return grid;
    }

    private TextBlock TextFrom(IReadOnlyList<NoteRun> runs, string style)
    {
        var block = new TextBlock { Style = StyleNamed(style) };
        foreach (var run in runs) block.Inlines.Add(InlineFrom(run));
        return block;
    }

    private Inline InlineFrom(NoteRun run)
    {
        var text = new Run { Text = run.Text };
        if (run.IsBold) text.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        if (run.IsItalic) text.FontStyle = global::Windows.UI.Text.FontStyle.Italic;
        if (run.IsStruck) text.TextDecorations = global::Windows.UI.Text.TextDecorations.Strikethrough;
        if (run.IsCode) text.FontFamily = (FontFamily)Application.Current.Resources["ThambiMonoFont"];
        if (run.Link is not { } address) return text;
        // No NavigateUri: with one, Windows would open the address by itself.
        var link = new Hyperlink();
        link.Inlines.Add(text);
        link.Click += (_, _) => LinkClicked?.Invoke(this, address);
        return link;
    }

    // ---------------------------------------------------------------- code and formulas

    private Border CodeBox(string code) => new()
    {
        Style = StyleNamed("AnswerCodeBoxStyle"),
        Child = Sideways(new TextBlock { Text = code, Style = StyleNamed("AnswerCodeStyle") }),
    };

    /// <summary>A line of code or a formula that is wider than the page can be moved sideways.</summary>
    private static ScrollViewer Sideways(UIElement content) => new()
    {
        Content = content,
        HorizontalScrollMode = ScrollMode.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollMode = ScrollMode.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };

    /// <summary>The formula as text at first, so there is something to read at once. The drawn one replaces it.</summary>
    private Border FormulaBox(string latex)
    {
        var box = new Border { Tag = latex, HorizontalAlignment = HorizontalAlignment.Left, Child = FormulaAsText(latex) };
        if (IsLoaded) DrawFormula(box, latex);
        return box;
    }

    private TextBlock FormulaAsText(string latex) =>
        new() { Text = StudyMath.Linear(StudyMath.Parse(latex)), Style = StyleNamed("AnswerTextStyle") };

    private void DrawFormulas()
    {
        foreach (var box in Parts.Children.OfType<Border>())
            if (box.Tag is string latex) DrawFormula(box, latex);
    }

    private async void DrawFormula(Border box, string latex)
    {
        var options = new MathRenderer.Options
        {
            IsDark = ActualTheme == ElementTheme.Dark,
            Size = FormulaSize * _settings.TextScaleFactor,
            Scale = XamlRoot?.RasterizationScale ?? 1,
            Ink = TextColour(),
        };
        try
        {
            var picture = await Task.Run(() => MathRenderer.Render(latex, options));
            // Null: words in a script that only Windows sets right. The text stays.
            // The theme may have changed meanwhile, and then the next picture is on its way.
            if (picture is null || options.IsDark != (ActualTheme == ElementTheme.Dark)) return;
            using var stream = new MemoryStream(picture.Png);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
            var image = new Image { Source = bitmap, Width = picture.Width, Height = picture.Height, Stretch = Stretch.Uniform };
            AutomationProperties.SetName(image, picture.Readable);
            box.Child = Sideways(image);
        }
        catch (Exception error)
        {
            // The formula stays as text. An exception here would close the app.
            App.Host.Log.Warn($"A formula could not be drawn: {error.GetType().Name}");
        }
    }

    /// <summary>The colour the text really has here, so a formula also fits high contrast.</summary>
    private (byte R, byte G, byte B)? TextColour() =>
        ColourProbe.Foreground is SolidColorBrush brush ? (brush.Color.R, brush.Color.G, brush.Color.B) : null;
}
