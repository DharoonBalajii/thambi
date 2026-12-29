using Thambi.Core.Ai;
using Thambi.Core.Ask;
using Thambi.Core.Input;
using Thambi.Core.Privacy;

namespace Thambi.Core.Tests;

public class BrowserQuestionTests
{
    [Theory]
    [InlineData("chrome.exe")]
    [InlineData("msedge.exe")]
    [InlineData("Firefox.EXE")]
    [InlineData("opera.exe")]
    [InlineData("vivaldi.exe")]
    [InlineData("brave.exe")]
    public void BrowserGetsOneQuestionAndNoEnterEvenWhenControlReleasedFirst(string app)
    {
        var keys = new BrowserShortcut();
        var count = 0;
        bool Ask() { count++; return ScreenPrivacy.IsBrowser(app); }
        Assert.True(keys.HandleEnter(true, false, true, Ask));
        Assert.True(keys.HandleEnter(true, false, true, Ask));
        Assert.True(keys.HandleEnter(false, false, false, Ask));
        Assert.Equal(1, count);
        Assert.False(keys.HandleEnter(true, false, false, Ask));
    }

    [Theory]
    [InlineData(true, true, "chrome.exe")]
    [InlineData(false, false, "chrome.exe")]
    [InlineData(false, true, "Thambi.exe")]
    [InlineData(false, true, "notepad.exe")]
    [InlineData(false, true, "chrome-helper.exe")]
    public void OtherApplicationsModifiersAndInjectedInputPassThrough(bool injected, bool controlOnly, string app)
    {
        var keys = new BrowserShortcut();
        Assert.False(keys.HandleEnter(true, injected, controlOnly, () => ScreenPrivacy.IsBrowser(app)));
        Assert.False(keys.HandleEnter(false, injected, controlOnly, () => true));
    }

    private sealed class Model : IAnswerModel
    {
        public AnswerRequest? Sent;
        public Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? chunk, CancellationToken token)
        {
            Sent = request;
            return Task.FromResult(new AnswerResult("42", new TokenUsage()));
        }
    }

    [Fact]
    public async Task BrowserSendsOneImageWithoutHistoryAndReturnsText()
    {
        var model = new Model();
        var result = await BrowserQuestion.AnswerAsync(model, _ => Task.FromResult<byte[]?>([1, 2]), "", default);
        Assert.Equal("42", result);
        Assert.Single(model.Sent!.Images);
        Assert.Empty(model.Sent.History);
        Assert.Null(model.Sent.DocumentText);
    }

    [Fact]
    public async Task BlockedOrCancelledCaptureNeverReachesCloud()
    {
        var model = new Model();
        await BrowserQuestion.AnswerAsync(model, _ => Task.FromResult<byte[]?>(null), "", default);
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BrowserQuestion.AnswerAsync(model,
            _ => { stop.Cancel(); return Task.FromResult<byte[]?>([3]); }, "", stop.Token));
        Assert.Null(model.Sent);
    }
}
