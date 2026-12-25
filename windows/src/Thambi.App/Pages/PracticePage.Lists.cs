using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Thambi.App.Controls;
using Thambi.Core.Library;
using Thambi.Core.Practice;
using Thambi.Core.Study;
using Thambi.Services.Practice;

namespace Thambi.App.Pages;

/// <summary>The lists of the Practice page: what is due, the weak topics, all cards, and the notebook of mistakes.</summary>
public sealed partial class PracticePage
{
    private const int FirstCards = 50, MoreCards = 100, RetryAtOnce = 10, MostWeakTopics = 6;

    /// <summary>A topic with misses, as it stands on the page.</summary>
    /// <param name="Open">Its questions in the notebook.</param>
    private sealed record WeakRow(string Subject, string Topic, int Attempts, int PercentRight, int Open, Guid? MaterialId, int? Page);

    private sealed record CardRow(StudyCard Card, string Due);

    /// <summary>Everything counted and searched for the page, so that it is not done on the page's thread.</summary>
    private sealed record Found(int Due, int Streak, bool HasMaterials, IReadOnlyList<string> Subjects, IReadOnlyList<StudyAttempt> Mistakes,
        IReadOnlyList<WeakRow> Weak, IReadOnlyList<CardRow> Cards, int CardCount, int Matching);

    private IReadOnlyList<WeakRow> _weakRows = [];
    private IReadOnlyList<CardRow> _cardRows = [];
    private IReadOnlyList<StudyAttempt> _mistakes = [];
    private IReadOnlyList<StudyAttempt> _mistakeRows = [];
    private int _cardsShown = FirstCards;
    private int _mistakesShown = FirstCards;
    private bool _isLookingUp, _lookUpAgain;

    private async void LookUp()
    {
        _lookUpAgain = true;
        if (_isLookingUp) return;
        _isLookingUp = true;
        try
        {
            while (_lookUpAgain)
            {
                _lookUpAgain = false;
                var (subject, query, most) = (_subject, CardSearchBox.Text, _cardsShown);
                ShowFound(await Task.Run(() => Find(subject, query, most)));
            }
        }
        catch (Exception error) { Host.Log.Warn($"The practice page could not be filled: {error.GetType().Name}"); }
        finally { _isLookingUp = false; }
    }

    private static Found Find(string? subject, string query, int most)
    {
        var now = DateTimeOffset.Now;
        var materials = Host.Library.Materials;
        var all = Host.Practice.Cards();
        var cards = subject is null ? all : Host.Practice.Cards(subject);
        var mistakes = Host.Insights.Mistakes(subject);
        var attempts = Host.Insights.Attempts;
        var weak = Host.Insights.WeakTopics(all, subject).Take(MostWeakTopics).Select(topic =>
        {
            var place = PracticeText.SourceOf(topic, attempts, materials);
            return new WeakRow(topic.Subject, topic.Topic, topic.Attempts, topic.PercentRight,
                mistakes.Count(mistake => mistake.Subject == topic.Subject && mistake.Topic == topic.Topic), place?.MaterialId, place?.Page);
        }).ToArray();
        var matching = PracticeText.Search(cards, query);
        // A subject can have cards or mistakes and no material any more.
        var subjects = Host.Library.Subjects.Concat(all.Select(card => card.Subject)).Concat(attempts.Select(attempt => attempt.Subject)).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        return new Found(cards.Count(card => card.Due <= now), Host.Progress.Streak.Current, materials.Count > 0, subjects, mistakes, weak,
            matching.Take(most).Select(card => new CardRow(card, PracticeText.Due(card, now))).ToArray(), cards.Count, matching.Count);
    }

    private void ShowFound(Found found)
    {
        SubtitleText.Text = PracticeText.Subtitle(found.Due, _subject ?? "all subjects", found.Streak);
        ShowSubjects(found.Subjects);
        ShowActions(found);
        ShowWeak(found.Weak);
        ShowCards(found);
        ShowMistakes(found.Mistakes);
    }

    private void ShowActions(Found found)
    {
        var practice = Host.Practice;
        var isWorking = practice.IsWorking;
        GoOnQuizRow.Visibility = Shown(practice.Quiz is not null);
        if (practice.Quiz is { } quiz)
            GoOnQuizText.Text = quiz.IsFinished ? $"{quiz.Title}. Your score is ready." : $"{quiz.Title}. Question {quiz.CurrentIndex + 1} of {quiz.Questions.Count}.";
        GoOnTeachRow.Visibility = Shown(practice.TeachBack is not null);
        GoOnTeachText.Text = practice.TeachBack is { Topic: { Length: > 0 } topic } ? topic : "You have not named the topic yet.";

        ReviewTitle.Text = PracticeText.ReviewTitle(found.Due);
        ReviewButton.IsEnabled = found.Due > 0;
        QuizTitle.Text = $"Quiz me on {ScopeName}";
        CardsText.Text = $"Thambi reads {ScopeName} and writes cards for the ideas worth remembering. About ₹0.05.";
        QuizButton.IsEnabled = CardsButton.IsEnabled = found.HasMaterials && !isWorking;
        // One amber button: what is due comes first.
        MakePrimary(ReviewButton, found.Due > 0);
        MakePrimary(QuizButton, found.Due == 0);
        MistakesTitle.Text = PracticeText.MistakesTitle(found.Mistakes.Count);

        WorkingRing.IsActive = isWorking;
        WorkingRing.Visibility = Shown(isWorking);
        var text = isWorking ? _work
            : practice.LastMadeSummary
            ?? (found.HasMaterials ? "" : "Add notes or a textbook in Library first. Quizzes and cards are made from them.");
        if (WorkingText.Text != text && text.Length > 0) Announcement.Say(SubjectBox, text);
        WorkingText.Text = text;
    }

    private static void MakePrimary(Button button, bool isPrimary)
    {
        if (isPrimary) button.Style = StyleOf("ThambiPrimaryButtonStyle");
        else button.ClearValue(StyleProperty);
    }

    // ---- Weak topics ----

    private void ShowWeak(IReadOnlyList<WeakRow> rows)
    {
        WeakPart.Visibility = Shown(rows.Count > 0);
        // Made again only when they say something else, so the keyboard keeps its place.
        if (_weakRows.SequenceEqual(rows)) return;
        _weakRows = rows;
        WeakRows.Children.Clear();
        foreach (var topic in rows)
        {
            var words = new StackPanel { Spacing = 2 };
            words.Children.Add(new TextBlock { Text = topic.Topic, TextWrapping = TextWrapping.Wrap });
            words.Children.Add(new TextBlock { Text = topic.Subject, Style = StyleOf("ThambiHintStyle") });
            var buttons = new WrapRow { Margin = new Thickness(0, 6, 0, 0) };
            var quiz = SmallButton("Quiz me on this", $"Quiz me on {topic.Topic}", () => QuizOn(topic));
            ToolTipService.SetToolTip(quiz, topic.Open > 0 ? "The questions you missed, again. Free." : "Prepares a quiz. You start it.");
            buttons.Children.Add(quiz);
            buttons.Children.Add(SmallButton("Explain it back", $"Explain {topic.Topic} back", () => Host.Practice.StartTeachBack(topic.Topic, topic.Subject)));
            if (topic.MaterialId is { } material) buttons.Children.Add(SmallButton("Open the source", $"Open the source of {topic.Topic}", () => OpenPlace(material, topic.Page)));
            words.Children.Add(buttons);
            var right = new TextBlock { Text = $"{topic.PercentRight}% of {topic.Attempts}", Style = (Style)Resources["PracticeCountStyle"] };
            AutomationProperties.SetName(right, $"{topic.PercentRight} percent right of {topic.Attempts} answers");
            WeakRows.Children.Add(Row(words, right));
        }
    }

    /// <summary>First what was missed there, which is free. Without open mistakes a quiz from its material or its subject is prepared.</summary>
    private void QuizOn(WeakRow topic)
    {
        var missed = Host.Insights.Mistakes(topic.Subject).Where(mistake => mistake.Topic == topic.Topic).ToArray();
        if (missed.Length > 0) RetryMistakes(missed);
        else Show(new StartQuiz(topic.Subject, topic.MaterialId));
    }

    // ---- All cards ----

    private void OnCardSearch(object sender, TextChangedEventArgs e)
    {
        _cardsShown = FirstCards;
        _search.Stop();
        _search.Start();
    }

    private void OnTimeToSearch(DispatcherQueueTimer sender, object args) => LookUp();

    private void OnMoreCards(object sender, RoutedEventArgs e)
    {
        _cardsShown += MoreCards;
        LookUp();
    }

    private void ShowCards(Found found)
    {
        CardsPart.Visibility = Shown(found.CardCount > 0);
        CardsTitle.Text = found.CardCount == 1 ? "1 flashcard" : $"{found.CardCount} flashcards";
        NoCardsText.Visibility = Shown(found.Matching == 0);
        MoreCardsButton.Visibility = Shown(found.Matching > found.Cards.Count);
        if (_cardRows.SequenceEqual(found.Cards)) return;
        // The rows that are still right stay: after "Show more" only the new ones are made.
        var same = 0;
        while (same < _cardRows.Count && same < found.Cards.Count && _cardRows[same] == found.Cards[same]) same++;
        while (CardRows.Children.Count > same) CardRows.Children.RemoveAt(CardRows.Children.Count - 1);
        _cardRows = found.Cards;
        foreach (var row in found.Cards.Skip(same)) CardRows.Children.Add(CardLine(row.Card, row.Due));
    }

    private void OnExportForAnki(object sender, RoutedEventArgs e) => Export("Text", ".txt", CardExport.Anki);

    private void OnExportForSpreadsheet(object sender, RoutedEventArgs e) => Export("Spreadsheet", ".csv", (cards, _) => CardExport.Csv(cards));

    /// <summary>All cards of the subject, also those the search leaves out.</summary>
    private static async void Export(string kind, string ending, Func<IReadOnlyList<StudyCard>, string?, string> text)
    {
        var subject = _subject;
        var said = await SaveWindow.SaveAsync($"{subject ?? "Thambi"} cards", kind, ending,
            () => Task.FromResult(Encoding.UTF8.GetBytes(text(Host.Practice.Cards(subject), subject))));
        if (said is not null) App.Main.ShowNotice(said);
    }

    private Grid CardLine(StudyCard card, string due)
    {
        var front = StudyMath.WithInlineFormulas(card.Front);
        var words = new StackPanel { Spacing = 2 };
        words.Children.Add(new TextBlock { Text = front, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, TextWrapping = TextWrapping.Wrap });
        words.Children.Add(new TextBlock { Text = StudyMath.WithInlineFormulas(card.Back), Style = StyleOf("ThambiHintStyle"), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        words.Children.Add(new TextBlock { Text = $"{card.Subject}, {due}", Style = StyleOf("ThambiHintStyle") });

        var menu = new MenuFlyout();
        void Add(string text, Action action)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("Edit", () => Edit(card.Id));
        if (card.MaterialId is { } material) Add("Open the source", () => OpenPlace(material, card.Page));
        menu.Items.Add(new MenuFlyoutSeparator());
        Add("Delete card", () => Delete(card.Id, front));
        var more = new Button { Content = new SymbolIcon(Symbol.More), VerticalAlignment = VerticalAlignment.Center, Flyout = menu };
        AutomationProperties.SetName(more, $"More for the flashcard {front}");
        ToolTipService.SetToolTip(more, "More");
        return Row(words, more);
    }

    private async void Edit(Guid id)
    {
        // As it is now: it may have been reviewed since the row was made.
        if (Host.Practice.Cards().FirstOrDefault(known => known.Id == id) is not { } card) return;
        TextBox Box(string header, string text) => new() { Header = header, Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinWidth = 360, MinHeight = 80, MaxHeight = 200 };
        var (front, back) = (Box("Question", card.Front), Box("Answer", card.Back));
        var boxes = new StackPanel { Spacing = 12 };
        boxes.Children.Add(front);
        boxes.Children.Add(back);
        var dialog = new ContentDialog
        {
            Title = "Edit flashcard",
            Content = new ScrollViewer { Content = boxes },
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
        };
        void MaySave(object sender, TextChangedEventArgs e) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(front.Text) && !string.IsNullOrWhiteSpace(back.Text);
        front.TextChanged += MaySave;
        back.TextChanged += MaySave;
        if (await PageDialog.ShowAsync(this, dialog) != ContentDialogResult.Primary) return;
        var (question, answer) = (Plain(front.Text).Trim(), Plain(back.Text).Trim());
        Change(() => Host.Practice.Update(id, question, answer));
    }

    private async void Delete(Guid id, string front)
    {
        if (await PageDialog.ConfirmAsync(this, "Delete this flashcard?", $"\u201C{front}\u201D is deleted from this PC. It can't be brought back.", "Delete card"))
            Change(() => Host.Practice.Delete(id));
    }

    /// <summary>The store writes its whole file with every change, so not on this thread. It says itself when that fails.</summary>
    private static async void Change(Action change)
    {
        try { await Task.Run(change); }
        catch (Exception error) { Host.Log.Warn($"A change in Practice failed: {error.GetType().Name}"); }
    }

    // ---- The mistake notebook ----

    private void ShowMistakes(IReadOnlyList<StudyAttempt> mistakes)
    {
        _mistakes = mistakes;
        if (_part != Part.Mistakes) return;
        var isEmpty = mistakes.Count == 0;
        MistakesHead.Text = isEmpty ? $"No open mistakes{(_subject is null ? "" : $" in {_subject}")}." : PracticeText.MistakesTitle(mistakes.Count);
        MistakesHint.Text = isEmpty
            ? "Questions you miss in quizzes and when you explain a topic collect here, with the correct idea."
            : "Answer one correctly and it leaves the notebook. You mark yourself, so it is free.";
        RetryButton.Visibility = Shown(!isEmpty);
        RetryButton.Content = $"Retry {Math.Min(mistakes.Count, RetryAtOnce)}";
        MoreMistakesButton.Visibility = Shown(mistakes.Count > _mistakesShown);
        var rows = mistakes.Take(_mistakesShown).ToArray();
        if (_mistakeRows.SequenceEqual(rows)) return;
        _mistakeRows = rows;
        MistakeRows.Children.Clear();
        var materials = Host.Library.Materials;
        foreach (var mistake in rows) MistakeRows.Children.Add(MistakeLine(mistake, materials));
    }

    private Grid MistakeLine(StudyAttempt mistake, IReadOnlyList<StudyMaterial> materials)
    {
        var words = new StackPanel { Spacing = 6 };
        words.Children.Add(new TextBlock { Text = StudyMath.WithInlineFormulas(mistake.Question), Style = StyleOf("BodyStrongTextBlockStyle"), TextWrapping = TextWrapping.Wrap });
        if (mistake.Expected.Length > 0)
            words.Children.Add(new TextBlock { Text = StudyMath.WithInlineFormulas(mistake.Expected), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        if (mistake.StudentAnswer.Length > 0)
            words.Children.Add(new TextBlock { Text = $"You wrote: {mistake.StudentAnswer}", Style = StyleOf("ThambiHintStyle"), MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock { Text = $"{mistake.Subject}, {mistake.Topic}{(mistake.WasSure ? ". You were sure of this one." : "")}", Style = StyleOf("ThambiHintStyle") });
        var buttons = new WrapRow();
        buttons.Children.Add(SmallButton("Learned it", $"Learned it: {mistake.Question}", () => Learned(mistake.Id)));
        if (PracticeText.PlaceOf(mistake.SourceLabel, mistake.Subject, materials) is { } place)
            buttons.Children.Add(SmallButton("Open the source", $"Open the source of: {mistake.Question}", () => OpenPlace(place.MaterialId, place.Page)));
        words.Children.Add(buttons);
        return Row(words);
    }

    private void Learned(Guid id)
    {
        Change(() => Host.Insights.Resolve(id));
        // The row with the pressed button goes.
        MoveKeyboardTo(BackButton);
    }

    private void OnMoreMistakes(object sender, RoutedEventArgs e)
    {
        _mistakesShown += MoreCards;
        ShowMistakes(_mistakes);
    }

    private void OnRetryMistakes(object sender, RoutedEventArgs e) => RetryMistakes(_mistakes);

    private static void RetryMistakes(IReadOnlyList<StudyAttempt> mistakes) => Host.Practice.StartMistakeQuiz(mistakes.Take(RetryAtOnce)
        .Select(mistake => new MissedQuestion(mistake.Id, mistake.Subject, mistake.Topic, mistake.Question, mistake.Expected, mistake.SourceLabel)).ToArray());
}
