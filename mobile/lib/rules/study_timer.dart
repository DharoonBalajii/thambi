// The focus timer: its lengths and words (StudyTimerRules in StudyProgressStore.swift), and one
// session. The end is a moment, not a countdown, so it stays right while the phone sleeps or Thambi
// is closed. Pure Dart, unit-tested.

/// What the student can choose, in minutes.
const focusChoices = [15, 25, 45, 60];

/// "24:59", or "1:00:00" from an hour on.
String clockLabel(int seconds) {
  final hours = seconds ~/ 3600, minutes = seconds % 3600 ~/ 60;
  final rest = '${minutes.toString().padLeft(2, '0')}:${(seconds % 60).toString().padLeft(2, '0')}';
  return hours > 0 ? '$hours:$rest' : rest;
}

/// "45 min", "1 h", "1 h 20 min"
String durationLabel(int minutes) {
  final hours = minutes ~/ 60, rest = minutes % 60;
  if (hours == 0) return '$rest min';
  return rest == 0 ? '$hours h' : '$hours h $rest min';
}

class FocusSession {
  /// [end] is a moment in milliseconds.
  const FocusSession({required this.end, required this.minutes});
  factory FocusSession.starting(DateTime now, int minutes) => FocusSession(end: now.millisecondsSinceEpoch + minutes * Duration.millisecondsPerMinute, minutes: minutes);

  final int end;
  final int minutes;

  int get _length => minutes * Duration.millisecondsPerMinute;
  int millisecondsLeft(DateTime now) => (end - now.millisecondsSinceEpoch).clamp(0, _length);

  /// Rounded up, so a session of 25 minutes starts at 25:00 and is over at 0:00.
  int secondsLeft(DateTime now) => (millisecondsLeft(now) + 999) ~/ 1000;
  bool isOver(DateTime now) => now.millisecondsSinceEpoch >= end;

  /// Whole minutes studied so far.
  int studied(DateTime now) => (_length - millisecondsLeft(now)) ~/ Duration.millisecondsPerMinute;

  /// The clock says it has not even started: somebody set it back.
  bool isAheadOf(DateTime now) => end - now.millisecondsSinceEpoch > _length;

  /// The same session with [left] milliseconds to go from [now].
  FocusSession withLeft(int left, DateTime now) => FocusSession(end: now.millisecondsSinceEpoch + left.clamp(0, _length), minutes: minutes);

  String encode() => '$end $minutes';

  /// Null for anything this app did not write.
  static FocusSession? decode(String text) {
    final parts = text.split(' ');
    if (parts.length != 2) return null;
    final end = int.tryParse(parts[0]), minutes = int.tryParse(parts[1]);
    return end == null || minutes == null || end <= 0 || end > 253402300799999 || minutes < 1 || minutes > 24 * 60 ? null : FocusSession(end: end, minutes: minutes);
  }
}
