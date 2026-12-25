using Thambi.Core.Study;

namespace Thambi.Core.Tests;

/// <summary>Where a lecture's sound is cut. The sounds are made up: only how loud they are matters.</summary>
public class LectureCutterTests
{
    /// <summary>Sound of one loudness (0 to 1).</summary>
    private static byte[] Sound(double seconds, double level)
    {
        var pcm = new byte[(int)Math.Round(seconds * LectureCutter.SampleRate) * 2];
        for (var index = 0; index < pcm.Length / 2; index++)
        {
            var sample = (short)Math.Round((index % 2 == 0 ? level : -level) * 32767);
            pcm[index * 2] = (byte)sample;
            pcm[index * 2 + 1] = (byte)(sample >> 8);
        }
        return pcm;
    }

    /// <summary>Words of 0.4 seconds with 0.1 seconds between them.</summary>
    private static byte[] Talk(double seconds, double level = 0.1, double between = 0.01)
    {
        var sound = new List<byte>();
        for (var word = 0; word < (int)Math.Round(seconds * 2); word++)
        {
            sound.AddRange(Sound(0.4, level));
            sound.AddRange(Sound(0.1, between));
        }
        return [.. sound];
    }

    private static byte[] Quiet(double seconds) => Sound(seconds, 0.001);

    /// <summary>All pieces, with the sound handed over in buffers of <paramref name="buffer"/> bytes.</summary>
    private static List<LecturePiece> Pieces(LectureCutter cutter, byte[] sound, int buffer = 3_200)
    {
        var pieces = new List<LecturePiece>();
        for (var at = 0; at < sound.Length; at += buffer) pieces.AddRange(cutter.Add(sound.AsSpan(at, Math.Min(buffer, sound.Length - at))));
        if (cutter.Finish() is { } rest) pieces.Add(rest);
        return pieces;
    }

    [Fact]
    public void APieceEndsInAPause()
    {
        var pieces = Pieces(new LectureCutter(), [.. Talk(15), .. Quiet(0.5), .. Talk(10)]);
        Assert.Equal(2, pieces.Count);
        Assert.InRange(pieces[0].Seconds, 15.0, 15.5);
        Assert.Equal(0, pieces[0].Start);
        Assert.Equal(pieces[0].Seconds, pieces[1].Start, 6);
        Assert.All(pieces, piece => Assert.True(piece.HasSpeech));
    }

    [Fact]
    public void APauseInTheFirstSecondsIsNotWhereAPieceEnds() =>
        Assert.InRange(Pieces(new LectureCutter(), [.. Talk(5), .. Quiet(0.5), .. Talk(30)])[0].Seconds, LectureCutter.EarliestCut, LectureCutter.LatestCut);

    [Fact]
    public void WithoutAPauseItEndsAtTheQuietestMoment()
    {
        // Never quiet enough for a pause, but a little softer after twenty seconds.
        var pieces = Pieces(new LectureCutter(), [.. Sound(20, 0.1), .. Sound(0.3, 0.06), .. Sound(20, 0.1)]);
        Assert.InRange(pieces[0].Seconds, 20.0, 20.3);
    }

    [Fact]
    public void NobodyPausingForALongTimeStillGivesPiecesOfTheRightLength()
    {
        var pieces = Pieces(new LectureCutter(), Sound(300, 0.1));
        Assert.All(pieces, piece => Assert.True(piece.Seconds <= LectureCutter.LatestCut));
        Assert.All(pieces.SkipLast(1), piece => Assert.True(piece.Seconds >= LectureCutter.EarliestCut));
        Assert.Equal(300, pieces.Sum(piece => piece.Seconds), 6);
    }

    [Fact]
    public void NothingIsLostOrHeardTwice()
    {
        // A sound whose bytes tell where they come from.
        var sound = Talk(70, 0.2);
        for (var index = 0; index < sound.Length; index += 2) sound[index] = (byte)(index / 2 % 251);
        foreach (var buffer in new[] { 1_598, 3_200, 1_000_000 })
        {
            var pieces = Pieces(new LectureCutter(), sound, buffer);
            Assert.True(pieces.Count >= 3);
            Assert.True(sound.AsSpan().SequenceEqual(pieces.SelectMany(piece => piece.Pcm).ToArray()));
            for (var index = 1; index < pieces.Count; index++) Assert.Equal(pieces[index - 1].Start + pieces[index - 1].Seconds, pieces[index].Start, 6);
        }
    }

    [Fact]
    public void ACoughIsNeitherAPauseNorSpeech()
    {
        // In the middle of a sentence: the piece still ends at the pause after it.
        var pieces = Pieces(new LectureCutter(), [.. Talk(14), .. Sound(0.3, 0.9), .. Talk(5), .. Quiet(0.5), .. Talk(5)]);
        Assert.InRange(pieces[0].Seconds, 19.3, 19.8);
        // In an empty room: nothing for the recogniser.
        Assert.All(Pieces(new LectureCutter(), [.. Sound(10, 0.0005), .. Sound(0.25, 0.5), .. Sound(10, 0.0005)]), piece => Assert.False(piece.HasSpeech));
    }

    [Fact]
    public void AnEmptyRoomHasNoSpeech()
    {
        Assert.All(Pieces(new LectureCutter(), Sound(60, 0)), piece => Assert.False(piece.HasSpeech));
        // A fan is as loud as a soft voice, but always the same.
        var fan = Enumerable.Range(0, 1_200).SelectMany(window => Sound(0.05, 0.01 + window % 4 * 0.0005)).ToArray();
        Assert.All(Pieces(new LectureCutter(), fan), piece => Assert.False(piece.HasSpeech));
    }

    [Fact]
    public void ASoftVoiceOverAFanIsSpeech() =>
        Assert.All(Pieces(new LectureCutter(), Talk(40, 0.02, 0.01)), piece => Assert.True(piece.HasSpeech));

    [Fact]
    public void PausesAreFoundAgainAfterALongSilence()
    {
        var pieces = Pieces(new LectureCutter(), [.. Sound(30, 0), .. Talk(20), .. Quiet(0.5), .. Talk(20)]);
        Assert.Contains(pieces, piece => Math.Abs(piece.Start + piece.Seconds - 50.2) < 0.4);
    }

    [Fact]
    public void ALectureThatGoesOnStartsWhereItStopped()
    {
        var cutter = new LectureCutter(100);
        Assert.Equal(100, cutter.Seconds);
        var pieces = Pieces(cutter, [.. Talk(15), .. Quiet(0.5), .. Talk(3)]);
        Assert.Equal(100, pieces[0].Start);
        Assert.InRange(pieces[1].Start, 115, 115.5);
        Assert.Equal(118.5, cutter.Seconds, 6);
    }

    [Fact]
    public void HalfASampleAtTheEndDoesNotSpoilWhatComesAfter()
    {
        var cutter = new LectureCutter();
        cutter.Add(new byte[3_201]);
        Assert.Equal(3_200, cutter.Finish()!.Pcm.Length);
        cutter.Add([1, 2]);
        Assert.Equal(new byte[] { 1, 2 }, cutter.Finish()!.Pcm);
        Assert.Null(cutter.Finish());
    }

    [Fact]
    public void AnHourAndAHalfIsHeardInPieces()
    {
        var cutter = new LectureCutter();
        byte[] minute = [.. Talk(7), .. Quiet(0.5), .. Talk(22), .. Quiet(0.5), .. Talk(29.5), .. Quiet(0.5)];
        var count = 0;
        for (var index = 0; index < 90; index++) count += cutter.Add(minute).Count;
        Assert.InRange(count, 90 * 2, 90 * 5);
        Assert.Equal(90 * 60, cutter.Seconds, 6);
    }
}

public class LectureWordsTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("  A process\n is  a program. ", "A process is a program.")]
    [InlineData("No, no, no, that is a thread.", "No, no, no, that is a thread.")]
    [InlineData("The byte is zero zero zero zero zero zero zero zero.", "The byte is zero zero zero zero zero zero zero zero.")]
    [InlineData("so so so so so so so so so so so so", "so")]
    [InlineData("Okay. Thank you. Thank you. Thank you. Thank you. Thank you. Thank you.", "Okay. Thank you.")]
    [InlineData("we will see, we will see, we will see how it works", "we will see, we will see, we will see how it works")]
    public void OnlyTheRecognisersOwnRepeatsGo(string? text, string expected) => Assert.Equal(expected, LectureWords.Tidy(text));

    [Fact]
    public void OnePieceIsNeverEndless() =>
        Assert.True(LectureWords.Tidy(string.Join(' ', Enumerable.Range(0, 5_000))).Length <= LectureWords.MaximumCharacters);
}
