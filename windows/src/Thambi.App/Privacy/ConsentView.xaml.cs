using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Thambi.App.Controls;
using Thambi.Core.Privacy;

namespace Thambi.App.Pages;

/// <summary>
/// The agreement asked for before Thambi sends anything (ConsentSheet in ThambiPrivacy.swift): what
/// it does with the student's things in five lines, the two documents to read here, and yes or quit.
/// It is a step of the welcome, and stands alone on a PC that had Thambi before.
/// </summary>
public sealed partial class ConsentView : UserControl
{
    /// <summary>The student agreed, and that is saved.</summary>
    public event EventHandler? Agreed;
    /// <summary>A document opened or closed: what is around this view makes room.</summary>
    public event EventHandler? ReadingChanged;

    public ConsentView()
    {
        InitializeComponent();
        foreach (var point in ThambiPrivacy.ConsentPoints) Points.Children.Add(new TextBlock { Text = point, TextWrapping = TextWrapping.Wrap });
        AgreeButton.Content = ThambiPrivacy.AgreeTitle;
        QuitButton.Content = ThambiPrivacy.QuitTitle;
        AutomationProperties.SetName(QuitButton, "Quit Thambi");
        ShowState();
    }

    public bool IsReading { get; private set; }

    /// <summary>What is asked depends on whether something was agreed to before.</summary>
    public void ShowState()
    {
        var hasAgreed = App.Host.HasAgreed;
        var hasChanged = ThambiPrivacy.HasChanged(App.Host.Settings.Current.AcceptedLegalVersion);
        ChangedText.Text = ThambiPrivacy.ChangedText;
        ChangedText.Visibility = hasChanged ? Visibility.Visible : Visibility.Collapsed;
        FooterText.Text = hasAgreed ? "You have agreed to both." : ThambiPrivacy.ConsentFooter;
        AnswerPart.Visibility = hasAgreed ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>For the keyboard: on the policy, never on "Agree", so that Enter alone agrees to nothing.</summary>
    public void FocusFirst() => ReadPrivacyButton.Focus(FocusState.Programmatic);

    private void OnAgree(object sender, RoutedEventArgs e)
    {
        try { App.Host.Agree(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ProblemText.Text = "That couldn't be saved. Check there is free space on this PC, then try again.";
            ProblemText.Visibility = Visibility.Visible;
            Announcement.Say(AgreeButton, ProblemText.Text);
            return;
        }
        ProblemText.Visibility = Visibility.Collapsed;
        ShowState();
        Agreed?.Invoke(this, EventArgs.Empty);
    }

    private void OnQuit(object sender, RoutedEventArgs e) => App.QuitThambi();

    // ---- Reading a document ----

    private void OnReadPrivacy(object sender, RoutedEventArgs e) => _ = ReadAsync(LegalDocument.Privacy);

    private void OnReadTerms(object sender, RoutedEventArgs e) => _ = ReadAsync(LegalDocument.Terms);

    private async Task ReadAsync(LegalDocument document)
    {
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Legal", document.FileName());
        string text;
        try { text = await File.ReadAllTextAsync(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { text = ThambiPrivacy.MissingDocumentText; }
        DocumentText.Markdown = text;
        ShowDocument(true);
        BackButton.Focus(FocusState.Programmatic);
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        ShowDocument(false);
        FocusFirst();
    }

    private void ShowDocument(bool isShown)
    {
        IsReading = isShown;
        QuestionPart.Visibility = isShown ? Visibility.Collapsed : Visibility.Visible;
        DocumentPart.Visibility = isShown ? Visibility.Visible : Visibility.Collapsed;
        ReadingChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnLinkClicked(object? sender, string address)
    {
        // An e-mail address stays as it is written: it can be selected and copied.
        App.Host.OpenWebPage(address);
    }
}
