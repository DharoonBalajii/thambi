using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Thambi.App.Pages;
using Thambi.Core.Ai;
using Thambi.Core.Library;
using Thambi.Core.Practice;
using Thambi.Core.Study;
using Thambi.Platform.Windows.Hosting;
using Thambi.Services.Practice;
using VirtualKey = Windows.System.VirtualKey;

namespace Thambi.App.Controls;

/// <summary>
/// Explaining a topic back (TeachBackView.swift). The student types or speaks, Thambi says what was
/// right and what was missing, and asks two questions the student marks. All of it lives in the
/// <see cref="PracticeStore"/> from the first key, so leaving the page loses nothing.
/// </summary>
public sealed partial class TeachBack : UserControl
{
    /// <summary>A follow-up question on the page.</summary>
    private sealed record FollowUpPart(TextBox Box, Button Show, TextBlock Answer, WrapRow Marks, TextBlock Said);

    private readonly List<FollowUpPart> _followUps = [];
    /// <summary>Follow-ups whose answer the student asked to see.</summary>
    private readonly HashSet<int> _opened = [];
    private Guid? _session;
    private TeachBackRules.Review? _shownReview;
    /// <summary>What the boxes held when they were last filled from the store or given to it.</summary>
    private string _knownTopic = "", _knownExplanation = "";
    private bool _isListening;

    public TeachBack()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private static ThambiHost Host => App.Host;

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;
    private static Style StyleOf(string key) => (Style)Application.Current.Resources[key];
    /// <summary>A text box on Windows ends its lines with "\r".</summary>
    private static string Plain(string typed) => typed.Replace("\r\n", "\n").Replace('\r', '\n');

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Loaded can come again without an Unloaded in between.
        if (!_isListening)
        {
            Host.Practice.Changed += OnChanged;
            Host.Voice.Changed += OnVoiceChanged;
        }
        _isListening = true;
        Refresh();
        ShowVoice();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        GiveToStore();
        Host.Practice.Changed -= OnChanged;
        Host.Voice.Changed -= OnVoiceChanged;
        _isListening = false;
        StopListening();
    }

    /// <summary>For when nobody sees any more that it listens. What was said so far is kept.</summary>
    public void StopListening()
    {
        if (Host.Voice.IsListening) _ = Host.Voice.StopAsync();
    }

    // These come from any thread.
    private void OnChanged() => DispatcherQueue.TryEnqueue(Refresh);
    private void OnVoiceChanged() => DispatcherQueue.TryEnqueue(ShowVoice);

    private void Refresh()
    {
        GiveToStore();
        if (Host.Practice.TeachBack is not { } session)
        {
            _session = null;
            return;
        }
        var isNew = session.Id != _session;
        if (isNew)
        {
            _session = session.Id;
            _shownReview = null;
        }
        var isWorking = Host.Practice.IsWorking;
        ExplainPart.Visibility = Shown(session.Review is null);
        ResultPart.Visibility = Shown(session.Review is not null);
        ReviewButton.IsEnabled = !isWorking;
        ReviewButton.Content = isWorking ? "Reading it" : "Find the gaps";
        if (session.Review is { } review)
        {
            ShowReview(session, review);
            return;
        }
        Fill(session);
        LongText.Visibility = Shown(session.Explanation.Length > TeachBackRules.MaximumExplanationCharacters);
        // It may be hidden still, while the page changes to this part.
        if (isNew) DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => (session.Topic.Length == 0 ? TopicBox : ExplanationBox).Focus(FocusState.Programmatic));
    }

    // ---- Typing and speaking ----

    private void Fill(TeachBackSession session)
    {
        if (TopicBox.Text != session.Topic) TopicBox.Text = session.Topic;
        if (Plain(ExplanationBox.Text) != session.Explanation)
        {
            ExplanationBox.Text = session.Explanation;
            ExplanationBox.Select(ExplanationBox.Text.Length, 0);
        }
        (_knownTopic, _knownExplanation) = (TopicBox.Text, ExplanationBox.Text);
    }

    private void OnTyped(object sender, TextChangedEventArgs e)
    {
        GiveToStore();
        LongText.Visibility = Shown(ExplanationBox.Text.Length > TeachBackRules.MaximumExplanationCharacters);
    }

    /// <summary>Only what was typed since. The boxes can be older than the store: words that were spoken go there first.</summary>
    private void GiveToStore()
    {
        var (topic, explanation) = (TopicBox.Text, ExplanationBox.Text);
        if (topic == _knownTopic && explanation == _knownExplanation) return;
        (_knownTopic, _knownExplanation) = (topic, explanation);
        if (Host.Practice.TeachBack is { Review: null } session && session.Id == _session) Host.Practice.EditTeachBack(topic, Plain(explanation));
    }

    private void OnSpeak(object sender, RoutedEventArgs e)
    {
        if (Host.Voice.IsListening) StopListening();
        else if (!Host.Voice.IsFinishing && _session is { } session) _ = Host.Voice.StartAsync(words => DispatcherQueue.TryEnqueue(() => Heard(session, words)));
    }

    /// <summary>Goes to the store, because the student may have left the page meanwhile.</summary>
    private void Heard(Guid session, string words)
    {
        GiveToStore();
        if (Host.Practice.TeachBack is not { Review: null } current || current.Id != session) return;
        Host.Practice.EditTeachBack(current.Topic, Joined(current.Explanation, words));
        Refresh();
    }

    private static string Joined(string before, string words) => before.Length == 0 || char.IsWhiteSpace(before[^1]) ? before + words : $"{before} {words}";

    private void ShowVoice()
    {
        var voice = Host.Voice;
        SpeakButton.Content = voice.IsListening ? "Stop listening" : "Speak instead";
        SpeakButton.IsEnabled = !voice.IsFinishing;
        var text = voice.IsListening ? "Thambi is listening. Press Stop listening when you are done."
            : voice.IsFinishing ? "Writing down what you said."
            : voice.Problem ?? "";
        if (text.Length > 0 && VoiceText.Text != text) Announcement.Say(SpeakButton, text);
        VoiceText.Text = text;
        VoiceText.Visibility = Shown(text.Length > 0);
        // The words may have come through a page that was left meanwhile.
        if (!voice.IsListening && !voice.IsFinishing) Refresh();
    }

    private void OnReview(object sender, RoutedEventArgs e) => Review();

    private async void Review()
    {
        // What is still being said belongs to the explanation.
        if (Host.Voice.IsListening) await Host.Voice.StopAsync();
        GiveToStore();
        if (Host.Practice.TeachBack is { Review: null }) PracticePage.Ask("Thambi is reading your explanation.", () => Host.Practice.ReviewExplanationAsync());
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || e.KeyStatus.WasKeyDown || ExplainPart.Visibility == Visibility.Collapsed) return;
        if (!Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down)) return;
        e.Handled = true;
        Review();
    }

    // ---- What Thambi found ----

    private void ShowReview(TeachBackSession session, TeachBackRules.Review review)
    {
        if (!ReferenceEquals(review, _shownReview))
        {
            _shownReview = review;
            _opened.Clear();
            TopicText.Text = session.Topic.Trim();
            PointParts.Children.Clear();
            AddPoints("You explained", review.GotRight, Symbol.Accept, isRight: true);
            AddPoints("You left out", review.Missing, Symbol.Add);
            AddPoints("Not correct", review.Wrong, Symbol.Cancel);
            var source = session.Sources.FirstOrDefault();
            SourcePart.Visibility = Shown(source is not null);
            SourceText.Text = source is null ? "" : "Compared with " + string.Join("; ", session.Sources.Select(known => known.PlaceLabel).Distinct());
            SourceButton.Visibility = Shown(source is not null && Host.Library.Materials.Any(material => material.Id == source.MaterialId));
            _followUps.Clear();
            FollowUpParts.Children.Clear();
            for (var index = 0; index < review.FollowUps.Count; index++) AddFollowUp(index, review.FollowUps[index], session.FollowUpAnswers.GetValueOrDefault(index, ""));
            CostText.Text = StudyCost.Label(session.CostRupees);
            // The whole page takes the keyboard, so that the arrow keys read it from the top.
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                Scroller.ChangeView(null, 0, null);
                Scroller.Focus(FocusState.Programmatic);
                Announcement.Say(Scroller, $"You explained {review.GotRight.Count}, you left out {review.Missing.Count}, not correct {review.Wrong.Count}.");
            });
        }
        for (var index = 0; index < _followUps.Count; index++) ShowFollowUp(index);
    }

    private void AddPoints(string title, IReadOnlyList<string> points, Symbol symbol, bool isRight = false)
    {
        if (points.Count == 0) return;
        var part = new StackPanel { Spacing = 6 };
        part.Children.Add(new TextBlock { Text = title, Style = StyleOf("BodyStrongTextBlockStyle") });
        foreach (var point in points)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var sign = new SymbolIcon(symbol) { VerticalAlignment = VerticalAlignment.Top };
            if (isRight) sign.Style = (Style)Resources["RightSignStyle"];
            // The heading says it already.
            AutomationProperties.SetAccessibilityView(sign, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            var text = new TextBlock { Text = StudyMath.WithInlineFormulas(point), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            Grid.SetColumn(text, 1);
            row.Children.Add(sign);
            row.Children.Add(text);
            part.Children.Add(row);
        }
        PointParts.Children.Add(part);
    }

    private void AddFollowUp(int index, TeachBackRules.FollowUp followUp, string written)
    {
        var question = StudyMath.WithInlineFormulas(followUp.Question);
        var box = new TextBox { Text = written, PlaceholderText = "Your answer", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 64, MaxHeight = 200 };
        AutomationProperties.SetName(box, "Your answer to: " + question);
        box.TextChanged += (_, _) => Host.Practice.SetFollowUpAnswer(index, Plain(box.Text));
        var show = new Button { Content = "Show the answer" };
        show.Click += (_, _) =>
        {
            _opened.Add(index);
            ShowFollowUp(index);
            Announcement.Say(box, followUp.Answer);
        };
        var answer = new TextBlock { Text = StudyMath.WithInlineFormulas(followUp.Answer), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var marks = new WrapRow();
        void AddMark(string text, AnswerVerdict verdict)
        {
            var button = new Button { Content = text };
            // It is written to the files of the cards and the mistakes.
            button.Click += (_, _) => _ = Task.Run(() => Host.Practice.MarkFollowUp(index, verdict));
            marks.Children.Add(button);
        }
        AddMark("I got it", AnswerVerdict.Correct);
        AddMark("Partly", AnswerVerdict.Partly);
        AddMark("I missed it", AnswerVerdict.Wrong);
        var said = new TextBlock { Style = StyleOf("ThambiHintStyle") };

        var part = new StackPanel { Spacing = 8 };
        part.Children.Add(new TextBlock { Text = question, Style = StyleOf("BodyStrongTextBlockStyle"), TextWrapping = TextWrapping.Wrap });
        part.Children.Add(box);
        part.Children.Add(show);
        part.Children.Add(answer);
        part.Children.Add(marks);
        part.Children.Add(said);
        FollowUpParts.Children.Add(part);
        _followUps.Add(new FollowUpPart(box, show, answer, marks, said));
    }

    private void ShowFollowUp(int index)
    {
        if (Host.Practice.TeachBack is not { } session) return;
        var part = _followUps[index];
        var isMarked = session.FollowUpMarks.TryGetValue(index, out var mark);
        var isOpen = isMarked || _opened.Contains(index);
        part.Box.IsReadOnly = isOpen;
        part.Show.Visibility = Shown(!isOpen);
        part.Answer.Visibility = Shown(isOpen);
        part.Marks.Visibility = Shown(isOpen && !isMarked);
        part.Said.Text = !isMarked ? "" : mark == AnswerVerdict.Correct ? "Got it" : "Added to your mistakes and flashcards";
        part.Said.Visibility = Shown(isMarked);
    }

    private void OnOpenSource(object sender, RoutedEventArgs e)
    {
        if (Host.Practice.TeachBack?.Sources.FirstOrDefault() is not { } source || Host.Library.Materials.FirstOrDefault(known => known.Id == source.MaterialId) is not { } material) return;
        if (material.Kind == MaterialKind.Note) App.Main.Open("notes", new OpenNote(material.SourcePath));
        else App.Main.Open("source", new OpenSource(material.Id, source.Page, source.Text));
    }

    private void OnAgain(object sender, RoutedEventArgs e)
    {
        if (Host.Practice.TeachBack is { } session) Host.Practice.StartTeachBack(session.Topic, session.Subject);
    }

    private void OnDone(object sender, RoutedEventArgs e) => Host.Practice.EndTeachBack();
}
