using Thambi.Core;
using Thambi.Core.Ask;
using Thambi.Core.Library;
using Thambi.Core.Privacy;
using Thambi.Core.Speech;
using Thambi.Core.Study;
using Thambi.Services.Practice;
using Thambi.Services.Storage;

namespace Thambi.Services.Ask;

/// <summary>
/// Does what <see cref="LocalReply"/> knows (CompanionManager+LocalReplies.swift on the Mac), before
/// anything is looked at or sent. It uses up none of the day's questions, and works offline, in private
/// mode and after the daily limit. Before the privacy agreement everything goes its usual way.
/// </summary>
public sealed class LocalReplies(SettingsStore settings, FocusTimer focus, SpokenAnswerMemory lastSaid, LocalReplies.Hands hands,
    TimeProvider? time = null, IThambiLog? log = null)
{
    /// <summary>What it needs from the rest of Thambi.</summary>
    public sealed record Hands
    {
        /// <summary>Ends what is being answered or said.</summary>
        public required Action Stop { get; init; }
        public required Action ClearMarks { get; init; }
        /// <summary>Opens the study window at a page, by its tag in the list there: "library".</summary>
        public required Action<string> OpenPage { get; init; }
        /// <summary>The task ends when it was said, or stopped.</summary>
        public required Func<string, Task> Say { get; init; }
        /// <summary>Says what was said before, with this part of the chosen speed.</summary>
        public required Func<string, double, Task> SayAgain { get; init; }
        /// <summary>A question and its answer, for a question after it that is about them.</summary>
        public required Action<string, string> Remember { get; init; }
        /// <summary>It is done here: what went wrong with the question before this one is over.</summary>
        public Action? Done { get; init; }
    }

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly IThambiLog _log = log ?? NullLog.Instance;

    /// <summary>Whether these words are likely done here, without doing anything: no picture of the screen is
    /// taken ahead for them.</summary>
    public bool Knows(string words) => ReplyTo(words) is not null;

    private LocalReply? ReplyTo(string words) => ThambiPrivacy.HasAccepted(settings.Current.AcceptedLegalVersion) ? LocalReply.Match(words) : null;

    /// <summary>False when the words go to the AI, and then nothing has happened.</summary>
    public async Task<bool> TryAsync(string words)
    {
        if (ReplyTo(words) is not { } reply) return false;
        if (Doing(reply, words) is not { } done) return false;
        hands.Done?.Invoke();
        _log.Info("Answered here, nothing was sent");
        await done.ConfigureAwait(false);
        return true;
    }

    /// <summary>Null when this one is for the AI after all.</summary>
    private Task? Doing(LocalReply reply, string words)
    {
        switch (reply)
        {
            case LocalReply.Stop:
                hands.Stop();
                return Task.CompletedTask;
            case LocalReply.ClearMarks:
                hands.Stop();
                hands.ClearMarks();
                return Task.CompletedTask;
            case LocalReply.Open open:
                hands.Stop();
                hands.OpenPage(open.Page.ToString().ToLowerInvariant());
                return Task.CompletedTask;
            case LocalReply.StartFocus start:
                // The minutes of a session that is running count too.
                StopTimer();
                focus.Start(start.Minutes, null);
                return hands.Say(LocalReply.Started(start.Minutes));
            case LocalReply.StopFocus:
                return hands.Say(StopTimer() is { } minutes ? LocalReply.Stopped(minutes) : LocalReply.NoTimer);
            case LocalReply.Repeat repeat:
                var said = repeat.Kind == LocalReply.RepeatKind.End ? lastSaid.End() : lastSaid.Whole();
                return said is null ? null : hands.SayAgain(said, repeat.Kind == LocalReply.RepeatKind.Slower ? LocalReply.SlowerPace : 1);
            case LocalReply.Sum sum:
                // It is said in English, and Restricted promises answers from the materials only.
                if (settings.Current.AnswerLanguage is not (StudyLanguage.English or StudyLanguage.SameAsQuestion) || settings.StudyMode.UsesOnlyMaterials()) return null;
                hands.Remember(words, sum.Result.Voice);
                return hands.Say(sum.Result.Voice);
            default:
                return null;
        }
    }

    /// <summary>The whole minutes that were counted, or null when no timer was running.</summary>
    private int? StopTimer()
    {
        // One that ended while the PC slept ends as a whole session.
        focus.LookAgain();
        if (focus.StartedAt is not { } startedAt) return null;
        focus.Stop();
        return Math.Max(0, (int)(_time.GetUtcNow() - startedAt).TotalMinutes);
    }
}
