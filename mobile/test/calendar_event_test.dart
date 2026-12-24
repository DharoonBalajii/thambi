// An exam as an entry for the phone's calendar.
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/calendar_event.dart';
import 'package:thambi_phone/rules/exam.dart';

void main() {
  test('an exam with times fills in both, in the phone\'s own time', () {
    final event = calendarEventFor(Exam(id: 'a', subject: 'Physics', date: '2027-03-15', start: '09:30', end: '12:30', venue: 'Hall A'))!;
    expect(event.title, 'Physics exam');
    expect(event.begin, DateTime(2027, 3, 15, 9, 30));
    expect(event.end, DateTime(2027, 3, 15, 12, 30));
    expect(event.place, 'Hall A');
    expect(event.allDay, isFalse);
  });

  test('a start without an end leaves the length to the calendar', () {
    final event = calendarEventFor(Exam(id: 'a', subject: 'Physics', date: '2027-03-15', start: '09:30'))!;
    expect(event.end, isNull);
    expect(event.place, isNull);
  });

  test('a day without a time is all day, in world time, also at the end of a month', () {
    final event = calendarEventFor(Exam(id: 'a', subject: 'Physics', date: '2027-03-31'))!;
    expect(event.allDay, isTrue);
    expect(event.begin, DateTime.utc(2027, 3, 31));
    expect(event.end, DateTime.utc(2027, 4, 1));
  });

  test('no date, no entry', () {
    expect(calendarEventFor(Exam(id: 'a', subject: 'Physics', date: null)), isNull);
  });
}
