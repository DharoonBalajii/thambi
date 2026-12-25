using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Thambi.App.Controls;
using Thambi.Core.Library;
using Thambi.Core.Practice;
using Thambi.Core.Study;
using Thambi.Platform.Windows.Hosting;
using Thambi.Services.Practice;

namespace Thambi.App.Pages;

/// <summary>
/// Practice (PracticePage.swift): what is due, the weak topics and all cards, and from there a
/// review, a quiz, explaining a topic back and the notebook of mistakes. A quiz and an explanation
/// live in the <see cref="PracticeStore"/>, so leaving the page keeps them. The parts are in files of
/// their own: PracticePage.Review.cs, .Quiz.cs, .Lists.cs, and Controls/TeachBack.
/// </summary>
public sealed partial class PracticePage : Page, IShowsRequest, IMadeAgain
{
    private enum Part { Overview, Review, Quiz, TeachBack, Mistakes }

    private const string AllSubjects = "All subjects";

    // Kept until Thambi is closed: "Open the source" leads to another page and back again.
    private static Part _part;
    private static string? _subject;
    /// <summary>Questions and cards only from this material.</summary>
    private static Guid? _materialId;
    /// <summary>The quiz and the explanation this page has shown. Another one is shown by itself.</summary>
    private static QuizSession? _seenQuiz;
    private static Guid? _seenTeachBack;
    /// <summary>What Thambi is doing now, in words.</summary>
    private static string _work = "";
    private static string? _closedError;

    private readonly DispatcherQueueTimer _search;
    private IReadOnlyList<string> _subjects = [];
    /// <summary>This page sets the subject box itself, so nobody chose anything.</summary>
    private bool _isFilling;
    private int _isRefreshComing;
    /// <summary>What gets the keyboard once the page is there.</summary>
    private Control? _focusNext;

    public PracticePage()
    {
        InitializeComponent();
        _search = DispatcherQueue.CreateTimer();
        _search.Interval = TimeSpan.FromMilliseconds(250);
        _search.IsRepeating = false;
        _search.Tick += OnTimeToSearch;
        MakeRatingButtons();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>Only the overview: a card that is turned, or an answer that is spoken, is only here.</summary>
    public bool IsAsNew => _part == Part.Overview && CardSearchBox.Text.Length == 0;

    private static ThambiHost Host => App.Host;

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;
    private static Style StyleOf(string key) => (Style)Application.Current.Resources[key];

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Loaded can come again without an Unloaded in between.
        StopListening();
        Host.Practice.Changed += OnChanged;
        Host.Insights.Changed += OnChanged;
        Host.Library.Changed += OnChanged;
        Refresh();
        if (_focusNext is { } control) MoveKeyboardTo(control);
        _focusNext = null;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => StopListening();

    private void StopListening()
    {
        _search.Stop();
        Host.Practice.Changed -= OnChanged;
        Host.Insights.Changed -= OnChanged;
        Host.Library.Changed -= OnChanged;
    }

    /// <summary>Comes from any thread, and several times for one answer.</summary>
    private void OnChanged()
    {
        if (Interlocked.Exchange(ref _isRefreshComing, 1) == 1) return;
        if (!DispatcherQueue.TryEnqueue(Refresh)) Volatile.Write(ref _isRefreshComing, 0);
    }

    /// <summary>After the page was drawn again: a control that was hidden until now can't take the keyboard yet.</summary>
    private void MoveKeyboardTo(Control control)
    {
        if (IsLoaded) DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => control.Focus(FocusState.Programmatic));
        else _focusNext = control;
    }

    // ---- Which part ----

    /// <summary>From Today, the library, a note or the search. A quiz or cards are only prepared: the student presses the button that says what it costs.</summary>
    public void Show(object what)
    {
        switch (what)
        {
            case StartReview review:
                ChooseSubject(review.Subject);
                BeginReview();
                break;
            case StartQuiz quiz:
                ChooseSubject(quiz.Subject, quiz.MaterialId);
                GoTo(Part.Overview);
                MoveKeyboardTo(QuizButton);
                break;
            case StartCards cards:
                ChooseSubject(Material(cards.MaterialId)?.Subject, cards.MaterialId);
                GoTo(Part.Overview);
                MoveKeyboardTo(CardsButton);
                break;
        }
    }

    private static StudyMaterial? Material(Guid? id) => id is { } known ? Host.Library.Materials.FirstOrDefault(material => material.Id == known) : null;

    private static void ChooseSubject(string? subject, Guid? materialId = null) => (_subject, _materialId) = (subject, materialId);

    private void Refresh()
    {
        // First, so that a change from here on asks for another time.
        Volatile.Write(ref _isRefreshComing, 0);
        var (quiz, teachBack) = (Host.Practice.Quiz, Host.Practice.TeachBack);
        // A quiz that is ready now does not interrupt a review or an explanation. The overview leads to it.
        if (quiz is not null && !ReferenceEquals(quiz, _seenQuiz) && _part is not (Part.Review or Part.TeachBack)) _part = Part.Quiz;
        // An explanation is only begun by the student, here or on another page.
        if (teachBack is not null && teachBack.Id != _seenTeachBack) _part = Part.TeachBack;
        (_seenQuiz, _seenTeachBack) = (quiz, teachBack?.Id);
        if ((_part == Part.Quiz && quiz is null) || (_part == Part.TeachBack && teachBack is null))
        {
            _part = Part.Overview;
            MoveKeyboardTo(SubjectBox);
        }
        // It must not go on listening where nobody sees it.
        if (_part != Part.TeachBack) TeachBackPart.StopListening();

        // The material was removed or moved to another subject.
        if (_materialId is not null)
        {
            if (Material(_materialId) is { } material) _subject = material.Subject;
            else _materialId = null;
        }

        OverviewPart.Visibility = Shown(_part == Part.Overview);
        ReviewPart.Visibility = Shown(_part == Part.Review);
        QuizPart.Visibility = Shown(_part == Part.Quiz);
        TeachBackPart.Visibility = Shown(_part == Part.TeachBack);
        MistakesPart.Visibility = Shown(_part == Part.Mistakes);
        BackButton.Visibility = Shown(_part != Part.Overview);

        var error = Host.Practice.ErrorText;
        if (error is null) _closedError = null;
        ErrorBar.Message = error ?? "";
        ErrorBar.IsOpen = error is not null && error != _closedError;

        if (_part == Part.Review) ShowReview();
        else if (_part == Part.Quiz && quiz is not null) ShowQuiz(quiz);
        // The others are counted and searched on another thread, and so is what stands below the title.
        LookUp();
    }

    private void OnErrorRead(InfoBar sender, object args) => _closedError = Host.Practice.ErrorText;

    private void OnBack(object sender, RoutedEventArgs e)
    {
        // An unfinished quiz or explanation waits in the overview.
        if (_part == Part.Quiz && Host.Practice.Quiz is { IsFinished: true }) Host.Practice.EndQuiz();
        GoTo(Part.Overview);
        MoveKeyboardTo(SubjectBox);
    }

    private void GoTo(Part part)
    {
        _closedError = Host.Practice.ErrorText;
        // The part takes the keyboard again, also when it shows what it showed before.
        (_part, _keyboardOnCard, _keyboardOnQuestion) = (part, null, null);
        Refresh();
    }

    private void OnStartReview(object sender, RoutedEventArgs e) => BeginReview();

    private void BeginReview()
    {
        _reviewed = 0;
        GoTo(Part.Review);
    }

    private void OnGoOnQuiz(object sender, RoutedEventArgs e) => GoTo(Part.Quiz);
    private void OnGoOnTeachBack(object sender, RoutedEventArgs e) => GoTo(Part.TeachBack);

    private void OnOpenMistakes(object sender, RoutedEventArgs e)
    {
        GoTo(Part.Mistakes);
        MoveKeyboardTo(BackButton);
    }

    private void OnStartTeachBack(object sender, RoutedEventArgs e) => Host.Practice.StartTeachBack("", _subject);

    // ---- What is asked of Thambi ----

    /// <summary>The store chooses the passages first, among thousands, so not on this thread. What goes wrong is in its ErrorText.</summary>
    internal static void Ask(string words, Func<Task> request)
    {
        if (Host.Practice.IsWorking) return;
        (_work, _closedError) = (words, null);
        _ = Task.Run(request);
    }

    private void OnStartQuiz(object sender, RoutedEventArgs e) => AskForQuiz();

    private void AskForQuiz()
    {
        var (subject, material) = (_subject, _materialId);
        Ask($"Thambi is writing five questions from {ScopeName}.", () => Host.Practice.StartQuizAsync(subject, material));
    }

    private void OnMakeCards(object sender, RoutedEventArgs e)
    {
        var (subject, material) = (_subject, _materialId);
        Ask($"Thambi is making flashcards from {ScopeName}.", () => Host.Practice.MakeCardsAsync(subject, material));
    }

    // ---- The subject ----

    private static string ScopeName => Material(_materialId)?.Title ?? _subject ?? "all subjects";

    private void ShowSubjects(IReadOnlyList<string> known)
    {
        // One that was asked for from elsewhere is offered too, or the box would be empty.
        IReadOnlyList<string> subjects = _subject is { } chosen && !known.Contains(chosen) ? [.. known, chosen] : known;
        _isFilling = true;
        if (!_subjects.SequenceEqual(subjects) || SubjectBox.Items.Count == 0)
        {
            _subjects = subjects;
            SubjectBox.Items.Clear();
            SubjectBox.Items.Add(AllSubjects);
            foreach (var subject in subjects) SubjectBox.Items.Add(subject);
        }
        var index = 0;
        for (var place = 0; place < subjects.Count; place++)
            if (subjects[place] == _subject) index = place + 1;
        SubjectBox.SelectedIndex = index;
        _isFilling = false;
        MaterialPart.Visibility = Shown(_materialId is not null);
        MaterialText.Text = $"The quiz and the flashcards come only from {ScopeName}.";
    }

    private void OnSubjectChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_isFilling || SubjectBox.SelectedIndex < 0) return;
        var chosen = SubjectBox.SelectedIndex == 0 ? null : _subjects[SubjectBox.SelectedIndex - 1];
        if (chosen == _subject) return;
        ChooseSubject(chosen);
        _cardsShown = FirstCards;
        Refresh();
    }

    private void OnWholeSubject(object sender, RoutedEventArgs e)
    {
        _materialId = null;
        Refresh();
        MoveKeyboardTo(SubjectBox);
    }

    // ---- Pieces the parts share ----

    /// <summary>A note opens on the Notes page, everything else in the source page, which leads back here.</summary>
    private static void OpenPlace(Guid materialId, int? page, string passage = "")
    {
        if (Material(materialId) is not { } material) App.Main.ShowNotice("This material is not in your library any more.");
        else if (material.Kind == MaterialKind.Note) App.Main.Open("notes", new OpenNote(material.SourcePath));
        else App.Main.Open("source", new OpenSource(materialId, page, passage));
    }

    /// <summary>Words on the left, buttons or a number on the right, a thin line below.</summary>
    private Grid Row(FrameworkElement words, FrameworkElement? right = null)
    {
        var row = new Grid { Style = (Style)Resources["PracticeRowStyle"] };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(words);
        if (right is null) return row;
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        return row;
    }

    /// <param name="name">What Narrator reads: which one of the many rows it is for.</param>
    private static Button SmallButton(string text, string name, Action action)
    {
        var button = new Button { Content = text };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>A text box on Windows ends its lines with "\r".</summary>
    private static string Plain(string typed) => typed.Replace("\r\n", "\n").Replace('\r', '\n');
}
