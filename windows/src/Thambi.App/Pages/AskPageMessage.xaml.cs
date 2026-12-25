using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Thambi.App.Controls;
using Thambi.Core.Ai;
using Thambi.Core.Ask;
using Thambi.Core.Library;
using Thambi.Core.Notes;
using Thambi.Core.Study;
using Windows.UI.ViewManagement;

namespace Thambi.App.Pages;

/// <summary>
/// One question or one answer on the Ask page (ChatMessageView in AskPage.swift). It shows what the
/// conversation holds and passes clicks on; the page calls <see cref="Show"/> when something changed.
/// </summary>
public sealed partial class AskPageMessage : UserControl
{
    private static readonly bool MayAnimate = new UISettings().AnimationsEnabled;

    /// <summary>Empty until the first <see cref="Show"/>, right after it is made.</summary>
    private StudyChatMessage _message = new() { IsStudent = true, Text = "" };
    private (bool MayAskAgain, bool MayGoOn, bool MayWrite, bool HasMaterials)? _around;

    public AskPageMessage() => InitializeComponent();

    public Guid MessageId => _message.Id;

    /// <param name="mayAskAgain">It is the last answer and nothing is being written.</param>
    /// <param name="mayGoOn">It is the last answer, and it was cut off.</param>
    /// <param name="mayWrite">The study mode now lets answers become notes.</param>
    public void Show(StudyChatMessage message, bool mayAskAgain, bool mayGoOn, bool mayWrite, bool hasMaterials)
    {
        // While the last answer is written, the ones above it stay as they are.
        if (ReferenceEquals(message, _message) && _around == (mayAskAgain, mayGoOn, mayWrite, hasMaterials)) return;
        _message = message;
        _around = (mayAskAgain, mayGoOn, mayWrite, hasMaterials);

        StudentPart.Visibility = Shown(message.IsStudent);
        AnswerPart.Visibility = Shown(!message.IsStudent);
        if (message.IsStudent)
        {
            StudentText.Text = message.Text;
            return;
        }

        var isWaiting = message.IsStreaming && message.Text.Length == 0 && message.ErrorText is null;
        var wasStopped = !message.IsStreaming && message.Text.Length == 0 && message.ErrorText is null;
        WorkingRow.Visibility = Shown(isWaiting || wasStopped);
        WorkingRing.IsActive = isWaiting && MayAnimate;
        WorkingRing.Visibility = Shown(isWaiting && MayAnimate);
        WorkingText.Text = wasStopped ? "Stopped before there was an answer."
            : message.IsAboutScreen ? "Looking at your screen. Thambi says the answer, and the words come here after."
            : message.Sources.Count == 0 ? "Looking through your materials"
            : $"Reading {message.Sources.Count} passage{(message.Sources.Count == 1 ? "" : "s")}";
        AnswerText.Markdown = message.Text;
        AnswerText.Visibility = Shown(message.Text.Length > 0);
        CutOffText.Text = CutOffAnswer.Line;
        CutOffPart.Visibility = Shown(message.WasCutOff && !message.IsStreaming);
        GoOnButton.Content = CutOffAnswer.ButtonTitle;
        GoOnButton.Visibility = Shown(mayGoOn);
        ProblemText.Text = message.ErrorText ?? "";
        ProblemText.Visibility = Shown(message.ErrorText is not null);

        var isWhole = !message.IsStreaming && message.ErrorText is null && message.Text.Length > 0;
        ShowSources(isWhole ? message.CitedSources : []);
        NoSourcesText.Text = message.Sources.Count == 0 ? "Nothing in your materials matched this question." : "This answer didn't use your materials.";
        NoSourcesText.Visibility = Shown(isWhole && hasMaterials && !message.IsAboutScreen && !message.IsSum && message.CitedSources.Count == 0);
        // A sum or an earlier answer: no AI was asked.
        HereText.Text = message.HereLine ?? "";
        HereText.Visibility = Shown(isWhole && message.HereLine is not null);

        // After a failure only "Again" makes sense.
        ActionsPart.Visibility = Shown(isWhole || mayAskAgain);
        CopyButton.Visibility = Shown(isWhole);
        AgainButton.Visibility = Shown(mayAskAgain);
        AgainButton.Content = message.WrittenAt is null ? "Again" : "Ask again";
        ToolTipService.SetToolTip(AgainButton, message.WrittenAt is null ? null : "Get a new answer. It uses one of today's questions.");
        var isSaved = message.SavedNotePath is not null;
        SaveButton.Visibility = Shown(isWhole && !isSaved && mayWrite);
        SavedPart.Visibility = Shown(isWhole && isSaved);
        SaveHint.Text = "To save answers as notes, choose Write in Settings, under Study mode.";
        SaveHint.Visibility = Shown(isWhole && !isSaved && !mayWrite);
        CostText.Text = message.LocalModel is not null ? "On a Mac, free" : message.HereLine is not null ? "Free" : message.CostRupees is { } rupees ? StudyCost.Label(rupees) : "";
        CostText.Visibility = Shown(isWhole && CostText.Text.Length > 0);
    }

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    private void ShowSources(IReadOnlyList<StudySource> sources)
    {
        SourcesPart.Visibility = Shown(sources.Count > 0);
        SourcesList.Children.Clear();
        foreach (var source in sources)
        {
            var words = new Grid { ColumnSpacing = 10 };
            words.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            words.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            words.Children.Add(new TextBlock { Text = source.Number.ToString(System.Globalization.CultureInfo.InvariantCulture), Style = (Style)Resources["SourceNumberStyle"] });
            var place = new TextBlock { Text = source.PlaceLabel, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(place, 1);
            words.Children.Add(place);
            var row = new Button { Content = words, Style = (Style)Application.Current.Resources["ThambiRowButtonStyle"] };
            AutomationProperties.SetName(row, $"Source {source.Number}, {source.PlaceLabel}");
            if (source.Text.Length > 0) ToolTipService.SetToolTip(row, ReadableText.Prefix(source.Text, 400));
            row.Click += (_, _) => OpenPlace(source);
            SourcesList.Children.Add(row);
        }
    }

    private static void OpenPlace(StudySource source)
    {
        var material = App.Host.Library.Materials.FirstOrDefault(m => m.Id == source.MaterialId);
        if (material is null) App.Main.ShowNotice($"{source.MaterialTitle} isn't in your library any more.");
        else if (material.Kind == MaterialKind.Note) App.Main.Open("notes", new OpenNote(material.SourcePath));
        else App.Main.Open("source", new OpenSource(source.MaterialId, source.Page, source.Text));
    }

    private void OnLinkClicked(object? sender, string address)
    {
        if (!App.Host.OpenWebPage(address)) App.Main.ShowNotice("Thambi only opens web pages that start with https.");
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        // Formulas and marks as a reader would write them, for any other app.
        var isCopied = ClipboardCopy.Copy(NotesMarkdown.PlainText(StudyMath.Readable(_message.Text)));
        CopyButton.Content = isCopied ? "Copied" : "Copy";
        if (isCopied) Announcement.Say(CopyButton, "Copied");
        else App.Main.ShowNotice("Another program is using the clipboard. Try again in a moment.");
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        SaveButton.IsEnabled = false;
        var isSaved = await App.Host.Chat.SaveAsNoteAsync(_message.Id);
        SaveButton.IsEnabled = true;
        if (isSaved) Announcement.Say(CopyButton, "Saved to My notes");
        else App.Main.ShowNotice("The note couldn't be saved. Check there is free space, then try again.");
    }

    private void OnOpenNote(object sender, RoutedEventArgs e)
    {
        if (_message.SavedNotePath is { } path) App.Main.Open("notes", new OpenNote(path));
    }

    private void OnGoOn(object sender, RoutedEventArgs e) => _ = App.Host.Chat.GoOnAsync(_message.Id);

    private void OnAgain(object sender, RoutedEventArgs e) => _ = App.Host.Chat.AskAgainAsync(_message.Id);
}
