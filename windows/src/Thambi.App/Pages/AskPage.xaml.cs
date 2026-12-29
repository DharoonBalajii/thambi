using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Thambi.Core.Ai;
using Thambi.Core.Input;

namespace Thambi.App.Pages;

/// <summary>
/// Typed questions: about the screen (spoken back, with pointing, exactly like the shortcut) or
/// about the library (a written answer with numbered sources, the Mac's study chat).
/// </summary>
public sealed partial class AskPage : Page
{
    private CancellationTokenSource? _studyChat;

    public AskPage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        Loaded += (_, _) => RefreshShortcut();
    }

    private void RefreshShortcut()
    {
        var shortcut = App.Host.Settings.Shortcut.DisplayText();
        ShortcutHint.Text = !App.Host.IsCloudReady
            ? "Search your library offline, open the whiteboard, or sign in through Settings for AI answers."
            : $"Hold {shortcut} anywhere and ask out loud. Thambi looks at your screen, answers and points. {PushToTalkShortcut.TypeQuestionShortcutDisplayText} opens this box.";
    }

    public void FocusQuestionBox() => QuestionBox.Focus(FocusState.Programmatic);

    public void ShowBrowserAnswer(string text)
    {
        HeardPanel.Visibility = SourcesPanel.Visibility = Visibility.Collapsed;
        AnswerPanel.Visibility = Visibility.Visible;
        UsageText.Text = "";
        AnswerText.Text = text;
        AnswerPanel.StartBringIntoView();
    }

    public void ShowHeardQuestion(string text)
    {
        HeardText.Text = text;
        HeardPanel.Visibility = Visibility.Visible;
    }

    private void OnQuestionKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var control = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(global::Windows.System.VirtualKey.Control);
        if (AskScreenButton.IsEnabled && e.Key == global::Windows.System.VirtualKey.Enter && control.HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down))
        {
            e.Handled = true;
            OnAskScreen(sender, e);
        }
    }

    private async void OnAskScreen(object sender, RoutedEventArgs e)
    {
        var question = QuestionBox.Text;
        if (string.IsNullOrWhiteSpace(question)) return;
        if (!App.Host.IsCloudReady)
        {
            AnswerPanel.Visibility = Visibility.Visible;
            SourcesPanel.Visibility = Visibility.Collapsed;
            UsageText.Text = "";
            AnswerText.Text = "Sign in through Settings to use AI answers. Find offline works without an account.";
            return;
        }
        ShowHeardQuestion(question.Trim());
        StartAnswer();
        try
        {
            var outcome = await App.Host.AskTypedAsync(question);
            if (outcome is null)
            {
                AnswerText.Text = "Stopped.";
                return;
            }
            AnswerText.Text = outcome.SpokenText.Length > 0 ? outcome.SpokenText : "(Thambi pointed without speaking.)";
            UsageText.Text = Usage(outcome.Usage);
            QuestionBox.Text = "";
        }
        catch (Exception error)
        {
            AnswerText.Text = "Something went wrong. Check your key in Settings and your internet connection.";
            App.Host.Log.Warn($"Typed question failed: {error.GetType().Name}");
        }
        finally
        {
            EndAnswer();
        }
    }

    private async void OnAskNotes(object sender, RoutedEventArgs e)
    {
        var question = QuestionBox.Text;
        if (string.IsNullOrWhiteSpace(question)) return;
        if (App.Host.Library.IsEmpty)
        {
            AnswerPanel.Visibility = Visibility.Visible;
            AnswerText.Text = "Your library is empty. Add your slides, notes or PDFs in Library first.";
            return;
        }
        if (!App.Host.IsCloudReady)
        {
            AnswerPanel.Visibility = Visibility.Visible;
            SourcesPanel.Visibility = Visibility.Collapsed;
            UsageText.Text = "";
            AnswerText.Text = "Sign in through Settings to use AI answers. Find offline works without an account.";
            return;
        }
        ShowHeardQuestion(question.Trim());
        StartAnswer();
        _studyChat = new CancellationTokenSource();
        try
        {
            var outcome = await App.Host.Pipeline.StudyChatAsync(question, null, _studyChat.Token);
            AnswerText.Text = outcome.AnswerMarkdown;
            UsageText.Text = Usage(outcome.Usage);
            SourcesList.Items.Clear();
            foreach (var number in outcome.CitedNumbers)
            {
                var source = outcome.Sources.First(s => s.Number == number);
                SourcesList.Items.Add(new TextBlock { Text = $"[{number}]  {source.PlaceLabel}", TextWrapping = TextWrapping.Wrap });
            }
            SourcesPanel.Visibility = SourcesList.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            QuestionBox.Text = "";
        }
        catch (OperationCanceledException)
        {
            AnswerText.Text = "Stopped.";
        }
        catch (Exception error)
        {
            AnswerText.Text = "Something went wrong. Check your key in Settings and your internet connection.";
            App.Host.Log.Warn($"Study chat failed: {error.GetType().Name}");
        }
        finally
        {
            _studyChat?.Dispose();
            _studyChat = null;
            EndAnswer();
        }
    }

    private async void OnFindOffline(object sender, RoutedEventArgs e)
    {
        var query = QuestionBox.Text.Trim();
        if (query.Length == 0) { FocusQuestionBox(); return; }
        StartAnswer();
        using var search = new CancellationTokenSource();
        _studyChat = search;
        try
        {
            var (sources, relevant) = await App.Host.Library.FindSourcesAsync(query, null, 6, search.Token);
            search.Token.ThrowIfCancellationRequested();
            AnswerText.Text = sources.Count == 0 ? "No passages found. Try a different phrase or import material in Library."
                : relevant ? "Matching passages on this PC" : "Possible matches. Try a more specific term.";
            SourcesList.Items.Clear();
            foreach (var source in sources)
                SourcesList.Items.Add(new TextBlock { Text = $"[{source.Number}] {source.PlaceLabel}\n{source.Text}", IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap });
            SourcesPanel.Visibility = sources.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (OperationCanceledException) { AnswerText.Text = "Stopped."; }
        catch (Exception) { AnswerText.Text = "Could not read the local library."; }
        finally { _studyChat = null; EndAnswer(); }
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        _studyChat?.Cancel();
        App.Host.Pipeline.Stop();
    }

    private void StartAnswer()
    {
        AnswerPanel.Visibility = Visibility.Visible;
        SourcesPanel.Visibility = Visibility.Collapsed;
        AnswerText.Text = "";
        UsageText.Text = "";
        Thinking.IsActive = true;
        AskScreenButton.IsEnabled = false;
        AskNotesButton.IsEnabled = LocalButton.IsEnabled = QuestionBox.IsEnabled = false;
        StopButton.IsEnabled = true;
    }

    private void EndAnswer()
    {
        Thinking.IsActive = false;
        AskScreenButton.IsEnabled = true;
        AskNotesButton.IsEnabled = LocalButton.IsEnabled = QuestionBox.IsEnabled = true;
        StopButton.IsEnabled = false;
    }

    private static string Usage(TokenUsage usage) => $"{usage.InputTokens + usage.CachedInputTokens} in · {usage.OutputTokens} out · {StudyCost.Label(usage.Rupees)}";
}
