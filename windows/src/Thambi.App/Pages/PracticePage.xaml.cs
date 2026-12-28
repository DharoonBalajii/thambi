using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Thambi.Core.Ai;
using Thambi.Core.Practice;
using Thambi.Services.Practice;

namespace Thambi.App.Pages;

/// <summary>Flashcard review (free, FSRS), quizzes and making cards (one small AI call each).</summary>
public sealed partial class PracticePage : Page
{
    private const string AllSubjects = "All subjects";
    private StudyCard? _current;
    private bool _selfMarking;

    public PracticePage()
    {
        InitializeComponent();
        App.Host.Practice.Changed += OnChanged;
        Unloaded += (_, _) => App.Host.Practice.Changed -= OnChanged;
        SubjectBox.Items.Add(AllSubjects);
        foreach (var subject in App.Host.Library.Subjects.Concat(App.Host.Practice.Cards().Select(card => card.Subject)).Distinct().Order()) SubjectBox.Items.Add(subject);
        SubjectBox.SelectedIndex = 0;
        Refresh();
    }

    private string? Subject => SubjectBox.SelectedItem as string is { } s && s != AllSubjects ? s : null;

    private void OnChanged() => DispatcherQueue.TryEnqueue(Refresh);

    private void OnSubjectChanged(object sender, SelectionChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        var practice = App.Host.Practice;
        var due = practice.DueCards(Subject, DateTimeOffset.Now);
        var cards = practice.Cards(Subject);
        var total = cards.Count;
        var progress = App.Host.Progress;
        Today.Text = $"{progress.ReviewsToday} reviews today   ·   {progress.MinutesToday} focus minutes   ·   {progress.Streak.Current} day streak";
        ReviewProgress.Value = total == 0 ? 0 : 100d * (total - due.Count) / total;
        var weak = cards.Where(c => c.LapseCount > 0).GroupBy(c => c.SourceLabel ?? c.Subject)
            .OrderByDescending(g => g.Sum(c => c.LapseCount)).Take(3).Select(g => g.Key);
        WeakTopics.Text = weak.Any() ? "Revisit after missed reviews  ·  " + string.Join("  /  ", weak) : "";
        DueText.Text = total == 0 ? "No flashcards yet" : due.Count == 0 ? $"All {total} cards are done for now" : $"{due.Count} of {total} cards to review";
        if (_current is null || due.All(c => c.Id != _current.Id)) ShowCard(due.FirstOrDefault());

        WorkingRing.IsActive = practice.IsWorking;
        QuizButton.IsEnabled = CardsButton.IsEnabled = !practice.IsWorking;
        CheckButton.IsEnabled = !practice.IsWorking;
        ErrorBar.Message = practice.ErrorText ?? "";
        ErrorBar.IsOpen = practice.ErrorText is not null;
        SummaryText.Text = practice.LastMadeSummary ?? "";
        ShowQuiz(practice.Quiz);
    }

    // ---------------------------------------------------------------- review

    private void ShowCard(StudyCard? card)
    {
        TeachBack.Text = Comparison.Text = "";
        _current = card;
        CardPanel.Visibility = card is null ? Visibility.Collapsed : Visibility.Visible;
        if (card is null) return;
        FrontText.Text = card.Front;
        BackText.Text = card.Back;
        BackText.Visibility = Visibility.Collapsed;
        CardSourceText.Text = card.SourceLabel ?? card.Subject;
        RevealButton.Visibility = Visibility.Visible;
        RatingPanel.Visibility = Visibility.Collapsed;
        RatingPanel.Children.Clear();
        var now = DateTimeOffset.Now;
        foreach (var rating in Enum.GetValues<StudyRating>())
        {
            var button = new Button { Content = $"{rating.Title()}  ({Fsrs.Label(card, rating, now)})" };
            button.Click += (_, _) =>
            {
                App.Host.Practice.Review(card.Id, rating, DateTimeOffset.Now);
                _current = null;
            };
            RatingPanel.Children.Add(button);
        }
    }

    private void OnAddCard(object sender, RoutedEventArgs e)
    {
        var front = NewFront.Text.Trim();
        var back = NewBack.Text.Trim();
        if (front.Length == 0 || back.Length == 0) { CardStatus.Text = "Enter both sides of your card."; return; }
        var subject = Subject ?? "Personal";
        if (!App.Host.Practice.Add(new StudyCard { Front = front, Back = back, Subject = subject, Origin = CardOrigin.Typed }))
        {
            CardStatus.Text = "That question already exists in this subject.";
            return;
        }
        if (!SubjectBox.Items.Contains(subject)) SubjectBox.Items.Add(subject);
        NewFront.Text = NewBack.Text = "";
        CardStatus.Text = $"Added to {subject}.";
    }

    private void OnReveal(object sender, RoutedEventArgs e)
    {
        BackText.Visibility = Visibility.Visible;
        if (!string.IsNullOrWhiteSpace(TeachBack.Text))
            Comparison.Text = Coaching.Compare(TeachBack.Text, BackText.Text);
        RevealButton.Visibility = Visibility.Collapsed;
        RatingPanel.Visibility = Visibility.Visible;
    }

    // ---------------------------------------------------------------- quiz

    private async void OnStartQuiz(object sender, RoutedEventArgs e) => await App.Host.Practice.StartQuizAsync(Subject);

    private async void OnMakeCards(object sender, RoutedEventArgs e) => await App.Host.Practice.MakeCardsAsync(Subject);

    private QuizQuestion? CurrentQuestion => App.Host.Practice.Quiz is { IsFinished: false } quiz ? quiz.Questions[quiz.CurrentIndex] : null;

    private void ShowQuiz(QuizSession? quiz)
    {
        QuizPanel.Visibility = quiz is null ? Visibility.Collapsed : Visibility.Visible;
        if (quiz is null) return;
        if (quiz.IsFinished)
        {
            var (right, half, count) = quiz.Score;
            QuizProgressText.Text = $"Done. {right} right and {half} partly right out of {count}. Cost {StudyCost.Label(quiz.CostRupees)}. Missed questions are now flashcards.";
            QuestionText.Text = "";
            AnswerBox.Visibility = CheckPanel.Visibility = ResultPanel.Visibility = SelfMarkPanel.Visibility = NextButton.Visibility = Visibility.Collapsed;
            return;
        }
        var question = quiz.Questions[quiz.CurrentIndex];
        QuizProgressText.Text = $"{quiz.Title}: question {quiz.CurrentIndex + 1} of {quiz.Questions.Count}";
        QuestionText.Text = question.Question;
        AnswerBox.Visibility = Visibility.Visible;
        var result = quiz.Results.GetValueOrDefault(question.Id);
        CheckPanel.Visibility = result is null && !_selfMarking ? Visibility.Visible : Visibility.Collapsed;
        SelfMarkPanel.Visibility = result is null && _selfMarking ? Visibility.Visible : Visibility.Collapsed;
        ResultPanel.Visibility = result is not null || _selfMarking ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Visibility = result is null ? Visibility.Collapsed : Visibility.Visible;
        VerdictText.Text = result?.Verdict.Title() ?? "";
        FeedbackText.Text = result?.Feedback ?? "";
        ExpectedText.Text = $"Expected: {question.Answer}";
        QuestionSourceText.Text = quiz.SourceOf(question)?.PlaceLabel ?? "";
        if (result is { AddedCard: true }) FeedbackText.Text += (FeedbackText.Text.Length > 0 ? " " : "") + "Added to your flashcards.";
    }

    private async void OnCheck(object sender, RoutedEventArgs e)
    {
        if (CurrentQuestion is { } question) await App.Host.Practice.CheckAnswerAsync(question.Id, AnswerBox.Text);
    }

    private void OnShowExpected(object sender, RoutedEventArgs e)
    {
        _selfMarking = true;
        ShowQuiz(App.Host.Practice.Quiz);
    }

    private void Mark(AnswerVerdict verdict)
    {
        if (CurrentQuestion is not { } question) return;
        _selfMarking = false;
        App.Host.Practice.MarkMyself(question.Id, verdict);
    }

    private void OnMarkCorrect(object sender, RoutedEventArgs e) => Mark(AnswerVerdict.Correct);
    private void OnMarkPartly(object sender, RoutedEventArgs e) => Mark(AnswerVerdict.Partly);
    private void OnMarkWrong(object sender, RoutedEventArgs e) => Mark(AnswerVerdict.Wrong);

    private void OnNext(object sender, RoutedEventArgs e)
    {
        AnswerBox.Text = "";
        _selfMarking = false;
        App.Host.Practice.NextQuestion();
    }

    private void OnEndQuiz(object sender, RoutedEventArgs e)
    {
        AnswerBox.Text = "";
        _selfMarking = false;
        App.Host.Practice.EndQuiz();
    }
}
