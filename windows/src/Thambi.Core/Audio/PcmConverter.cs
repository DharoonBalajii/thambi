namespace Thambi.Core.Audio;

/// <summary>The format the microphone delivers (WASAPI shared mode is usually 48 kHz, 32-bit float, stereo).</summary>
public readonly record struct CaptureFormat(int SampleRate, int Channels, bool IsFloat, int BitsPerSample)
{
    public int BytesPerFrame => Channels * BitsPerSample / 8;
}

/// <summary>
/// Converts microphone audio to what AssemblyAI streaming expects: 16 kHz, mono, signed 16-bit
/// little-endian PCM (the Mac's BuddyAudioConversionSupport). Stateful so a stream cut into
/// buffers of any size converts the same as one long buffer.
///
/// Down-mix: channels are averaged. Resampling: each output sample is the mean of the input
/// samples it covers (a box filter), which is a good enough low-pass for speech from 48 or 44.1 kHz
/// down to 16 kHz and costs almost nothing.
/// </summary>
public sealed class PcmConverter
{
    public const int TargetSampleRate = 16_000;
    private readonly CaptureFormat _format;
    private readonly double _inputPerOutput;
    private double _position;          // fractional input position of the next output sample's start
    private double _accumulated;       // sum of input samples since the last output sample
    private int _accumulatedCount;
    private readonly byte[] _carry;    // a partial frame left over from the last buffer
    private int _carryLength;

    public PcmConverter(CaptureFormat format)
    {
        if (format.SampleRate <= 0 || format.Channels <= 0) throw new ArgumentException("Invalid capture format", nameof(format));
        if (!(format.IsFloat && format.BitsPerSample == 32) && !(!format.IsFloat && format.BitsPerSample is 16 or 24 or 32))
            throw new NotSupportedException($"Unsupported capture format: {format.BitsPerSample}-bit {(format.IsFloat ? "float" : "integer")}");
        _format = format;
        _inputPerOutput = (double)format.SampleRate / TargetSampleRate;
        _carry = new byte[format.BytesPerFrame];
    }

    /// <summary>Converts one buffer. Returns 16 kHz mono s16le bytes (possibly empty).</summary>
    public byte[] Convert(ReadOnlySpan<byte> input)
    {
        var frameBytes = _format.BytesPerFrame;
        var output = new List<byte>((int)(input.Length / frameBytes / _inputPerOutput * 2) + 4);

        var offset = 0;
        if (_carryLength > 0)
        {
            var needed = frameBytes - _carryLength;
            if (input.Length < needed)
            {
                input.CopyTo(_carry.AsSpan(_carryLength));
                _carryLength += input.Length;
                return [];
            }
            input[..needed].CopyTo(_carry.AsSpan(_carryLength));
            AddFrame(_carry, output);
            offset = needed;
            _carryLength = 0;
        }
        while (offset + frameBytes <= input.Length)
        {
            AddFrame(input.Slice(offset, frameBytes), output);
            offset += frameBytes;
        }
        if (offset < input.Length)
        {
            input[offset..].CopyTo(_carry);
            _carryLength = input.Length - offset;
        }
        return output.ToArray();
    }

    private void AddFrame(ReadOnlySpan<byte> frame, List<byte> output)
    {
        double mono = 0;
        var bytesPerSample = _format.BitsPerSample / 8;
        for (var channel = 0; channel < _format.Channels; channel++)
            mono += ReadSample(frame.Slice(channel * bytesPerSample, bytesPerSample));
        mono /= _format.Channels;

        _accumulated += mono;
        _accumulatedCount++;
        _position += 1;
        if (_position + 1e-9 >= _inputPerOutput)
        {
            _position -= _inputPerOutput;
            var sample = Math.Clamp(_accumulated / _accumulatedCount, -1.0, 1.0);
            var value = (short)Math.Round(sample * short.MaxValue);
            output.Add((byte)(value & 0xFF));
            output.Add((byte)((value >> 8) & 0xFF));
            _accumulated = 0;
            _accumulatedCount = 0;
        }
    }

    private double ReadSample(ReadOnlySpan<byte> bytes)
    {
        if (_format.IsFloat) return BitConverter.ToSingle(bytes);
        return _format.BitsPerSample switch
        {
            16 => BitConverter.ToInt16(bytes) / 32768.0,
            24 => ((bytes[2] << 24) | (bytes[1] << 16) | (bytes[0] << 8)) / 2147483648.0,
            _ => BitConverter.ToInt32(bytes) / 2147483648.0,
        };
    }

    /// <summary>Root-mean-square loudness of s16le audio, 0..1 (for the listening waveform).</summary>
    public static double Loudness(ReadOnlySpan<byte> pcm16)
    {
        if (pcm16.Length < 2) return 0;
        double sum = 0;
        var count = pcm16.Length / 2;
        for (var i = 0; i < count; i++)
        {
            var value = BitConverter.ToInt16(pcm16.Slice(i * 2, 2)) / 32768.0;
            sum += value * value;
        }
        return Math.Sqrt(sum / count);
    }
}

/// <summary>
/// The Mac's MicrophoneAudioHandoff: the microphone starts the instant the keys go down, but the
/// speech websocket takes a few hundred milliseconds to open. Audio is held here until the socket
/// is ready, then flushed in order, so the first words are never lost.
/// </summary>
public sealed class AudioHandoffBuffer
{
    /// <summary>Thirty seconds of 16 kHz s16le audio: a cap so a socket that never opens cannot grow memory without bound.</summary>
    public const int MaximumBufferedBytes = 16_000 * 2 * 30;
    private readonly object _lock = new();
    private readonly List<byte[]> _pending = [];
    private int _pendingBytes;
    private Action<byte[]>? _sink;

    public int PendingBytes { get { lock (_lock) return _pendingBytes; } }

    /// <summary>Audio from the microphone. Goes straight to the sink once there is one.</summary>
    public void Write(byte[] pcm)
    {
        if (pcm.Length == 0) return;
        Action<byte[]>? sink;
        lock (_lock)
        {
            sink = _sink;
            if (sink is null)
            {
                if (_pendingBytes + pcm.Length > MaximumBufferedBytes) return; // drop: the socket never came up
                _pending.Add(pcm);
                _pendingBytes += pcm.Length;
                return;
            }
        }
        sink(pcm);
    }

    /// <summary>The socket is ready: everything buffered is sent first, in order, then live audio follows.</summary>
    public void Attach(Action<byte[]> sink)
    {
        lock (_lock)
        {
            foreach (var chunk in _pending) sink(chunk);
            _pending.Clear();
            _pendingBytes = 0;
            _sink = sink;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _pending.Clear();
            _pendingBytes = 0;
            _sink = null;
        }
    }
}
