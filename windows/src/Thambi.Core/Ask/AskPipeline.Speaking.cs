using System.Threading.Channels;
using Thambi.Core.Marks;
using Thambi.Core.Pointing;
using Thambi.Core.Speech;
using Thambi.Core.Tags;

namespace Thambi.Core.Ask;

/// <summary>
/// From the text of an answer to what the voice says, and what appears on the screen on the way
/// (CompanionManager+SpokenAnswer.swift). The opening of an answer and all the rest of it go through
/// here in the same way, so they fit together (<see cref="AnswerOpening"/> has the rules for both).
/// </summary>
public sealed partial class AskPipeline
{
    /// <summary>Raised when an answer broke off after its opening was spoken, with the reason in words for the
    /// student. It is shown, not said: a second voice in the middle of an answer would only confuse.</summary>
    public event Action<string>? AnswerBrokeOff;

    /// <summary>The rest of an answer whose opening was spoken never came.</summary>
    private sealed class BrokeOffException(Exception reason) : Exception("The answer broke off", reason);

    /// <summary>Something that appears on the screen as the voice begins the words it belongs to.</summary>
    private abstract record Shown
    {
        public sealed record Target(PointTarget Point) : Shown;
        public sealed record Timed(TimedEvent Event) : Shown;
    }

    /// <summary>The answer cut wherever something appears on the screen, so each takes effect as the voice
    /// starts its own sentence.</summary>
    private static IReadOnlyList<AnswerOpening.Piece<Shown>> SpokenPieces(PointingParseResult parsed, IReadOnlyList<TimedEvent> events)
    {
        var all = new List<AnswerOpening.Piece<Shown>>();
        foreach (var segment in parsed.SpeechSegments)
        {
            var pieces = TimedTags.Split(segment.Text);
            if (pieces.Count == 0) pieces = [new TimedPiece(segment.Text, [])];
            for (var i = 0; i < pieces.Count; i++)
            {
                var shows = new List<Shown>();
                if (i == 0 && segment.Target is { } target) shows.Add(new Shown.Target(target));
                shows.AddRange(pieces[i].EventIndexes.Where(index => index < events.Count).Select(index => new Shown.Timed(events[index])));
                all.Add(new AnswerOpening.Piece<Shown>(pieces[i].Text, shows));
            }
        }
        return AnswerOpening.WithWords(all);
    }

    /// <summary>
    /// What the voice does with one question sent to the AI: which monitors its places are on, and what
    /// happens as it reaches each piece.
    /// </summary>
    /// <param name="captures">The pictures that were sent. Empty when Thambi may not draw on the screen: a
    /// place the AI gave anyway is a guess.</param>
    private sealed class Telling(AskPipeline pipeline, BusyPlaces places, IReadOnlyList<ScreenCapture> captures, CancellationToken token)
    {
        /// <summary>Marks the overlay was told of that the voice has not reached.</summary>
        private int _marksToCome;
        private bool _namesAPlace;
        private bool _isSpeaking;

        public BusyPlaces Places => places;

        /// <summary>The places of the pieces are worked out twice: now, to know how many marks will come and to
        /// read the lines of text they may fit, and again when the voice reaches them. By then it is known
        /// where the screen is busy.</summary>
        public List<SpokenSegment> Segments(IReadOnlyList<AnswerOpening.Piece<Shown>> pieces)
        {
            var marks = pieces.SelectMany(piece => piece.Shows).Select(MarkOf).OfType<ScreenMark>().ToArray();
            var toCome = Interlocked.Add(ref _marksToCome, marks.Length);
            pipeline.WhileInCharge(token, () => pipeline._overlay.ExpectMarks(toCome));
            // Where the lines of text are is read while the voice gets ready, so marks can fit them.
            var textLines = new MarkTextLines(marks, captures, pipeline._textLines, token);
            // Names of things on the screen are the student's business: only the count is logged.
            pipeline._log.Info($"Pointing: {pieces.SelectMany(piece => piece.Shows).Count(thing => TargetOf(thing) is not null)} target(s), {marks.Length} mark(s) synced to the voice");
            return pieces.Select(piece => new SpokenSegment(piece.Text, () =>
            {
                VoiceIsHeard();
                Show(piece.Shows, textLines);
            })).ToList();
        }

        /// <summary>The buddy goes on thinking until then.</summary>
        public void VoiceIsHeard()
        {
            if (_isSpeaking) return;
            _isSpeaking = true;
            pipeline.WhileInCharge(token, () => pipeline._overlay.SetStatus(BuddyStatus.Speaking));
        }

        public ScreenMark? MarkOf(Shown thing) =>
            captures.Count > 0 && thing is Shown.Timed { Event: TimedEvent.Mark { Tag: var tag } } ? ScreenMapping.Resolve(tag, captures, places.Ready) : null;

        public ResolvedPointTarget? TargetOf(Shown thing) =>
            captures.Count > 0 && thing is Shown.Target { Point: var point } ? ScreenMapping.Resolve(point, captures, places.Ready) : null;

        /// <summary>The voice has reached these.</summary>
        private void Show(IReadOnlyList<Shown> things, MarkTextLines textLines)
        {
            var isBuddyFree = true;
            foreach (var target in things.Select(TargetOf).OfType<ResolvedPointTarget>())
            {
                isBuddyFree = false;
                if (pipeline.MaySeeTheScreen) pipeline._overlay.PointAt(target, captures[target.MonitorIndex]);
            }
            foreach (var thing in things)
            {
                if (thing is Shown.Timed { Event: TimedEvent.RevealStep }) pipeline._drawings.RevealNextStep();
                if (MarkOf(thing) is not { } mark) continue;
                Interlocked.Decrement(ref _marksToCome);
                if (!pipeline.MaySeeTheScreen) continue;
                var map = places.Ready is var maps && mark.MonitorIndex < maps.Count ? maps[mark.MonitorIndex] : null;
                // One buddy: when he points at something here, the marks draw themselves.
                var draws = isBuddyFree;
                pipeline.WhileInCharge(token, () => pipeline._overlay.ShowMark(textLines.Snapped(mark), map, draws));
            }
        }

        /// <summary>Called with the whole answer so far, each time some of it arrives. It is not shown.</summary>
        public void Hear(string textSoFar, EarlyVoice early)
        {
            // A piece that was already on its way when the student stopped the answer.
            if (token.IsCancellationRequested) return;
            if (!_namesAPlace && captures.Count > 0 && AheadOfTime.NamesAPlace(textSoFar))
            {
                _namesAPlace = true;
                places.Prepare();
            }
            if (early.OpeningIn(textSoFar) is not { } opening) return;
            var timed = TimedTags.Extract(opening);
            var pieces = SpokenPieces(PointTagParser.Parse(timed.Text), timed.Events);
            var chunks = SpeechChunker.MakeChunks(Segments(pieces), isLastPart: false);
            if (chunks.Count == 0) return;
            pipeline.WhileInCharge(token, () =>
            {
                pipeline._log.Info("The opening is spoken while the rest arrives");
                early.Begin(pieces, chunks, pipeline._speech, token);
            });
        }
    }

    /// <summary>Listens to one answer as it arrives, catches its opening and gives it to the voice, which then
    /// goes on with the rest.</summary>
    private sealed class EarlyVoice
    {
        private readonly Channel<SpeechChunk> _coming = Channel.CreateUnbounded<SpeechChunk>();
        private bool _isListening;
        private Task _speaking = Task.CompletedTask;

        /// <summary>What the voice was given before the whole answer was there.</summary>
        public IReadOnlyList<AnswerOpening.Piece<Shown>> Pieces { get; private set; } = [];
        public bool HasBegun => Pieces.Count > 0;

        /// <summary>The question is sent, and this answer may begin early or not.</summary>
        public void Listen(bool mayBegin) => _isListening = mayBegin && !HasBegun;

        /// <summary>The opening, once. Null until then, and for good when this answer has none.</summary>
        public string? OpeningIn(string textSoFar)
        {
            if (!_isListening) return null;
            var look = AnswerOpening.LookAt(textSoFar);
            if (look.Found == AnswerOpening.Found.NotYet) return null;
            _isListening = false;
            return look.Found == AnswerOpening.Found.Opening ? look.Opening : null;
        }

        public void Begin(IReadOnlyList<AnswerOpening.Piece<Shown>> pieces, IReadOnlyList<SpeechChunk> chunks, ISpeechOutput speech, CancellationToken token)
        {
            Pieces = pieces;
            Add(chunks);
            _speaking = speech.SpeakAsItComesAsync(_coming.Reader.ReadAllAsync(token), token);
        }

        /// <summary>Adds the rest of the answer to its opening, and returns when the voice has said everything.</summary>
        public Task FinishAsync(IReadOnlyList<SpokenSegment> rest)
        {
            var chunks = SpeechChunker.MakeChunks(rest, isFirstPart: false);
            if (chunks.Count == 0)
            {
                // Nothing more to say, but maybe something to show.
                foreach (var segment in rest) segment.OnStartedSpeaking?.Invoke();
            }
            Add(chunks);
            _coming.Writer.TryComplete();
            return _speaking;
        }

        /// <summary>The rest of the answer never came: what was begun is finished.</summary>
        public async Task EndAsync()
        {
            _coming.Writer.TryComplete();
            try { await _speaking.ConfigureAwait(false); }
            catch (Exception) { /* stopped, or the voice is down too */ }
        }

        /// <summary>However the answer ended, nothing more comes, and nobody waits for the voice.</summary>
        public void Close()
        {
            _coming.Writer.TryComplete();
            _ = EndAsync();
        }

        private void Add(IReadOnlyList<SpeechChunk> chunks)
        {
            foreach (var chunk in chunks) _coming.Writer.TryWrite(chunk);
        }
    }
}
