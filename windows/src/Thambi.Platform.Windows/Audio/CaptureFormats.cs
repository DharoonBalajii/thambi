using NAudio.Wave;
using Thambi.Core.Audio;

namespace Thambi.Platform.Windows.Audio;

/// <summary>NAudio's description of a microphone's sound, in the terms of the portable converter.</summary>
internal static class CaptureFormats
{
    private static readonly Guid IeeeFloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

    public static CaptureFormat Of(WaveFormat format)
    {
        var isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat
            || (format is WaveFormatExtensible extensible && extensible.SubFormat == IeeeFloatSubFormat);
        return new CaptureFormat(format.SampleRate, format.Channels, isFloat, format.BitsPerSample);
    }
}
