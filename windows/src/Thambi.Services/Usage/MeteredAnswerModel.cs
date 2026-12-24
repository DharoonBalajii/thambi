using System.Net.NetworkInformation;
using Thambi.Core;
using Thambi.Core.Ai;
using Thambi.Core.Usage;
using Thambi.Services.Ai;

namespace Thambi.Services.Usage;

/// <summary>
/// Counts each answer that goes through it (recordUsage in ClaudeAPI.swift): what kind it was, its
/// tokens, cost and seconds, or one fixed label for why it failed. It never looks at the words.
/// </summary>
/// <param name="isOnline">Whether this PC has a network at all. Tests pass their own answer.</param>
public sealed class MeteredAnswerModel(IAnswerModel inner, UsageKind kind, UsageLog usage, TimeProvider? clock = null, Func<bool>? isOnline = null) : IAnswerModel
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Func<bool> _isOnline = isOnline ?? NetworkInterface.GetIsNetworkAvailable;

    public async Task<AnswerResult> StreamAsync(AnswerRequest request, Action<string>? onTextChunk, CancellationToken cancellationToken)
    {
        var at = _clock.GetLocalNow();
        var start = _clock.GetTimestamp();
        AnswerResult answer;
        try
        {
            answer = await inner.StreamAsync(request, onTextChunk, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            // Stopping an answer is not an error.
            if (!cancellationToken.IsCancellationRequested)
                usage.Record(new UsageEvent { At = at, Kind = kind, Seconds = _clock.GetElapsedTime(start).TotalSeconds, Error = ErrorLabel(error, _isOnline) });
            throw;
        }
        usage.Record(new UsageEvent
        {
            At = at,
            Kind = kind,
            Input = answer.Usage.InputTokens,
            Cached = answer.Usage.CachedInputTokens,
            CacheWrite = answer.Usage.CacheWriteTokens,
            Output = answer.Usage.OutputTokens,
            Rupees = answer.Usage.Rupees,
            Seconds = _clock.GetElapsedTime(start).TotalSeconds,
        });
        return answer;
    }

    /// <summary>The kind of failure only. A service's own message can quote the request.</summary>
    internal static string ErrorLabel(Exception error, Func<bool> isOnline) => error switch
    {
        CloudAnswerException refused => ThambiUsage.ErrorLabel((int)refused.Status),
        // HttpClient reports its own time limit as a cancelled task.
        TimeoutException or OperationCanceledException => ThambiUsage.TimedOut,
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError } =>
            isOnline() ? ThambiUsage.CannotReach : ThambiUsage.Offline,
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => ThambiUsage.NotSecure,
        // The connection broke in the middle of an answer.
        HttpRequestException { HttpRequestError: HttpRequestError.ResponseEnded } or IOException => ThambiUsage.Offline,
        HttpRequestException => ThambiUsage.NetworkError,
        _ => ThambiUsage.OtherError,
    };
}
