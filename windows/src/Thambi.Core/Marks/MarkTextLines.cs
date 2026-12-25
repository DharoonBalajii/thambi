using System.Collections.Concurrent;
using Thambi.Core.Pointing;

namespace Thambi.Core.Marks;

/// <summary>
/// The lines of text in the pictures of one answer, read while the voice gets ready
/// (MarkTextLines.swift), so that a box, a band or an underline can be moved onto the line it means.
/// Only pictures with such a mark are read. A mark the voice reaches before they are there is drawn
/// where the AI said: nothing ever waits for them, and what comes later than
/// <see cref="MarkSnapping.TimeLimit"/> is not used, so that marks of one answer are not placed in
/// two different ways.
/// </summary>
public sealed class MarkTextLines
{
    private readonly ConcurrentDictionary<int, IReadOnlyList<RectD>> _lines = new();

    /// <summary>Starts reading at once. <paramref name="captures"/> are those the marks were placed on.</summary>
    public MarkTextLines(IEnumerable<ScreenMark> marks, IReadOnlyList<ScreenCapture> captures, ITextLineFinder? finder, CancellationToken cancellationToken)
    {
        var wanted = marks.Where(mark => MarkSnapping.CanSnap(mark.Kind)).Select(mark => mark.MonitorIndex).Distinct().Order().ToArray();
        if (finder is not null && wanted.Length > 0) _ = ReadAsync(wanted, captures, finder, cancellationToken);
    }

    private async Task ReadAsync(int[] wanted, IReadOnlyList<ScreenCapture> captures, ITextLineFinder finder, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(MarkSnapping.TimeLimit);
        try
        {
            foreach (var index in wanted)
            {
                var lines = await finder.FindAsync(captures[index], limit.Token).WaitAsync(limit.Token).ConfigureAwait(false);
                if (limit.IsCancellationRequested) return;
                _lines[index] = lines;
            }
        }
        catch (Exception) { /* too late, stopped, or the picture can't be read: marks stay where the AI said */ }
    }

    public ScreenMark Snapped(ScreenMark mark) => _lines.TryGetValue(mark.MonitorIndex, out var lines) ? MarkSnapping.Snapped(mark, lines) : mark;
}
