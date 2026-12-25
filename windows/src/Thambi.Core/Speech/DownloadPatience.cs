namespace Thambi.Core.Speech;

/// <summary>
/// How long Thambi waits for the speech models it fetches by itself, about 210 MB in all. A download that
/// has gone quiet is ended, and one that failed is tried again later: soon at first, because a connection
/// often comes back by itself, and then less and less often.
///
/// Every try starts from the beginning and may cost the student data, so there are six of them at most.
/// After that it is tried when Thambi starts the next time, or when the student clicks Download.
/// </summary>
public static class DownloadPatience
{
    /// <summary>Without a single byte for this long, the attempt is over.</summary>
    public static TimeSpan LongestSilence => TimeSpan.FromSeconds(60);

    /// <summary>The wait after this many failed tries; null when it was the last one.</summary>
    public static TimeSpan? PauseAfter(int failures) => failures switch
    {
        <= 1 => TimeSpan.FromMinutes(1),
        2 => TimeSpan.FromMinutes(5),
        3 => TimeSpan.FromMinutes(15),
        4 => TimeSpan.FromHours(1),
        5 => TimeSpan.FromHours(3),
        _ => null,
    };
}
