using System.Globalization;

namespace Thambi.Core.Cloud;

// Today's allowance (ThambiCloud.swift on the Mac). Each student may ask a set number of questions a
// day and send a set number of pictures (screenshots and PDF pages). Every answer's headers say what
// is left. When the pictures are used up, a question about the screen still gets an answer: it goes
// without the picture, and the student hears why.
public static partial class ThambiCloud
{
    public const string QuestionsLeftHeader = "x-thambi-questions-left";
    public const string UploadsLeftHeader = "x-thambi-uploads-left";

    /// <summary>The server's day, "2026-12-02". It ends at midnight in India, which has no summer time.</summary>
    public static string ServerDay(DateTimeOffset moment) =>
        moment.ToOffset(new TimeSpan(5, 30, 0)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A count from a header: a whole number from 0 to 100,000, anything else is ignored.</summary>
    public static int? HeaderCount(string? text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count is >= 0 and <= 100_000 ? count : null;

    /// <summary>How many screenshots to send with a question: all while enough pictures are left, otherwise
    /// as many as are left (the screen with the pointer comes first), none once they are used up.</summary>
    public static int PicturesToSend(int available, int? uploadsLeft) =>
        uploadsLeft is { } left ? Math.Max(0, Math.Min(available, left)) : available;

    /// <summary>The server refused only because of today's pictures, so the same question without them works.</summary>
    public static bool IsUploadAllowanceError(int status, string? body) =>
        status == 429 && body?.Contains("upload_allowance_error", StringComparison.Ordinal) == true;

    /// <summary>Added to a question that goes without the screen.</summary>
    public const string WithoutScreenPromptNote = "\n\n(no screenshot this time: today's screenshots are used up. answer from my words alone, and don't point at anything on the screen.)";
    /// <summary>Said before that answer, so the student knows why Thambi can't see the screen.</summary>
    public const string WithoutScreenSpokenNote = "Today's screenshots are used up, so I can't see your screen. ";
}

/// <summary>
/// What the server last said is left today, shared by the class that hears it (the answer model) and
/// the one that needs it (the ask flow). Kept in memory only: after a restart the first answer says it
/// again, and a question that goes with one picture too many is simply asked again without it.
/// </summary>
public sealed class DailyAllowance(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private string _day = "";
    private int? _questionsLeft;
    private int? _uploadsLeft;

    /// <summary>What is left today; null before the first answer of the day.</summary>
    public int? QuestionsLeft => Today(() => _questionsLeft);
    public int? UploadsLeft => Today(() => _uploadsLeft);

    private int? Today(Func<int?> count)
    {
        lock (_gate) return _day == ThambiCloud.ServerDay(_clock.GetUtcNow()) ? count() : null;
    }

    /// <summary>Keeps what an answer's headers said is left. A number missing from them keeps the last one
    /// heard today.</summary>
    public void Record(int? questionsLeft, int? uploadsLeft)
    {
        if (questionsLeft is null && uploadsLeft is null) return;
        lock (_gate)
        {
            var today = ThambiCloud.ServerDay(_clock.GetUtcNow());
            var isNewDay = _day != today;
            _day = today;
            _questionsLeft = questionsLeft ?? (isNewDay ? null : _questionsLeft);
            _uploadsLeft = uploadsLeft ?? (isNewDay ? null : _uploadsLeft);
        }
    }

    /// <summary>Another account, or none: its numbers are its own.</summary>
    public void Forget()
    {
        lock (_gate) _day = "";
    }
}
