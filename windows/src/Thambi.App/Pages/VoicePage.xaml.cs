using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Thambi.Platform.Windows.Audio;
using Thambi.Services.Speech;

namespace Thambi.App.Pages;

public sealed partial class VoicePage : Page
{
    private CancellationTokenSource? _session;
    public VoicePage() => InitializeComponent();

    protected override void OnNavigatedFrom(NavigationEventArgs e) => EndSession();
    internal void EndSession() => _session?.Cancel();
    private void OnStop(object sender, RoutedEventArgs e) => EndSession();
    private void OnStart(object sender, RoutedEventArgs e) => _ = RunAsync(false);
    private void OnCheck(object sender, RoutedEventArgs e) => _ = RunAsync(true);

    private async Task RunAsync(bool local)
    {
        if (_session != null) return;
        if (!SpeechEngine.IsAvailable) { Status.Text = "Live voice requires the x64 speech runtime."; return; }
        if (!local && !App.Host.IsCloudReady)
        {
            Status.Text = "Sign in through Settings or test the microphone locally.";
            return;
        }
        using var stop = new CancellationTokenSource();
        _session = stop;
        Start.IsEnabled = Check.IsEnabled = Mode.IsEnabled = Headset.IsEnabled = false;
        Stop.IsEnabled = true;
        var queue = DispatcherQueue;
        var neural = !local && Mode.SelectedIndex == 1;
        var headset = Headset.IsChecked == true;
        Question.Text = Answer.Text = "…";
        Status.Text = "Starting…";
        void Update(VoiceField field, string text) => queue.TryEnqueue(() =>
        {
            if (_session != stop || stop.IsCancellationRequested) return;
            if (field == VoiceField.Status) Status.Text = text;
            else if (field == VoiceField.Question) Question.Text = text;
            else Answer.Text = text;
        });
        try
        {
            await Task.Run(() => App.Host.RunVoiceAsync(neural, headset, local, Update, stop.Token));
            Status.Text = "Microphone off";
        }
        catch (OperationCanceledException) { Status.Text = "Microphone off"; }
        catch (Exception error)
        {
            App.Host.Log.Warn($"Live voice ended: {error.GetType().Name}");
            Status.Text = "Microphone off. Check your input device, model download and microphone permission.";
        }
        finally
        {
            _session = null;
            Stop.IsEnabled = false;
            Start.IsEnabled = Check.IsEnabled = Mode.IsEnabled = Headset.IsEnabled = true;
        }
    }
}
