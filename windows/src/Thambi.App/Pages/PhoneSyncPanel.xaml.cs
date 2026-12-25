using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Thambi.App.Controls;
using Thambi.Core.Cloud;
using Thambi.Core.Privacy;
using Thambi.Core.Sync;
using Thambi.Services.Cloud;

namespace Thambi.App.Pages;

/// <summary>
/// "Send to my phone" in Connect phone (SendToPhoneView.swift on the Mac): the main switch, one switch for
/// each kind, how the last run went, how much space is used, and the two ways to delete. It only shows and
/// asks: PhoneSync.cs does the work, and every sentence is in PhoneSyncRules.cs.
/// </summary>
public sealed partial class PhoneSyncPanel : UserControl
{
    /// <summary>
    /// Something the student is asked before it is done. "Other" is a second way to say yes. With
    /// <paramref name="NeedsWord"/> the yes button waits until the word is typed.
    /// </summary>
    private sealed record Question(string Title, IReadOnlyList<string> Lines, string No, string Yes, Action OnYes,
        string? Other = null, Action? OnOther = null, bool NeedsWord = false);

    private readonly Dictionary<SyncGroup, (ToggleSwitch Switch, TextBlock Detail)> _kinds = [];
    /// <summary>"5 minutes ago" goes on counting while the panel is open.</summary>
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(30) };
    private Question? _question;
    /// <summary>What was pressed before the question came. The keyboard goes back there.</summary>
    private Control? _askedFrom;
    private PhoneSyncProblem? _shownProblem;
    private bool _isListening, _isSigningIn, _wasShown;
    /// <summary>True while the panel itself sets the switches.</summary>
    private bool _isFilling;

    public PhoneSyncPanel()
    {
        InitializeComponent();
        TitleText.Text = PhoneSyncWords.Title;
        AutomationProperties.SetName(MainSwitch, PhoneSyncWords.Title);
        SyncButton.Content = PhoneSyncWords.SyncNow;
        SpaceTitle.Text = PhoneSyncWords.SpaceTitle;
        DeleteDataButton.Content = PhoneSyncWords.DeleteData;
        DeleteAccountButton.Content = PhoneSyncWords.DeleteAccount;
        WordBox.Header = PhoneSyncWords.DeleteAccountPrompt;
        foreach (var kind in PhoneSyncWords.Kinds) AddRow(kind);
        _clock.Tick += (_, _) => Refresh();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        Refresh();
    }

    private static PhoneSync Sync => App.Host.PhoneSync;
    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A question is open. Whatever is around the panel makes room for it.</summary>
    public bool IsAsking => _question is not null;

    /// <summary>What the panel shows has changed, or a question was opened or answered. Raised on the window's thread.</summary>
    public event Action? Refreshed;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Loaded can come again without an Unloaded in between.
        if (!_isListening) Sync.Changed += OnChanged;
        _isListening = true;
        _clock.Start();
        Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Sync.Changed -= OnChanged;
        _isListening = false;
        _clock.Stop();
        // Nobody waits here any more for the browser.
        if (_isSigningIn) App.Host.CancelSignIn();
    }

    // Raised on whichever thread made the change.
    private void OnChanged() => DispatcherQueue.TryEnqueue(Refresh);

    // ---- What it shows ----

    private void AddRow(SyncGroup kind)
    {
        var title = PhoneSyncWords.TitleOf(kind);
        var detail = new TextBlock { Style = (Style)Application.Current.Resources["ThambiHintStyle"] };
        var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
        words.Children.Add(detail);
        var isSent = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(isSent, title);
        isSent.Toggled += (_, _) => OnKindToggled(kind, isSent);

        var row = new Grid { ColumnSpacing = 16 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(isSent, 1);
        row.Children.Add(words);
        row.Children.Add(isSent);
        KindRows.Children.Add(row);
        _kinds[kind] = (isSent, detail);
    }

    private void Refresh()
    {
        var status = Sync.Status;
        var isSignedIn = App.Host.IsCloudReady;

        _isFilling = true;
        MainSwitch.IsOn = status.IsOn;
        foreach (var (kind, row) in _kinds)
        {
            row.Switch.IsOn = status.Kinds.Contains(kind);
            row.Switch.IsEnabled = !status.IsDeleting;
            row.Detail.Text = status.Leaving.Contains(kind) ? PhoneSyncWords.Leaving : PhoneSyncWords.DetailOf(kind);
        }
        _isFilling = false;

        SwitchPart.Visibility = Shown(isSignedIn || status.IsOn);
        MainSwitch.IsEnabled = !status.IsDeleting;
        OffText.Text = status.HasSent ? PhoneSyncWords.OffAgain : PhoneSyncWords.OffBefore;
        OffText.Visibility = Shown(!status.IsOn);
        OnPart.Visibility = Shown(status.IsOn);
        LastText.Text = status.IsRunning ? PhoneSyncWords.Syncing : PhoneSyncWords.LastSynced(status.LastDone, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        SyncButton.IsEnabled = !status.IsRunning && !status.IsDeleting;
        SpacePart.Visibility = Shown(status.Space is not null);
        if (status.Space is { } space) SpaceText.Text = PhoneSyncWords.Space(space.Used, space.Limit);

        NotSentLines.Children.Clear();
        foreach (var line in PhoneSyncWords.NotSent(status.NotSent)) NotSentLines.Children.Add(Paragraph(line));
        if (status.HasUnreadableScan) NotSentLines.Children.Add(Paragraph(PhoneSyncWords.ScanUnreadable));

        ShowProblem(status.Problem, isSignedIn);

        DeletePart.Visibility = Shown(isSignedIn);
        DeleteDataButton.IsEnabled = DeleteAccountButton.IsEnabled = !status.IsDeleting;
        DeletingRing.IsActive = status.IsDeleting;
        DeletingRing.Visibility = Shown(status.IsDeleting);
        Refreshed?.Invoke();
    }

    private void ShowProblem(PhoneSyncProblem? problem, bool isSignedIn)
    {
        var text = problem is { } known ? PhoneSyncWords.TextOf(known) : "";
        var isQuiet = problem is PhoneSyncProblem.Offline or PhoneSyncProblem.Busy;
        LaterText.Text = isQuiet ? text : "";
        LaterText.Visibility = Shown(isQuiet);
        ProblemText.Text = isQuiet ? "" : text;
        ProblemText.Visibility = Shown(problem is not null && !isQuiet);
        SignInButton.Visibility = Shown(problem == PhoneSyncProblem.SignInAgain && isSignedIn);
        SignInButton.IsEnabled = !_isSigningIn;
        // What was there when the panel opened is read with the panel.
        if (_wasShown && problem is not null && problem != _shownProblem) Announcement.Say(isQuiet ? LaterText : ProblemText, text);
        _shownProblem = problem;
        _wasShown = true;
    }

    /// <summary>What came of something the student asked for. Null for nothing to say.</summary>
    private void ShowResult(string? text, bool isDone = true)
    {
        DoneText.Text = isDone ? text ?? "" : "";
        DoneText.Visibility = Shown(isDone && text is not null);
        FailedText.Text = isDone ? "" : text ?? "";
        FailedText.Visibility = Shown(!isDone && text is not null);
        if (text is not null) Announcement.Say(isDone ? DoneText : FailedText, text);
    }

    private static TextBlock Paragraph(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    // ---- Switches ----

    private void OnMainToggled(object sender, RoutedEventArgs e)
    {
        if (_isFilling) return;
        var on = MainSwitch.IsOn;
        if (!on || Sync.WasExplained)
        {
            Turn(on);
            return;
        }
        // It stays off until the student has read what is sent.
        Refresh();
        var lines = new List<string>(PhoneSyncWords.SheetPoints);
        if (App.Host.PrivateMode.IsOn) lines.Add(PhoneSyncWords.SheetEndsPrivateMode);
        // Only true for a PC that never sent anything.
        if (App.Host.Settings.Current.PhoneSyncDevice.Length == 0) lines.Add(PhoneSyncWords.SheetEnd);
        Ask(new Question(PhoneSyncWords.SheetTitle, lines, PhoneSyncWords.SheetCancel, PhoneSyncWords.SheetTurnOn, () =>
        {
            if (Sync.Explained()) Turn(true);
            else SayNotSaved();
        }), MainSwitch);
    }

    /// <summary>Through private mode, so that its switches show the same.</summary>
    private void Turn(bool on)
    {
        ShowResult(null);
        App.Host.PrivateMode.Set(PrivateMode.Item.PhoneSync, on);
        Refresh();
    }

    private void OnKindToggled(SyncGroup kind, ToggleSwitch isSent)
    {
        if (_isFilling) return;
        if (isSent.IsOn)
        {
            SetKind(kind, on: true, deleting: false);
            return;
        }
        // It stays on until the student has said what happens to what was sent.
        Refresh();
        Ask(new Question(PhoneSyncWords.StopTitle(kind), [PhoneSyncWords.StopText(kind)], PhoneSyncWords.Cancel,
            PhoneSyncWords.StopOnly, () => SetKind(kind, on: false, deleting: false),
            PhoneSyncWords.StopAndDelete, () => SetKind(kind, on: false, deleting: true)), isSent);
    }

    private void SetKind(SyncGroup kind, bool on, bool deleting)
    {
        ShowResult(null);
        if (!Sync.SetKind(kind, on, deleting)) SayNotSaved();
        Refresh();
    }

    private void SayNotSaved() => ShowResult("That couldn't be saved. Check there is free space, then try again.", isDone: false);

    private void OnSyncNow(object sender, RoutedEventArgs e)
    {
        ShowResult(null);
        Sync.Sync(PhoneSyncReason.Button);
    }

    /// <summary>The same as in Settings: the browser opens, and this waits for it.</summary>
    private async void OnSignIn(object sender, RoutedEventArgs e)
    {
        if (_isSigningIn) return;
        _isSigningIn = true;
        SignInButton.IsEnabled = false;
        ShowResult("Finish in your browser, then come back here.");
        try
        {
            switch (await App.Host.SignInAsync(null, null))
            {
                case ThambiCloud.AccountReply.Connected connected:
                    ShowResult($"Signed in as {connected.Name}.");
                    break;
                case ThambiCloud.AccountReply.NeedsInvite:
                    ShowResult("This account is new to Thambi. Sign in from Settings, where you can type your invite code.", isDone: false);
                    break;
                case ThambiCloud.AccountReply.Problem problem:
                    ShowResult(problem.Message, isDone: false);
                    break;
                default:
                    ShowResult("That sign-in ended. Sign in again.", isDone: false);
                    break;
            }
        }
        catch (OperationCanceledException) { ShowResult("Sign-in stopped."); }
        catch (Exception error)
        {
            App.Host.Log.Warn($"Signing in from Connect phone failed: {error.GetType().Name}");
            ShowResult("Something went wrong signing in. Try again.", isDone: false);
        }
        _isSigningIn = false;
        Refresh();
    }

    // ---- Deleting ----

    private void OnDeleteData(object sender, RoutedEventArgs e) =>
        Ask(new Question(PhoneSyncWords.DeleteDataTitle, [PhoneSyncWords.DeleteDataText], PhoneSyncWords.Cancel, PhoneSyncWords.DeleteData,
            () => _ = DeleteAsync(async () =>
            {
                var problem = await Sync.DeleteSyncedDataAsync();
                return (problem, PhoneSyncWords.DeleteDataDone);
            })), DeleteDataButton);

    private void OnDeleteAccount(object sender, RoutedEventArgs e) =>
        Ask(new Question(PhoneSyncWords.DeleteAccountTitle, [PhoneSyncWords.DeleteAccountGoes, PhoneSyncWords.DeleteAccountStays, PhoneSyncWords.DeleteAccountEnd],
            PhoneSyncWords.Cancel, PhoneSyncWords.DeleteAccount,
            () => _ = DeleteAsync(async () =>
            {
                var deletion = await App.Host.DeleteAccountAsync();
                return (deletion.Problem, PhoneSyncWords.DeleteAccountDone + (deletion.IsSignInKept ? " " + PhoneSyncWords.SignInKept : ""));
            }), NeedsWord: true), DeleteAccountButton);

    /// <param name="delete">Gives back what went wrong, or null, and what to say when nothing did.</param>
    private async Task DeleteAsync(Func<Task<(PhoneSyncProblem? Problem, string Done)>> delete)
    {
        ShowResult(null);
        PhoneSyncProblem? problem = PhoneSyncProblem.Busy;
        var done = "";
        try { (problem, done) = await delete(); }
        catch (Exception error) { App.Host.Log.Warn($"Deleting from Connect phone failed: {error.GetType().Name}"); }
        var text = problem is { } known ? PhoneSyncWords.DeletingFailed(known) : done;
        ShowResult(text, isDone: problem is null);
        Refresh();
        // Connect phone was closed meanwhile. The student still has to know what came of it.
        if (!IsLoaded) App.Main.ShowNotice(text);
    }

    // ---- Questions ----

    private void Ask(Question question, Control from)
    {
        _askedFrom = from;
        _question = question;
        QuestionTitle.Text = question.Title;
        QuestionLines.Children.Clear();
        foreach (var line in question.Lines) QuestionLines.Children.Add(Paragraph(line));
        WordBox.Text = "";
        WordBox.Visibility = Shown(question.NeedsWord);
        NoButton.Content = question.No;
        YesButton.Content = question.Yes;
        YesButton.IsEnabled = !question.NeedsWord;
        OtherButton.Content = question.Other ?? "";
        OtherButton.Visibility = Shown(question.Other is not null);
        ShowQuestion();
        // After the panel is laid out again: what is not on the screen yet can't have the keyboard.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_question != question) return;
            NoButton.Focus(FocusState.Programmatic);
            Announcement.Say(QuestionTitle, question.Title + " " + string.Join(" ", question.Lines));
        });
    }

    private void ShowQuestion()
    {
        MainPart.Visibility = Shown(!IsAsking);
        QuestionPart.Visibility = Shown(IsAsking);
        Refreshed?.Invoke();
    }

    /// <summary>Puts the question away, then does what was chosen.</summary>
    private void Answer(Action? chosen)
    {
        var from = _askedFrom;
        (_question, _askedFrom) = (null, null);
        ShowQuestion();
        chosen?.Invoke();
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!IsAsking && from is { IsEnabled: true }) from.Focus(FocusState.Programmatic);
        });
    }

    private void OnNo(object sender, RoutedEventArgs e) => Answer(null);

    private void OnOther(object sender, RoutedEventArgs e) => Answer(_question?.OnOther);

    private void OnYes(object sender, RoutedEventArgs e)
    {
        if (_question is not { } question || (question.NeedsWord && !PhoneSyncRules.IsConfirmed(WordBox.Text))) return;
        Answer(question.OnYes);
    }

    private void OnWordTyped(object sender, TextChangedEventArgs e) =>
        YesButton.IsEnabled = _question is not { NeedsWord: true } || PhoneSyncRules.IsConfirmed(WordBox.Text);
}
