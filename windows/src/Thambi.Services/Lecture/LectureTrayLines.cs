using Thambi.Core.Study;
using Thambi.Core.Tray;

namespace Thambi.Services.Lecture;

/// <summary>
/// The lines of the tray menu while a lecture is recorded, so that a microphone that is on can be seen
/// and stopped from anywhere. None at other times.
/// </summary>
public static class LectureTrayLines
{
    /// <summary>What the pointer on the tray icon says.</summary>
    public const string Status = "Thambi: a lecture is being recorded";

    /// <param name="open">Shows the lecture page.</param>
    public static IReadOnlyList<TrayMenuItem> For(LectureRecorder lecture, Action open)
    {
        var stop = new TrayMenuItem("Stop recording", () => _ = lecture.StopAsync());
        return lecture.Phase switch
        {
            LecturePhase.Starting => [new TrayMenuItem("Recording a lecture", open)],
            LecturePhase.Recording => [new TrayMenuItem($"Recording a lecture, {LectureText.Clock(lecture.Elapsed)}", open), stop],
            LecturePhase.Paused => [new TrayMenuItem($"Lecture paused at {LectureText.Clock(lecture.Elapsed)}", open), stop],
            LecturePhase.Finishing => [new TrayMenuItem("Writing down the end of the lecture", open)],
            _ => [],
        };
    }
}
