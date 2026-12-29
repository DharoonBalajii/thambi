using System.Buffers.Binary;

namespace Thambi.Core.Speech;

public static class SpeechPadding
{
    /// <summary>Trim only the quiet edges of signed mono PCM. Keep soft consonants and internal pauses.</summary>
    public static ReadOnlyMemory<byte> Trim(byte[] pcm, int rate, bool phrase)
    {
        if (rate <= 0 || (pcm.Length & 1) != 0) throw new ArgumentException("Expected 16-bit PCM.");
        int start = 0, end = pcm.Length / 2;
        bool Quiet(int sample) => BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(2 * sample)) is >= -24 and <= 24;
        while (start < end && Quiet(start)) start++;
        if (start == end) return ReadOnlyMemory<byte>.Empty;
        while (end > start && Quiet(end - 1)) end--;
        start = Math.Max(0, start - rate * 35 / 1000);
        end = Math.Min(pcm.Length / 2, end + rate * (phrase ? 75 : 145) / 1000);
        return pcm.AsMemory(start * 2, (end - start) * 2);
    }
}
