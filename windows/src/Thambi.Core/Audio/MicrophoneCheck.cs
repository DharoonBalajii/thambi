namespace Thambi.Core.Audio;

/// <summary>
/// The microphone check in the welcome: how full the bar is, and whether something was heard. The
/// sound itself is not kept; only how loud it was comes here. Used from one thread.
/// </summary>
public sealed class MicrophoneCheck
{
    /// <summary>A quiet voice at a laptop is around 0.02; an empty room, or a microphone that is switched off, stays below 0.005.</summary>
    public const double VoiceLevel = 0.012;
    /// <summary>After this long without a voice the page says what to look at.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(6);
    /// <summary>One loud moment can be a chair. Ten blocks of sound are about half a second of talking.</summary>
    private const int BlocksOfVoice = 10;

    private int _heard;

    /// <summary>0 to 1, for the bar. It falls slowly, so that it can be followed.</summary>
    public double Bar { get; private set; }

    public bool HasHeard => _heard >= BlocksOfVoice;

    /// <param name="loudness">0 to 1 (PcmConverter.Loudness).</param>
    public void Hear(double loudness)
    {
        if (!double.IsFinite(loudness)) return;
        if (loudness >= VoiceLevel) _heard++;
        // The ear hears loudness in steps: without the root a normal voice would hardly move the bar.
        var shown = Math.Clamp(Math.Sqrt(Math.Max(loudness, 0)) * 1.8, 0, 1);
        Bar = Math.Max(shown, Bar * 0.8);
    }

    public bool NeedsHelp(TimeSpan listening) => !HasHeard && listening >= Patience;
}
