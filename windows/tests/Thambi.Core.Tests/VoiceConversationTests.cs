using Thambi.Core.Ai;
using Thambi.Core.Ask;

namespace Thambi.Core.Tests;

public class VoiceConversationTests
{
    [Fact]
    public void BufferSpeaksCompleteSentencesOnceAndFlushesTail()
    {
        var buffer = new VoiceBuffer();
        Assert.Empty(buffer.Take("Pi is 3."));
        Assert.Equal(["Pi is 3.14."], buffer.Take("Pi is 3.14. Next"));
        Assert.Equal(["Next?", "Yes"], buffer.Take("Pi is 3.14. Next? Yes", true));
        Assert.Empty(buffer.Take("Pi is 3.14. Next? Yes", true));
    }

    private sealed class Model : IAnswerModel
    {
        public List<AnswerRequest> Requests { get; } = [];
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? chunk, CancellationToken token)
        {
            Requests.Add(request);
            if (request.UserPrompt == "old")
            {
                chunk?.Invoke("First. Pending. More");
                await Release.Task;
                chunk?.Invoke("First. Pending. More stale text.");
                return new("First. Pending. More stale text.", new());
            }
            return new("New.", new());
        }
    }

    [Fact]
    public async Task InterruptionStopsActiveAndQueuedAudioAndIgnoresLateNetworkCompletion()
    {
        var model = new Model();
        var live = new VoiceConversation(model);
        var played = new List<string>();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Speak(string part, CancellationToken token)
        {
            played.Add(part);
            if (part == "First.") { first.SetResult(); await Task.Delay(Timeout.Infinite, token); }
        }
        var old = live.RespondAsync("old", Speak, (_, _) => { }, default);
        await first.Task.WaitAsync(TimeSpan.FromSeconds(4));
        live.Interrupt();
        await live.RespondAsync("new", Speak, (_, _) => { }, default);
        model.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old);
        Assert.Equal(["First.", "New."], played);
        await live.RespondAsync("again", Speak, (_, _) => { }, default);
        Assert.Equal("new", Assert.Single(model.Requests.Last().History).UserText);
        Assert.All(model.Requests, request =>
        {
            Assert.Empty(request.Images);
            Assert.Null(request.DocumentText);
            Assert.Null(request.SubjectMemoryText);
        });
    }

    [Fact]
    public async Task EndingSessionDoesNotSendAnotherQuestion()
    {
        var model = new Model();
        var live = new VoiceConversation(model);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => live.RespondAsync("new",
            (_, _) => Task.CompletedTask, (_, _) => { }, new CancellationToken(true)));
        Assert.Empty(model.Requests);
    }
}
