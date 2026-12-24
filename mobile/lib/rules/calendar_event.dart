// An exam as an entry for the phone's calendar. Pure Dart, unit-tested. Opening the calendar's own
// "new event" screen happens in PhoneCalendar (core/phone_parts.dart).
import 'exam.dart';

class CalendarEvent {
  const CalendarEvent({required this.title, required this.begin, this.end, this.place, required this.allDay});
  final String title;
  final DateTime begin;

  /// Null when the exam has a start but no end: the calendar then takes its usual length.
  final DateTime? end;
  final String? place;
  final bool allDay;
}

/// Null for an exam without a date.
CalendarEvent? calendarEventFor(Exam exam) {
  final day = exam.day;
  if (day == null) return null;
  final title = '${exam.subject} exam';
  final start = exam.start;
  if (start == null) {
    // Android keeps whole days in world time, whatever the phone's time zone is.
    final begin = DateTime.utc(day.year, day.month, day.day);
    return CalendarEvent(title: title, begin: begin, end: DateTime.utc(day.year, day.month, day.day + 1), place: exam.venue, allDay: true);
  }
  final end = exam.end;
  return CalendarEvent(title: title, begin: _at(day, start), end: end == null ? null : _at(day, end), place: exam.venue, allDay: false);
}

DateTime _at(DateTime day, String time) => DateTime(day.year, day.month, day.day, int.parse(time.substring(0, 2)), int.parse(time.substring(3)));
