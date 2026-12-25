using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Thambi.App.Controls;
using Thambi.Core.Ai;
using Thambi.Core.Practice;
using Thambi.Core.Study;
using Thambi.Services.Practice;
using VirtualKey = Windows.System.VirtualKey;

namespace Thambi.App.Pages;

/// <summary>One question after the other, checked by Thambi for a small price or by the student for free, and the score.</summary>
public sealed partial class PracticePage
{
    /// <summary>The question whose answer is shown for the student to mark it.</summary>
    private static Guid? _marking;

    private enum Step { Answer, Mark, Result, Score }

    /// <summary>The question whose answer is in the box.</summary>
    private Guid? _inTheBox;
    private (Guid?, Step)? _keyboardOnQuestion;

    private void ShowQuiz(QuizSession quiz)
    {
        QuestionPart.Visibility = Shown(!quiz.IsFinished);
        ScorePart.Visibility = Shown(quiz.IsFinished);
        if (quiz.IsFinished)
        {
            ShowScore(quiz);
            return;
        }

        var question = quiz.Questions[quiz.CurrentIndex];
        var result = quiz.Results.GetValueOrDefault(question.Id);
        var isMarking = result is null && _marking == question.Id;
        var isWorking = Host.Practice.IsWorking;
        QuestionCountText.Text = $"Question {quiz.CurrentIndex + 1} of {quiz.Questions.Count}, {quiz.Title}";
        QuestionText.Text = StudyMath.WithInlineFormulas(question.Question);
        if (_inTheBox != question.Id)
        {
            _inTheBox = question.Id;
            AnswerBox.Text = quiz.Answers.GetValueOrDefault(question.Id, "");
            SureBox.IsChecked = quiz.Sure.Contains(question.Id);
        }
        // What is being checked must stay what is in the box.
        AnswerBox.IsReadOnly = result is not null || isMarking || isWorking;

        CheckPart.Visibility = Shown(result is null && !isMarking);
        CheckButton.IsEnabled = MarkMyselfButton.IsEnabled = SureBox.IsEnabled = !isWorking;
        CheckButton.Content = isWorking ? "Checking" : "Check my answer";

        ResultPart.Visibility = Shown(result is not null);
        if (result is not null)
        {
            VerdictText.Text = result.Verdict.Title();
            VerdictText.Style = (Style)Resources[result.Verdict == AnswerVerdict.Correct ? "PracticeRightStyle" : "PracticeOtherStyle"];
            FeedbackText.Text = StudyMath.WithInlineFormulas(result.Feedback);
            FeedbackText.Visibility = Shown(result.Feedback.Length > 0);
            AddedText.Visibility = Shown(result.AddedCard);
        }
        ExpectedPart.Visibility = Shown(result is not null || isMarking);
        ExpectedText.Text = StudyMath.WithInlineFormulas(question.Answer);
        var place = PlaceOf(quiz, question);
        ExpectedSourceText.Text = place is { } known ? $"From {known.Label}" : "";
        ExpectedSourceText.Visibility = Shown(place is not null);
        ExpectedSourceButton.Visibility = Shown(place?.MaterialId is not null);
        MarkPart.Visibility = Shown(isMarking);
        NextButton.Visibility = Shown(result is not null);
        NextButton.Content = quiz.CurrentIndex + 1 == quiz.Questions.Count ? "See my score" : "Next question";

        if (result is not null) TakeKeyboard(question.Id, Step.Result, NextButton, $"{VerdictText.Text}. {FeedbackText.Text}");
        else if (isMarking) TakeKeyboard(question.Id, Step.Mark, GotItButton, "Expected answer: " + ExpectedText.Text);
        else TakeKeyboard(question.Id, Step.Answer, AnswerBox, QuestionText.Text);
    }

    private void TakeKeyboard(Guid? question, Step step, Control control, string said)
    {
        if (_keyboardOnQuestion == (question, step)) return;
        _keyboardOnQuestion = (question, step);
        MoveKeyboardTo(control);
        Announcement.Say(control, said);
    }

    private void ShowScore(QuizSession quiz)
    {
        var (right, half, total) = quiz.Score;
        ScoreText.Text = $"{right} of {total}";
        ScoreWords.Text = PracticeText.Score(half);
        var added = PracticeText.AddedCards(quiz.Results.Values.Count(result => result.AddedCard));
        ScoreCards.Text = added ?? "";
        ScoreCards.Visibility = Shown(added is not null);
        ScoreCost.Text = quiz.CostRupees > 0 ? $"This quiz cost {StudyCost.Label(quiz.CostRupees)}" : "This quiz was free";
        var isRetry = quiz.Mistakes.Count > 0;
        AnotherQuizButton.Content = isRetry ? "Retry more mistakes, free" : "Another quiz, about ₹0.05";
        AnotherQuizButton.Visibility = Shown(!isRetry || Host.Insights.Mistakes(_subject).Count > 0);
        TakeKeyboard(null, Step.Score, ScoreDoneButton, $"{ScoreText.Text} {ScoreWords.Text}");
    }

    /// <summary>Where the question comes from. The material is null when it is not in the library any more.</summary>
    private static (string Label, Guid? MaterialId, int? Page, string Passage)? PlaceOf(QuizSession quiz, QuizQuestion question)
    {
        if (quiz.SourceOf(question) is { } source) return (source.PlaceLabel, Material(source.MaterialId)?.Id, source.Page, source.Text);
        if (quiz.Mistakes.GetValueOrDefault(question.Id) is not { SourceLabel: { } label } mistake) return null;
        var place = PracticeText.PlaceOf(label, mistake.Subject, Host.Library.Materials);
        return (label, place?.MaterialId, place?.Page, "");
    }

    private static QuizQuestion? CurrentQuestion => Host.Practice.Quiz is { IsFinished: false } quiz ? quiz.Questions[quiz.CurrentIndex] : null;

    private void OnAnswerTyped(object sender, TextChangedEventArgs e)
    {
        if (_inTheBox is { } question) Host.Practice.SetAnswer(question, Plain(AnswerBox.Text));
    }

    private void OnSure(object sender, RoutedEventArgs e)
    {
        if (_inTheBox is { } question) Host.Practice.SetSure(question, SureBox.IsChecked == true);
    }

    private void OnCheck(object sender, RoutedEventArgs e) => Check();

    private void Check()
    {
        if (CurrentQuestion is not { } question || question.Id != _inTheBox) return;
        var answer = Plain(AnswerBox.Text);
        Ask("Thambi is checking your answer.", () => Host.Practice.CheckAnswerAsync(question.Id, answer));
    }

    private void OnQuizKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || e.KeyStatus.WasKeyDown || !IsDown(VirtualKey.Control) || CheckPart.Visibility == Visibility.Collapsed || QuestionPart.Visibility == Visibility.Collapsed) return;
        e.Handled = true;
        Check();
    }

    private void OnMarkMyself(object sender, RoutedEventArgs e)
    {
        _marking = CurrentQuestion?.Id;
        Refresh();
    }

    private void OnGotIt(object sender, RoutedEventArgs e) => Mark(AnswerVerdict.Correct);
    private void OnPartly(object sender, RoutedEventArgs e) => Mark(AnswerVerdict.Partly);
    private void OnMissedIt(object sender, RoutedEventArgs e) => Mark(AnswerVerdict.Wrong);

    private void Mark(AnswerVerdict verdict)
    {
        if (CurrentQuestion is { } question && question.Id == _inTheBox) Host.Practice.MarkMyself(question.Id, verdict, Plain(AnswerBox.Text));
    }

    private void OnNextQuestion(object sender, RoutedEventArgs e) => Host.Practice.NextQuestion();

    private void OnEndQuiz(object sender, RoutedEventArgs e) => Host.Practice.EndQuiz();

    private void OnAnotherQuiz(object sender, RoutedEventArgs e)
    {
        var isRetry = Host.Practice.Quiz is { Mistakes.Count: > 0 };
        Host.Practice.EndQuiz();
        // The overview shows that Thambi is writing the questions.
        if (isRetry) RetryMistakes(Host.Insights.Mistakes(_subject));
        else AskForQuiz();
    }

    private void OnOpenQuestionSource(object sender, RoutedEventArgs e)
    {
        if (Host.Practice.Quiz is { } quiz && CurrentQuestion is { } question && PlaceOf(quiz, question) is { } place && place.MaterialId is { } material)
            OpenPlace(material, place.Page, place.Passage);
    }
}
