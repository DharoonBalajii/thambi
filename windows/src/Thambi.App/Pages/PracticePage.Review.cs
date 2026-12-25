using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Thambi.App.Controls;
using Thambi.Core.Practice;
using Thambi.Core.Study;
using VirtualKey = Windows.System.VirtualKey;

namespace Thambi.App.Pages;

/// <summary>Reviewing flashcards: Space shows the answer, 1 to 4 say how well it was remembered. Free.</summary>
public sealed partial class PracticePage
{
    private static Guid? _cardId;
    private static bool _showsAnswer;
    /// <summary>How many since "Start review".</summary>
    private static int _reviewed;

    private readonly List<(StudyRating Rating, Button Button, TextBlock Interval)> _ratings = [];
    /// <summary>The card and side that got the keyboard last, so that a refresh does not take it away from elsewhere.</summary>
    private (Guid?, bool)? _keyboardOnCard;
    private bool _isRating;

    private void MakeRatingButtons()
    {
        foreach (var rating in Enum.GetValues<StudyRating>())
        {
            var interval = new TextBlock { Style = (Style)Resources["PracticeCountStyle"], HorizontalAlignment = HorizontalAlignment.Center };
            var words = new StackPanel { Spacing = 2 };
            words.Children.Add(new TextBlock { Text = rating.Title(), TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center });
            words.Children.Add(interval);
            var button = new Button { Content = words, HorizontalAlignment = HorizontalAlignment.Stretch };
            button.Click += (_, _) => Rate(rating);
            Grid.SetColumn(button, _ratings.Count);
            RatingPart.Children.Add(button);
            _ratings.Add((rating, button, interval));
        }
    }

    private void ShowReview()
    {
        var now = DateTimeOffset.Now;
        var due = Host.Practice.DueCards(_subject, now);
        var card = due.FirstOrDefault(known => known.Id == _cardId) ?? due.FirstOrDefault();
        if (card?.Id != _cardId) (_cardId, _showsAnswer) = (card?.Id, false);

        CardPart.Visibility = Shown(card is not null);
        ReviewDonePart.Visibility = Shown(card is null);
        if (card is null)
        {
            ReviewDoneText.Text = PracticeText.Reviewed(_reviewed);
            TakeKeyboard(ReviewDoneButton, ReviewDoneText.Text);
            return;
        }

        LeftText.Text = $"{due.Count} left";
        FrontText.Text = StudyMath.WithInlineFormulas(card.Front);
        BackText.Text = StudyMath.WithInlineFormulas(card.Back);
        CardSourceText.Text = card.SourceLabel ?? card.Subject;
        CardSourceButton.Visibility = Shown(Material(card.MaterialId) is not null);
        BackPart.Visibility = RatingPart.Visibility = Shown(_showsAnswer);
        ShowAnswerButton.Visibility = Shown(!_showsAnswer);
        ReviewHint.Text = _showsAnswer ? "How well did you remember? Keys 1 to 4." : "Answer in your head first, then press Space.";
        foreach (var (rating, button, interval) in _ratings)
        {
            interval.Text = Fsrs.Label(card, rating, now);
            AutomationProperties.SetName(button, $"{rating.Title()}, comes back in {interval.Text}, key {(int)rating}");
        }
        // Not on a rating: Space pressed twice would choose it.
        if (_showsAnswer) TakeKeyboard(ReviewPart, BackText.Text);
        else TakeKeyboard(ShowAnswerButton, FrontText.Text);
    }

    private void TakeKeyboard(Control control, string said)
    {
        if (_keyboardOnCard == (_cardId, _showsAnswer)) return;
        _keyboardOnCard = (_cardId, _showsAnswer);
        MoveKeyboardTo(control);
        Announcement.Say(control, said);
    }

    private void OnShowAnswer(object sender, RoutedEventArgs e) => ShowAnswer();

    private void ShowAnswer()
    {
        _showsAnswer = true;
        ShowReview();
    }

    private async void Rate(StudyRating rating)
    {
        if (_isRating || !_showsAnswer || _cardId is not { } id) return;
        _isRating = true;
        // Before it is kept: "Done" may be on the page as soon as it is.
        _reviewed++;
        // All cards are written with every answer.
        try { await Task.Run(() => Host.Practice.Review(id, rating, DateTimeOffset.Now)); }
        catch (Exception error) { Host.Log.Warn($"A review could not be kept: {error.GetType().Name}"); }
        finally { _isRating = false; }
        // The next card may be there already.
        if (_cardId == id) _showsAnswer = false;
        Refresh();
    }

    private void OnReviewKey(object sender, KeyRoutedEventArgs e)
    {
        // A key that is held down must not answer card after card.
        if (_cardId is null || e.KeyStatus.WasKeyDown || IsDown(VirtualKey.Control) || IsDown(VirtualKey.Menu)) return;
        if (e.Key == VirtualKey.Space)
        {
            // With the answer there, Space presses the button that has the keyboard, or does nothing.
            if (_showsAnswer) e.Handled = e.OriginalSource is not Button;
            else if (e.OriginalSource is not Button other || ReferenceEquals(other, ShowAnswerButton))
            {
                e.Handled = true;
                ShowAnswer();
            }
            return;
        }
        var number = e.Key switch
        {
            VirtualKey.Number1 or VirtualKey.NumberPad1 => 1,
            VirtualKey.Number2 or VirtualKey.NumberPad2 => 2,
            VirtualKey.Number3 or VirtualKey.NumberPad3 => 3,
            VirtualKey.Number4 or VirtualKey.NumberPad4 => 4,
            _ => 0,
        };
        if (number == 0 || !_showsAnswer) return;
        e.Handled = true;
        Rate((StudyRating)number);
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void OnOpenCardSource(object sender, RoutedEventArgs e)
    {
        if (Host.Practice.Cards().FirstOrDefault(known => known.Id == _cardId) is { MaterialId: { } material } card) OpenPlace(material, card.Page);
    }
}
