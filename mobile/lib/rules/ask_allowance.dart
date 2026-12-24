// "38 questions left today". The server counts a student's questions by the day in India (UTC+5:30,
// no summer time), wherever the phone is. Pure Dart, unit-tested.
import 'exam.dart' show dateKey;

const _india = Duration(hours: 5, minutes: 30);

/// The server's day at [moment], as "YYYY-MM-DD".
String countingDay(DateTime moment) => dateKey(moment.toUtc().add(_india));

/// When the count starts again.
DateTime nextCount(DateTime moment) {
  final there = moment.toUtc().add(_india);
  return DateTime.utc(there.year, there.month, there.day + 1).subtract(_india);
}

/// A number learned on another day says nothing about today: null, like a number never learned.
int? stillTrue(int? left, {required String? learnedOn, required DateTime now}) => learnedOn == countingDay(now) ? left : null;

/// From this many on the line stands out.
const fewQuestions = 5;

/// [offset] is how far the phone's clock is from UTC. Only tests give it.
String questionsLeftText(int left, {required DateTime now, Duration? offset}) => switch (left) {
      <= 0 => 'No questions left today. They come back at ${_clock(nextCount(now), offset ?? now.timeZoneOffset)}.',
      1 => '1 question left today',
      _ => '$left questions left today',
    };

/// On the phone's own clock: midnight in India, and "19:30" for a student in London.
String _clock(DateTime moment, Duration offset) {
  final here = moment.toUtc().add(offset);
  if (here.hour == 0 && here.minute == 0) return 'midnight';
  return '${here.hour.toString().padLeft(2, '0')}:${here.minute.toString().padLeft(2, '0')}';
}
