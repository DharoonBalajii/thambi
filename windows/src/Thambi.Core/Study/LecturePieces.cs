using Thambi.Core.Audio;

namespace Thambi.Core.Study;

/// <summary>One stretch of a lecture's sound: 16 kHz mono s16le. <see cref="Start"/> is in seconds from the beginning.</summary>
/// <param name="SpeechSeconds">How much of it stands out from the quiet of the room, as speech does.</param>
public sealed record LecturePiece(double Start, byte[] Pcm, double SpeechSeconds)
{
    /// <summary>Less than this is a cough, a chair or an empty room.</summary>
    public const double LeastSpeech = 0.4;

    public double Seconds => (double)Pcm.Length / LectureCutter.BytesPerSecond;

    /// <summary>Worth giving to the recogniser, which tends to make up words when there are none.</summary>
    public bool HasSpeech => SpeechSeconds >= LeastSpeech;
}

/// <summary>
/// Cuts a lecture's sound into pieces for the recogniser on this PC, at the pauses between
/// sentences. Moonshine learned from stretches of 4 to 30 seconds: shorter ones lose the context,
/// and in longer ones it starts to repeat itself. So a piece ends at the first pause after
/// <see cref="EarliestCut"/>. When nobody pauses for breath it ends at the quietest moment before
/// <see cref="LatestCut"/>, and the rest goes to the next piece.
///
/// It keeps one piece at a time and no more, however long the lecture is. Not safe to call from two
/// threads at once. (The Mac's recogniser takes longer pieces: <see cref="LectureChunker"/>.)
/// </summary>
public sealed class LectureCutter
{
    public const int SampleRate = 16_000;
    public const int BytesPerSecond = SampleRate * 2;
    public const double EarliestCut = 12.0;
    public const double LatestCut = 28.0;

    /// <summary>Sound is judged in windows of 50 milliseconds.</summary>
    private const int WindowBytes = BytesPerSecond / 20;
    private const int WindowsPerSecond = BytesPerSecond / WindowBytes;
    private const int EarliestWindows = (int)(EarliestCut * WindowsPerSecond);
    private const int LatestWindows = (int)(LatestCut * WindowsPerSecond);
    /// <summary>Quiet for 0.3 seconds is a pause and not the gap between two words.</summary>
    private const int PauseWindows = 6;

    /// <summary>Below this a window is silence on any microphone (the loudest possible sound is 1).</summary>
    private const double Silence = 0.0015;
    /// <summary>A window counts as quiet when it is this much softer than the room usually is.</summary>
    private const double QuietShare = 0.4;
    /// <summary>One cough or a dropped book may not count for more than this many times the usual, or speech would look quiet after it.</summary>
    private const double LoudestShare = 4.0;
    /// <summary>The usual loudness is an average over about ten seconds.</summary>
    private const int LoudnessWindows = 10 * WindowsPerSecond;
    /// <summary>Speech is at least this much louder than the quietest moments around it. A fan is not.</summary>
    private const double SpeechShare = 1.6;

    private readonly byte[] _sound = new byte[LatestWindows * WindowBytes];
    private readonly double[] _levels = new double[LatestWindows];
    private readonly double _start;
    private int _bytes;
    private int _windows;
    private int _quietWindows;
    private long _bytesBefore;
    private double _loudness;
    private long _windowsHeard;

    /// <param name="start">Where in the lecture this begins, when an earlier part was already written down.</param>
    public LectureCutter(double start = 0) => _start = start;

    /// <summary>The lecture's length so far, in seconds of sound.</summary>
    public double Seconds => _start + (double)(_bytesBefore + _bytes) / BytesPerSecond;

    /// <summary>Adds sound. Usually gives nothing back, now and then a piece that is complete.</summary>
    public IReadOnlyList<LecturePiece> Add(ReadOnlySpan<byte> pcm)
    {
        List<LecturePiece>? pieces = null;
        while (!pcm.IsEmpty)
        {
            // Up to the end of the window that is being filled.
            var taken = Math.Min((_windows + 1) * WindowBytes - _bytes, pcm.Length);
            pcm[..taken].CopyTo(_sound.AsSpan(_bytes));
            pcm = pcm[taken..];
            _bytes += taken;
            if (_bytes < (_windows + 1) * WindowBytes) break;
            if (CloseWindow() is { } piece) (pieces ??= []).Add(piece);
        }
        if (pieces is null) return [];
        return pieces;
    }

    /// <summary>The rest, when the lecture is paused or over. Null when there is none.</summary>
    public LecturePiece? Finish()
    {
        // Whole samples only: half a sample left over would turn all sound after it into noise.
        var length = _bytes / 2 * 2;
        var piece = length > 0 ? Cut(length) : null;
        _bytes = 0;
        return piece;
    }

    private LecturePiece? CloseWindow()
    {
        var level = PcmConverter.Loudness(_sound.AsSpan(_windows * WindowBytes, WindowBytes));
        _levels[_windows++] = level;
        _windowsHeard++;
        // At first the plain average, so that the first seconds already say something about the room.
        var heard = _loudness == 0 ? level : Math.Min(level, Math.Max(_loudness, Silence) * LoudestShare);
        _loudness += (heard - _loudness) / Math.Min(_windowsHeard, LoudnessWindows);
        _quietWindows = level < Math.Max(_loudness * QuietShare, Silence) ? _quietWindows + 1 : 0;

        if (_windows >= EarliestWindows && _quietWindows >= PauseWindows) return Cut(_bytes);
        return _windows == LatestWindows ? Cut(QuietestMoment() * WindowBytes) : null;
    }

    /// <summary>Where to cut when there was no pause: the middle of the quietest stretch, the last one when several are the same.</summary>
    private int QuietestMoment()
    {
        var (best, bestSum) = (LatestWindows, double.MaxValue);
        for (var end = EarliestWindows + PauseWindows; end <= LatestWindows; end++)
        {
            var sum = 0.0;
            for (var index = end - PauseWindows; index < end; index++) sum += _levels[index];
            if (sum <= bestSum) (best, bestSum) = (end - PauseWindows / 2, sum);
        }
        return best;
    }

    /// <summary>Gives back the first <paramref name="length"/> bytes and keeps what comes after them.</summary>
    private LecturePiece Cut(int length)
    {
        // Whole windows, except at the end of a lecture, when everything goes.
        var windows = Math.Min(length / WindowBytes, _windows);
        var piece = new LecturePiece(_start + (double)_bytesBefore / BytesPerSecond, _sound.AsSpan(0, length).ToArray(), SpeechSeconds(_levels.AsSpan(0, windows)));
        _sound.AsSpan(length, _bytes - length).CopyTo(_sound);
        _levels.AsSpan(windows, _windows - windows).CopyTo(_levels);
        _bytesBefore += length;
        _bytes -= length;
        _windows -= windows;
        _quietWindows = 0;
        return piece;
    }

    private static double SpeechSeconds(ReadOnlySpan<double> levels)
    {
        if (levels.IsEmpty) return 0;
        var sorted = levels.ToArray();
        Array.Sort(sorted);
        var least = Math.Max(sorted[sorted.Length / 10] * SpeechShare, Silence);
        var speech = 0;
        foreach (var level in levels) if (level > least) speech++;
        return (double)speech / WindowsPerSecond;
    }
}

/// <summary>What the recogniser on this PC writes, made fit to keep.</summary>
public static class LectureWords
{
    /// <summary>A piece of half a minute has a hundred words. Far more is the recogniser going round in circles.</summary>
    public const int MaximumCharacters = 4_000;
    private const int LongestRepeat = 8;
    /// <summary>People say a phrase two or three times. Five times in a row is the recogniser.</summary>
    private const int PhraseRepeats = 5;
    /// <summary>One word may come more often: a byte of zeros, read out, is eight.</summary>
    private const int WordRepeats = 9;

    /// <summary>
    /// One line without repeated spaces, and without the words Moonshine repeats when it is given
    /// noise: a phrase of up to eight words that comes too many times in a row is kept once.
    /// </summary>
    public static string Tidy(string? text)
    {
        var words = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        for (var length = 1; length <= LongestRepeat; length++)
        {
            var most = length == 1 ? WordRepeats : PhraseRepeats;
            for (var start = 0; start + length * most <= words.Count; start++)
            {
                var times = 1;
                while (IsSame(words, start, start + times * length, length)) times++;
                if (times >= most) words.RemoveRange(start + length, (times - 1) * length);
            }
        }
        return SwiftText.Prefix(string.Join(' ', words), MaximumCharacters).Trim();
    }

    private static bool IsSame(List<string> words, int first, int second, int length)
    {
        if (second + length > words.Count) return false;
        for (var index = 0; index < length; index++)
            if (!string.Equals(Bare(words[first + index]), Bare(words[second + index]), StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>"you," and "you." are the same word here.</summary>
    private static string Bare(string word) => word.Trim('.', ',', '!', '?', ';', ':', '"', '\'');
}
