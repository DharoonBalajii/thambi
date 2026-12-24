using System.Reflection;
using Microsoft.UI.Xaml;
using Thambi.Core.Privacy;
using Thambi.Platform.Windows.Hosting;
using Thambi.Services.Diagnostics;

namespace Thambi.App;

/// <summary>
/// Starts Thambi: one copy only, the services (ThambiHost), then the study window. Closing the
/// window keeps Thambi running in the notification area; "Quit Thambi" in the tray menu ends it.
/// </summary>
public partial class App : Application
{
    private const string InstanceMutexName = "Local\\Thambi.StudyBuddy.Instance";
    private const string ShowEventName = "Local\\Thambi.StudyBuddy.Show";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private MainWindow? _window;
    private DrawingWindow? _drawings;
    private ControlCardWindow? _controlCard;

    public static ThambiHost Host { get; private set; } = null!;

    /// <summary>The study window. It sets itself before it makes its first page.</summary>
    public static MainWindow Main { get; internal set; } = null!;

    public App()
    {
        InitializeComponent();
        CrashReports.Configure(CrashReportAddress(), "thambi-windows@" + (typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev"));
        UnhandledException += (_, e) =>
        {
            // Type names only: exception messages can carry text from the screen or the answer.
            Host?.Log.Warn($"Unhandled UI exception: {e.Exception.GetType().Name}");
            CrashReports.CaptureCrash(e.Exception);
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // A second launch just shows the first copy's window.
        _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out var isFirst);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        if (!isFirst)
        {
            _showEvent.Set();
            Exit();
            return;
        }

#if THAMBI_UNPACKAGED
        // Development: a .env next to where `dotnet run` started is imported into Credential Manager, then deleted.
        Host = new ThambiHost(developmentFolder: Environment.CurrentDirectory);
#else
        Host = new ThambiHost();
#endif
        CrashReports.Sending = () => Host.Door.Used(NetworkDoor.Purpose.CrashReports);
        CrashReports.SetEnabled(Host.Door.IsOpen(NetworkDoor.Purpose.CrashReports));
        _window = new MainWindow(Host);
        _drawings = new DrawingWindow(Host.Drawings);
        _controlCard = new ControlCardWindow(Host.Control);
        var dispatcher = _window.DispatcherQueue;

        Host.OpenRequested += typed => dispatcher.TryEnqueue(() => _window.ShowAndFocus(typed));
        Host.QuitRequested += () => dispatcher.TryEnqueue(Quit);
        Host.NotesReady += notes => dispatcher.TryEnqueue(() => _window.ShowNotes(notes));
        Host.QuestionHeard += text => dispatcher.TryEnqueue(() => _window.ShowHeardQuestion(text));
        Host.Notice += text => dispatcher.TryEnqueue(() => _window.ShowNotice(text));

        var showEvent = _showEvent;
        ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) => dispatcher.TryEnqueue(() => _window.ShowAndFocus(false)), null, Timeout.Infinite, executeOnlyOnce: false);

        _window.ShowAndFocus(false);
    }

    /// <summary>The Sentry address built in from sentry.env (Thambi.App.csproj); null in builds without one.
    /// Debug builds report only with THAMBI_SENTRY_IN_DEBUG=1, so development crashes stay here.</summary>
    private static string? CrashReportAddress()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("THAMBI_SENTRY_IN_DEBUG") != "1") return null;
#endif
        return typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "ThambiSentryDsn")?.Value;
    }

    private void Quit()
    {
        // Whatever fails while closing, the single-instance mutex is released and the app exits;
        // otherwise the next launch finds the mutex held and silently quits.
        try
        {
            _window?.CloseForReal();
            Host.Dispose();
        }
        finally
        {
            try { CrashReports.SetEnabled(false); } catch (Exception) { }
            try { _instanceMutex?.ReleaseMutex(); } catch (ApplicationException) { /* not owned */ }
            _instanceMutex?.Dispose();
            _showEvent?.Dispose();
            Exit();
        }
    }
}
