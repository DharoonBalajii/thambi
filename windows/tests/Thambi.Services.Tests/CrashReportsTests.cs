using Sentry;
using Sentry.Protocol;
using Thambi.Services.Diagnostics;

namespace Thambi.Services.Tests;

/// <summary>What leaves the PC in a crash report. No Sentry address, nothing is sent.</summary>
public class CrashReportsTests
{
    [Fact]
    public void AReport_KeepsTheErrorsShape_AndNothingPersonal()
    {
        var report = new SentryEvent(new InvalidOperationException("the answer was: photosynthesis needs sunlight"))
        {
            User = new SentryUser { Username = "asha", Email = "asha@college.edu", IpAddress = "203.0.113.9" },
            ServerName = "ASHA-LAPTOP",
            Message = "asked about a slide",
        };
        report.SentryExceptions = [new SentryException
        {
            Type = "System.InvalidOperationException",
            Value = "the answer was: photosynthesis needs sunlight",
            Stacktrace = new SentryStackTrace { Frames = [new SentryStackFrame { Function = "Ask", AbsolutePath = @"C:\Users\Asha\src\Thambi\Ask.cs", FileName = @"C:\Users\Asha\src\Thambi\Ask.cs" }] },
        }];
        report.SentryExceptions.First().Mechanism = new Mechanism { Type = "AppDomain.UnhandledException", Description = "osmosis", HelpLink = "https://example.com/asha" };
        report.SentryExceptions.First().Mechanism!.Data["note"] = "what is osmosis";
        report.SentryThreads = [new SentryThread { Name = "Asha's question" }];
        report.Contexts.Device.Name = "ASHA-LAPTOP";
        report.Contexts["question"] = "what is osmosis";
        report.SetExtra("answer", "osmosis");
        report.SetTag("question", "what is osmosis");

        var sent = CrashReports.Scrub(report);

        var exception = Assert.Single(sent.SentryExceptions!);
        Assert.Equal("System.InvalidOperationException", exception.Type);
        Assert.Null(exception.Value);
        var frame = Assert.Single(exception.Stacktrace!.Frames);
        Assert.Equal("Ask", frame.Function);
        Assert.Equal(@"C:\Users\~\src\Thambi\Ask.cs", frame.AbsolutePath);
        Assert.Null(sent.User.Username);
        Assert.Null(sent.User.Email);
        Assert.Null(sent.User.IpAddress);
        Assert.Null(sent.ServerName);
        Assert.Null(sent.Message);
        Assert.Null(sent.Contexts.Device.Name);
        Assert.Empty(sent.Tags);
        Assert.Null(exception.Mechanism!.Description);
        Assert.Null(exception.Mechanism.HelpLink);
        Assert.Empty(exception.Mechanism.Data);
        Assert.Null(Assert.Single(sent.SentryThreads!).Name);
        Assert.False(sent.Contexts.ContainsKey("question"));
        Assert.All(sent.Extra.Values, value => Assert.Null(value));
    }

    [Fact]
    public void WithoutAnAddress_NothingStarts()
    {
        CrashReports.Configure(null, "thambi-windows@test");
        CrashReports.SetEnabled(true);
        Assert.False(CrashReports.IsRunning);
        CrashReports.Configure("https://example.com/not-a-dsn", "thambi-windows@test");
        CrashReports.SetEnabled(true);
        Assert.False(CrashReports.IsRunning);
    }

    [Fact]
    public void TheOptions_SendNothingExtra()
    {
        var options = new SentryOptions();
        CrashReports.Apply(options, "https://0123456789abcdef@o1.ingest.example.io/1", "thambi-windows@test");
        Assert.False(options.SendDefaultPii);
        Assert.False(options.IsEnvironmentUser);
        Assert.Equal(0, options.MaxBreadcrumbs);
        Assert.False(options.AutoSessionTracking);
        Assert.Equal(0, options.TracesSampleRate);
        Assert.Null(options.CacheDirectoryPath);
    }
}
