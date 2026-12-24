using Sentry;
using Thambi.Core.Privacy;

namespace Thambi.Services.Diagnostics;

/// <summary>
/// Crash reports to Sentry (ThambiCrashReports.swift on the Mac). On unless the student turns off
/// "Send crash reports" in Settings, and only in builds that carry a Sentry address (from the
/// git-ignored sentry.env at build time). A report holds the error's type, where in Thambi's code
/// it happened, the app and Windows versions. Never exception messages, breadcrumbs, the user or
/// PC name, or an IP address; see <see cref="CrashReportRules"/>. No performance tracing, no
/// sessions, nothing kept on disk to send later.
/// </summary>
public static class CrashReports
{
    private static readonly object Gate = new();
    private static string? _dsn;
    private static string _release = "";
    private static IDisposable? _running;

    /// <summary>Called just before a report goes, for "Last used" on the "What leaves this PC" page.
    /// It must not throw. Sentry's own library sends the report, so the door can't see it go.</summary>
    public static Action? Sending { get; set; }

    public static bool IsRunning { get { lock (Gate) return _running is not null; } }

    /// <summary>The address and version this build reports with. A missing or odd address turns reports off.</summary>
    public static void Configure(string? dsn, string release)
    {
        lock (Gate)
        {
            _dsn = CrashReportRules.IsPlausibleDsn(dsn) ? dsn : null;
            _release = CrashReportRules.Scrub(release, 80);
        }
    }

    /// <summary>Starts or stops reporting (Settings switch). Does nothing without an address.</summary>
    public static void SetEnabled(bool enabled)
    {
        lock (Gate)
        {
            if (!enabled || _dsn is null)
            {
                _running?.Dispose();
                _running = null;
                return;
            }
            if (_running is not null) return;
            _running = SentrySdk.Init(options => Apply(options, _dsn, _release));
        }
    }

    internal static void Apply(SentryOptions options, string dsn, string release)
    {
        options.Dsn = dsn;
        options.Release = release;
        options.Environment = "production";
        options.SendDefaultPii = false;
        options.IsEnvironmentUser = false;
        options.ServerName = "";
        options.MaxBreadcrumbs = 0;
        options.AutoSessionTracking = false;
        options.TracesSampleRate = 0;
        options.AttachStacktrace = true;
        options.IsGlobalModeEnabled = true;
        options.ReportAssembliesMode = ReportAssembliesMode.None;
        options.SendClientReports = false;
        options.CaptureFailedRequests = false;
        options.Distribution = null;
        options.CacheDirectoryPath = null;
        options.Debug = false;
        options.SetBeforeBreadcrumb(_ => null);
        options.SetBeforeSend((sentryEvent, _) =>
        {
            Sending?.Invoke();
            return Scrub(sentryEvent);
        });
    }

    /// <summary>A crash the window caught: sent at once, waiting at most two seconds.</summary>
    public static void CaptureCrash(Exception error)
    {
        if (!IsRunning) return;
        try
        {
            SentrySdk.CaptureException(error);
            SentrySdk.Flush(TimeSpan.FromSeconds(2));
        }
        catch (Exception) { /* a report must never cause a second crash */ }
    }

    /// <summary>Strips everything but the error's shape from a report.</summary>
    internal static SentryEvent Scrub(SentryEvent report)
    {
        report.User = new SentryUser();
        report.Request = new SentryRequest();
        report.Message = null;
        report.ServerName = null;
        report.Distribution = null;
        report.Contexts.Device.Name = null;
        foreach (var key in report.Contexts.Keys.Where(key => key is not ("device" or "os" or "runtime" or "app" or "culture")).ToList()) report.Contexts.Remove(key);
        foreach (var key in report.Extra.Keys.ToList()) report.SetExtra(key, null);
        foreach (var exception in report.SentryExceptions ?? [])
        {
            exception.Value = null;   // messages can carry text from the screen, a question or an answer
            if (exception.Mechanism is { } mechanism)
            {
                mechanism.Description = null;
                mechanism.HelpLink = null;
                mechanism.Data.Clear();   // Exception.Data and Source land here
                mechanism.Meta.Clear();
            }
            ScrubFrames(exception.Stacktrace);
        }
        foreach (var thread in report.SentryThreads ?? [])
        {
            thread.Name = null;
            ScrubFrames(thread.Stacktrace);
        }
        foreach (var image in report.DebugImages ?? [])
        {
            if (image.CodeFile is not null) image.CodeFile = CrashReportRules.Scrub(image.CodeFile);
            if (image.DebugFile is not null) image.DebugFile = CrashReportRules.Scrub(image.DebugFile);
        }
        foreach (var key in report.Tags.Keys.ToList()) report.UnsetTag(key);
        return report;
    }

    private static void ScrubFrames(SentryStackTrace? stack)
    {
        foreach (var frame in stack?.Frames ?? [])
        {
            if (frame.FileName is not null) frame.FileName = CrashReportRules.Scrub(frame.FileName);
            if (frame.AbsolutePath is not null) frame.AbsolutePath = CrashReportRules.Scrub(frame.AbsolutePath);
            if (frame.Package is not null) frame.Package = CrashReportRules.Scrub(frame.Package);
            frame.Vars.Clear();
            frame.PreContext.Clear();
            frame.PostContext.Clear();
            frame.ContextLine = null;
        }
    }
}
