using Thambi.Core.Privacy;

namespace Thambi.Core.Tests;

public class CrashReportTests
{
    [Fact]
    public void OnlyASentryAddress_IsAccepted()
    {
        Assert.True(CrashReportRules.IsPlausibleDsn("https://0123456789abcdef0123456789abcdef@o12345.ingest.example.io/678"));
        Assert.False(CrashReportRules.IsPlausibleDsn("http://0123456789abcdef@o1.ingest.example.io/1"));
        Assert.False(CrashReportRules.IsPlausibleDsn("https://o1.ingest.example.io/1"));
        Assert.False(CrashReportRules.IsPlausibleDsn("https://0123456789abcdef@o1.example.io/1?x=1"));
        Assert.False(CrashReportRules.IsPlausibleDsn(""));
        Assert.False(CrashReportRules.IsPlausibleDsn(null));
    }

    [Fact]
    public void NamesPathsAndKeys_AreScrubbed()
    {
        Assert.Equal(@"C:\Users\~\AppData\Local\Thambi\x.json", CrashReportRules.Scrub(@"C:\Users\Asha Rao\AppData\Local\Thambi\x.json"));
        Assert.Equal("/Users/~/thambi/windows/App.cs", CrashReportRules.Scrub("/Users/asha/thambi/windows/App.cs"));
        Assert.Equal("mail <email> now", CrashReportRules.Scrub("mail asha.rao@college.edu now"));
        Assert.Equal("token thb_<token>", CrashReportRules.Scrub("token thb_" + new string('a', 43)));
        Assert.Equal("key <key>", CrashReportRules.Scrub("key sk-or-v1-abcdef123456"));
        Assert.Equal("pass <token>", CrashReportRules.Scrub("pass eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJ1c2VyXzEyMyJ9.c2lnbmF0dXJl"));
        Assert.Equal("code <invite>", CrashReportRules.Scrub("code INV-ABCD-EFGH-JKLM"));
        Assert.Equal(10, CrashReportRules.Scrub(new string('x', 50), 10).Length);
        Assert.Equal("", CrashReportRules.Scrub(null));
    }

    [Theory]
    [InlineData("/Users/Asha Rao/Documents/x", "/Users/~/Documents/x")]
    [InlineData("/Volumes/Asha USB/notes.pdf", "/Volumes/~/notes.pdf")]
    [InlineData(@"\\ASHA-PC\share\x", @"\\~\~\x")]
    public void Paths_WithSpacesDrivesAndShares_AreScrubbed(string path, string expected) =>
        Assert.Equal(expected, CrashReportRules.Scrub(path));
}
