using System.Globalization;
using System.Text.RegularExpressions;
using Thambi.Core.Speech;

namespace Thambi.Core.Tags;

/// <summary>A place the model asked to point at, in screenshot pixels.</summary>
public sealed record PointTarget(PointD Coordinate, string? Label, int? ScreenNumber);

/// <summary>A piece of the spoken answer and the target to point at when the voice reaches it.</summary>
public sealed record SpeechSegment(string Text, PointTarget? Target);

public sealed record PointingParseResult(string SpokenText, IReadOnlyList<SpeechSegment> SpeechSegments)
{
    public IReadOnlyList<PointTarget> Targets => SpeechSegments.Where(s => s.Target is not null).Select(s => s.Target!).ToArray();
}

/// <summary>
/// Port of CompanionManager.parsePointingCoordinates (Mac). Parses every
/// [POINT:x,y:label:screenN] / [POINT:none] tag wherever it appears, and cuts the answer into
/// segments so each target is pointed at exactly when the voice reaches its sentence.
/// </summary>
public static class PointTagParser
{
    /// <summary>Fifteen covers a full step-by-step walkthrough, one arrow per step.</summary>
    public const int MaximumPointTargetsPerAnswer = 15;

    // Groups: 2 = x, 3 = y, 4 = label, 5 = screen number.
    private static readonly Regex Pattern = new(
        @"\[POINT:(none|(\d+)\s*,\s*(\d+)(?::([^\]:\s][^\]:]*?))?(?::screen(\d+))?)\]", RegexOptions.CultureInvariant);

    private static string Tidied(string text) => Regex.Replace(text, @"[ \t]{2,}", " ").Trim();

    public static PointingParseResult Parse(string responseText)
    {
        static PointingParseResult WithoutTargets(string spoken) =>
            new(spoken, spoken.Length == 0 ? [] : [new SpeechSegment(spoken, null)]);

        var matches = Pattern.Matches(responseText);
        if (matches.Count == 0) return WithoutTargets(responseText);

        // 1. Walk the tags, cutting the text into (text before the tag, that tag's target) pieces.
        var rawPieces = new List<(string Text, PointTarget? Target)>();
        var pieceStart = 0;
        var accepted = 0;
        foreach (Match match in matches)
        {
            var before = Tidied(responseText[pieceStart..match.Index]);
            pieceStart = match.Index + match.Length;

            PointTarget? target = null;
            if (accepted < MaximumPointTargetsPerAnswer && match.Groups[2].Success && match.Groups[3].Success
                && double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                && double.TryParse(match.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            {
                var label = match.Groups[4].Success ? match.Groups[4].Value.Trim() : null;
                int? screen = match.Groups[5].Success && int.TryParse(match.Groups[5].Value, out var s) ? s : null;
                target = new PointTarget(new PointD(x, y), label, screen);
                accepted++;
            }
            rawPieces.Add((before, target));
        }
        var trailing = Tidied(responseText[pieceStart..]);
        if (trailing.Length > 0) rawPieces.Add((trailing, null));

        // 2. A tag with no sentence of its own (several tags stacked at the end) joins the previous
        //    piece; stacked targets are then spread over that piece's sentences.
        var blocks = new List<(string Text, List<PointTarget> Targets)>();
        foreach (var piece in rawPieces)
        {
            if (piece.Text.Length == 0)
            {
                if (piece.Target is null) continue;
                if (blocks.Count == 0) blocks.Add(("", [piece.Target]));
                else blocks[^1].Targets.Add(piece.Target);
            }
            else
            {
                blocks.Add((piece.Text, piece.Target is null ? [] : [piece.Target]));
            }
        }

        var segments = new List<SpeechSegment>();
        foreach (var block in blocks)
        {
            if (block.Targets.Count <= 1 || block.Text.Length == 0)
            {
                segments.Add(new SpeechSegment(block.Text, block.Targets.FirstOrDefault()));
                continue;
            }
            var sentences = SentenceSplitter.Sentences(block.Text).ToList();
            if (sentences.Count == 0) sentences.Add(block.Text);

            var targetBySentence = new Dictionary<int, PointTarget>();
            var nextFree = 0;
            for (var offset = 0; offset < block.Targets.Count; offset++)
            {
                var evenlySpread = offset * sentences.Count / block.Targets.Count;
                var chosen = Math.Max(evenlySpread, nextFree);
                if (chosen >= sentences.Count) continue; // more targets than sentences: the extra ones are dropped
                targetBySentence[chosen] = block.Targets[offset];
                nextFree = chosen + 1;
            }
            for (var i = 0; i < sentences.Count; i++)
                segments.Add(new SpeechSegment(sentences[i], targetBySentence.GetValueOrDefault(i)));
        }

        var spokenText = Tidied(string.Join(" ", segments.Select(s => s.Text).Where(t => t.Length > 0)));
        if (!segments.Any(s => s.Target is not null)) return WithoutTargets(spokenText);
        return new PointingParseResult(spokenText, segments);
    }
}
