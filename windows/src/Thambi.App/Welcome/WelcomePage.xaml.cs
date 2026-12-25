using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Thambi.App.Controls;
using Thambi.Core;
using Thambi.Core.Audio;
using Thambi.Core.Cloud;
using Thambi.Core.Input;
using Thambi.Core.Privacy;
using Thambi.Core.Study;
using Thambi.Platform.Windows.Hosting;

namespace Thambi.App.Pages;

/// <summary>
/// The welcome (OnboardingWindow.swift), in the study window: what Thambi does, the agreement, signing
/// in, the microphone, the shortcut, a first file. Every step but the agreement can be passed over,
/// and a welcome that was left comes back to the same step (WelcomePath.cs). Handed
/// <see cref="WelcomePath.Opening.Privacy"/> it is only the agreement, and handed a step it begins there.
/// </summary>
public sealed partial class WelcomePage : Page
{
    /// <summary>The check ends by itself, so a forgotten page doesn't go on listening.</summary>
    private static readonly TimeSpan LongestCheck = TimeSpan.FromMinutes(1);

    private bool _isOnlyPrivacy;
    private WelcomeStep _step = WelcomeStep.About;
    private bool _isSigningIn;

    private IMicrophone? _microphone;
    private MicrophoneCheck _check = new();
    private DateTimeOffset _listeningSince;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(100) };

    public WelcomePage()
    {
        InitializeComponent();
        HoldTitle.Text = $"Hold {Host.Settings.Shortcut.DisplayText()} and ask";
        _clock.Tick += (_, _) => ShowLevel();
        // The first step is shown before the page is on the screen, too early for the keyboard.
        Loaded += (_, _) => FocusStep();
        Unloaded += (_, _) =>
        {
            StopListening();
            if (_isSigningIn) Host.CancelSignIn();
        };
    }

    private static ThambiHost Host => App.Host;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        var settings = Host.Settings.Current;
        _isOnlyPrivacy = e.Parameter is WelcomePath.Opening.Privacy;
        // "Show the welcome again" names the step to begin at.
        if (e.Parameter is WelcomeStep first) Show(first);
        else Show(_isOnlyPrivacy ? WelcomeStep.Privacy : WelcomePath.ComesBackTo(settings.WelcomeStep ?? WelcomeStep.About, settings.AcceptedLegalVersion));
    }

    // ---- Going from step to step ----

    private void Show(WelcomeStep step)
    {
        StopListening();
        _step = step;
        if (!_isOnlyPrivacy) Remember(step);
        PlaceText.Text = WelcomePath.Place(step);
        PlaceText.Visibility = Shown(!_isOnlyPrivacy);
        (TitleText.Text, IntroductionText.Text) = step switch
        {
            WelcomeStep.Privacy when ThambiPrivacy.HasChanged(Host.Settings.Current.AcceptedLegalVersion) => (ThambiPrivacy.ChangedTitle, ""),
            WelcomeStep.Privacy => (ThambiPrivacy.ConsentTitle, ""),
            WelcomeStep.SignIn => ("Sign in to Thambi", "Your account carries your daily questions and pictures to any computer. Your notes stay on this one."),
            WelcomeStep.Microphone => ("Can Thambi hear you?", "Press the button and say a few words. The bar moves while you talk."),
            WelcomeStep.Shortcut => ("Try the shortcut", ""),
            WelcomeStep.FirstFile => ("Add what you study", "Thambi answers from your slides, notes and PDFs, and says which page each answer is from."),
            _ => ("Meet Thambi", "A study buddy that sits next to your cursor and answers from your own notes."),
        };
        IntroductionText.Visibility = Shown(IntroductionText.Text.Length > 0);
        AboutPart.Visibility = Shown(step == WelcomeStep.About);
        ConsentPart.Visibility = Shown(step == WelcomeStep.Privacy);
        SignInPart.Visibility = Shown(step == WelcomeStep.SignIn);
        MicrophonePart.Visibility = Shown(step == WelcomeStep.Microphone);
        ShortcutPart.Visibility = Shown(step == WelcomeStep.Shortcut);
        FilePart.Visibility = Shown(step == WelcomeStep.FirstFile);
        ConsentPart.ShowState();
        if (step == WelcomeStep.SignIn) ShowAccount();
        if (step == WelcomeStep.Microphone) ShowMicrophone("", needsHelp: false);
        if (step == WelcomeStep.Shortcut) ShowShortcut();
        if (step == WelcomeStep.FirstFile) FileText.Text = Host.Sample.IsAdded ? "The sample subject is in your library." : "";
        ShowButtons();
        Scroller.ChangeView(null, 0, null, true);
        // After the layout: a control that was hidden until now can't take the keyboard yet.
        DispatcherQueue.TryEnqueue(FocusStep);
    }

    private void FocusStep()
    {
        if (_step == WelcomeStep.Privacy && !Host.HasAgreed) ConsentPart.FocusFirst();
        else NextButton.Focus(FocusState.Programmatic);
        Announcement.Say(TitleText, $"{TitleText.Text}. {IntroductionText.Text}");
    }

    private static Visibility Shown(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;

    private void ShowButtons()
    {
        var mayGoOn = WelcomePath.MayGoOn(_step, Host.Settings.Current.AcceptedLegalVersion);
        // While the agreement is asked for, or a document is read, its own buttons are the only ones.
        StepButtons.Visibility = Shown(!_isOnlyPrivacy && !ConsentPart.IsReading);
        NextButton.Visibility = Shown(mayGoOn);
        BackButton.Visibility = Shown(_step != WelcomeStep.About);
        // Nothing past the agreement can be reached before it, so neither can the end.
        SkipButton.Visibility = Shown(Host.HasAgreed && _step != WelcomeStep.FirstFile);
        var waitsForSignIn = _step == WelcomeStep.SignIn && !Host.IsCloudReady;
        NextButton.Content = _step == WelcomeStep.FirstFile ? "Done" : waitsForSignIn ? "Set up later" : "Continue";
        // One primary button on each step: signing in is it, until that is done.
        NextButton.Style = (Style)Application.Current.Resources[waitsForSignIn ? "DefaultButtonStyle" : "ThambiPrimaryButtonStyle"];
    }

    /// <summary>So that a welcome that is left comes back here. When it can't be saved it starts at the beginning again, which does no harm.</summary>
    private static void Remember(WelcomeStep step)
    {
        if (Host.Settings.Current.WelcomeStep == step) return;
        try { Host.Settings.Update(s => s with { WelcomeStep = step }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Host.Log.Warn($"The welcome could not be saved: {error.GetType().Name}"); }
    }

    private void OnNext(object sender, RoutedEventArgs e)
    {
        if (!WelcomePath.MayGoOn(_step, Host.Settings.Current.AcceptedLegalVersion)) return;
        if (_isSigningIn) Host.CancelSignIn();
        var next = WelcomePath.After(_step);
        if (next == WelcomeStep.Done) Finish();
        else Show(next);
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (_isSigningIn) Host.CancelSignIn();
        Show(WelcomePath.Before(_step));
    }

    private void OnSkip(object sender, RoutedEventArgs e) => Finish();

    private void Finish()
    {
        Remember(WelcomeStep.Done);
        App.Main.CloseWelcome();
    }

    // ---- The agreement ----

    private void OnAgreed(object? sender, EventArgs e)
    {
        if (_isOnlyPrivacy) App.Main.CloseWelcome();
        else Show(WelcomePath.After(WelcomeStep.Privacy));
    }

    private void OnReadingChanged(object? sender, EventArgs e)
    {
        ShowButtons();
        Scroller.ChangeView(null, 0, null, true);
    }

    // ---- Signing in (the same flow as in Settings) ----

    private void ShowAccount()
    {
        var name = Host.CloudAccountName;
        SignInButton.Visibility = Shown(!Host.IsCloudReady);
        if (!_isSigningIn) AccountText.Text = name is not null ? $"Signed in as {name}." : Host.IsCloudReady ? "Ready to ask." : "";
    }

    private void OnSignIn(object sender, RoutedEventArgs e) => _ = SignInAsync(null, null);

    private void OnSignInWithInvite(object sender, RoutedEventArgs e) => _ = SignInAsync(InviteBox.Text, UsernameBox.Text);

    private void OnCancelSignIn(object sender, RoutedEventArgs e) => Host.CancelSignIn();

    private async Task SignInAsync(string? invite, string? username)
    {
        if (_isSigningIn) return;
        _isSigningIn = true;
        SignInButton.IsEnabled = InviteButton.IsEnabled = false;
        CancelSignInButton.Visibility = Visibility.Visible;
        AccountText.Text = "Finish in your browser, then come back here.";
        var said = "";
        try
        {
            switch (await Host.SignInAsync(invite, username))
            {
                case ThambiCloud.AccountReply.Connected connected:
                    InvitePart.Visibility = Visibility.Collapsed;
                    InviteBox.Text = "";
                    said = connected.IsNewAccount ? $"Welcome, {connected.Name}. You can ask now." : $"Signed in as {connected.Name}.";
                    break;
                case ThambiCloud.AccountReply.NeedsInvite:
                    InvitePart.Visibility = Visibility.Visible;
                    said = "This account is new to Thambi.";
                    break;
                case ThambiCloud.AccountReply.SignInAgain:
                    said = "That sign-in ended. Sign in again.";
                    break;
                case ThambiCloud.AccountReply.Problem problem:
                    said = problem.Message;
                    break;
            }
        }
        catch (OperationCanceledException) { said = "Sign-in stopped."; }
        catch (Exception error)
        {
            Host.Log.Warn($"Signing in from the welcome failed: {error.GetType().Name}");
            said = "Something went wrong signing in. Try again.";
        }
        _isSigningIn = false;
        SignInButton.IsEnabled = InviteButton.IsEnabled = true;
        CancelSignInButton.Visibility = Visibility.Collapsed;
        ShowAccount();
        AccountText.Text = said;
        ShowButtons();
        if (_step == WelcomeStep.SignIn) Announcement.Say(TitleText, said);
    }

    // ---- The microphone ----

    private void OnListen(object sender, RoutedEventArgs e)
    {
        if (_microphone is null)
        {
            _ = ListenAsync();
            return;
        }
        StopListening();
        // "Listening" would not be true any more. That it was heard still is.
        if (!_check.HasHeard) ShowMicrophone("", needsHelp: false);
    }

    private async Task ListenAsync()
    {
        var microphone = Host.NewMicrophone();
        var check = new MicrophoneCheck();
        _microphone = microphone;
        _check = check;
        // It comes from the sound card's own thread, and the check belongs to this one.
        microphone.LevelChanged += loudness => DispatcherQueue.TryEnqueue(() => check.Hear(loudness));
        ListenButton.IsEnabled = false;
        try
        {
            // Opening it can take a moment, and it throws when there is none or Windows doesn't allow it.
            await Task.Run(microphone.Start);
        }
        catch (Exception error)
        {
            Host.Log.Warn($"The microphone check could not start: {error.GetType().Name}");
            if (_microphone == microphone)
            {
                _microphone = null;
                ShowMicrophone("Windows doesn't let Thambi use a microphone. Check that one is connected, and that \"Let desktop apps access your microphone\" is on.", needsHelp: true);
            }
            return;
        }
        finally { ListenButton.IsEnabled = true; }
        // The page went to another step meanwhile.
        if (_microphone != microphone)
        {
            microphone.Stop();
            return;
        }
        _listeningSince = DateTimeOffset.Now;
        ListenButton.Content = "Stop the check";
        LevelBar.Value = 0;
        LevelBar.Visibility = Visibility.Visible;
        ShowMicrophone("Listening. Say a few words.", needsHelp: false);
        _clock.Start();
    }

    private void ShowLevel()
    {
        LevelBar.Value = _check.Bar;
        if (DateTimeOffset.Now - _listeningSince >= LongestCheck)
        {
            StopListening();
        }
        else if (_check.HasHeard)
        {
            ShowMicrophone("Thambi hears you.", needsHelp: false);
        }
        else if (_check.NeedsHelp(DateTimeOffset.Now - _listeningSince))
        {
            ShowMicrophone("Nothing heard yet. Check that the right microphone is chosen in Windows and that it isn't muted.", needsHelp: true);
        }
    }

    private void ShowMicrophone(string text, bool needsHelp)
    {
        if (MicrophoneText.Text != text && text.Length > 0) Announcement.Say(ListenButton, text);
        MicrophoneText.Text = text;
        MicrophoneSettingsButton.Visibility = Shown(needsHelp);
    }

    /// <summary>The window is put away: the microphone check stops.</summary>
    public void Rest() => StopListening();

    private void StopListening()
    {
        _clock.Stop();
        var microphone = _microphone;
        _microphone = null;
        LevelBar.Visibility = Visibility.Collapsed;
        ListenButton.Content = "Check the microphone";
        if (microphone is null) return;
        // Stopping waits for the sound card.
        _ = Task.Run(() =>
        {
            try { microphone.Stop(); }
            catch (Exception error) { Host.Log.Warn($"The microphone check could not stop: {error.GetType().Name}"); }
        });
    }

    private void OnMicrophoneSettings(object sender, RoutedEventArgs e)
    {
        if (!Host.OpenMicrophoneSettings()) MicrophoneText.Text = "Open Windows Settings, then Privacy & security, then Microphone.";
    }

    // ---- The shortcut ----

    private void ShowShortcut()
    {
        ShortcutText.Text = Host.IsCloudReady
            ? $"Hold {Host.Settings.Shortcut.DisplayText()}, ask something about what is on your screen, and let go. It is a real question: Thambi answers out loud, and it counts as one of today's."
            : $"Once you are signed in, hold {Host.Settings.Shortcut.DisplayText()} anywhere, ask, and let go. Thambi answers out loud.";
        HeardTitle.Visibility = Shown(HeardText.Text.Length > 0);
    }

    /// <summary>What the shortcut heard, whichever step is open.</summary>
    public void ShowHeardQuestion(string text)
    {
        HeardText.Text = text;
        HeardTitle.Visibility = Visibility.Visible;
        if (_step == WelcomeStep.Shortcut) Announcement.Say(TitleText, "You said: " + text);
    }

    // ---- A first file ----

    private void OnAddFiles(object sender, RoutedEventArgs e)
    {
        Finish();
        App.Main.Open("library");
    }

    private async void OnSample(object sender, RoutedEventArgs e)
    {
        SampleButton.IsEnabled = false;
        FileText.Text = "Adding it";
        try
        {
            FileText.Text = await Host.Sample.AddAsync()
                ? $"\"{StudySample.Subject}\" is in your library. Ask it something: why does round robin need a good quantum?"
                : "The sample couldn't be added. Check there is free space, then try again.";
        }
        catch (Exception error)
        {
            Host.Log.Warn($"The sample could not be added: {error.GetType().Name}");
            FileText.Text = "The sample couldn't be added. Check there is free space, then try again.";
        }
        SampleButton.IsEnabled = true;
        Announcement.Say(SampleButton, FileText.Text);
    }
}
