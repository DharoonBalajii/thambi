// The syllabus list of an exam: its limits (the same as the server's), adding lines, and that no
// edit and no timetable read again loses it.
import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/exam.dart';

void main() {
  const topics = [ExamTopic('Motion', done: true), ExamTopic('Waves')];
  final saved = Exam(id: 'a', subject: 'Physics', date: '2027-03-15', code: 'PH1', start: '09:30', end: '12:30', venue: 'Hall A', reminders: const ['d1'], topics: topics);

  test('topics are saved and read back', () {
    final body = jsonEncode(saved.toJson());
    expect(body, contains('"topics":[{"text":"Motion","done":true},{"text":"Waves","done":false}]'));
    expect(Exam.fromStored('a', body)!.topics, topics);
    expect(Exam(id: 'b', subject: 'Art', date: '2027-03-15').toJson().containsKey('topics'), isFalse);
  });

  test('what another device wrote is cleaned like the server does it', () {
    Exam read(Object? raw) => Exam.fromStored('a', jsonEncode({'subject': 'Physics', 'date': '2027-03-15', 'topics': raw}))!;
    expect(read('Motion').topics, isEmpty);
    expect(read(null).topics, isEmpty);
    expect(read(['Motion', 4, null, {'text': 4}, {'text': '  \n '}, {'text': ' Wave\nmotion ', 'done': 'yes'}]).topics, [const ExamTopic('Wave motion')]);
    expect(read([{'text': 'x' * 500, 'done': true}]).topics.single.text, hasLength(maxTopicLength));
    expect(read([for (var i = 0; i < 100; i++) {'text': 'Topic $i'}]).topics, hasLength(maxTopics));
  });

  test('a change keeps the topics', () {
    expect(saved.copyWith(subject: 'Applied Physics').topics, topics);
    expect(saved.copyWith(topics: const []).topics, isEmpty);
  });

  test('a change does not take away what this app does not show', () {
    final read = Exam.fromStored('a', '{"subject":"Physics","date":"2027-03-15","notes":"Bring a ruler","time_zone":"Asia/Kolkata","other":"x"}')!;
    for (final changed in [read.copyWith(topics: topics), read.updatedFrom(Exam(id: 'new', subject: 'Physics', date: '2027-03-15'))]) {
      final json = changed.toJson();
      expect((json['notes'], json['time_zone'], json['other']), ('Bring a ruler', 'Asia/Kolkata', null));
    }
    expect(Exam.fromStored('a', '{"subject":"Physics","date":"2027-03-15","notes":4}')!.others, isEmpty);
  });

  test('a timetable read again keeps what it does not show', () {
    final again = saved.updatedFrom(Exam(id: 'new', subject: 'Physics', date: '2027-03-16'));
    expect(again.id, 'a');
    expect(again.date, '2027-03-16');
    expect((again.code, again.start, again.end, again.venue), ('PH1', '09:30', '12:30', 'Hall A'));
    expect(again.reminders, ['d1']);
    expect(again.topics, topics);

    final moved = saved.updatedFrom(Exam(id: 'new', subject: 'Physics', date: '2027-03-15', start: '14:00', venue: 'Hall B'));
    expect((moved.start, moved.end, moved.venue), ('14:00', null, 'Hall B'));
    expect(saved.updatedFrom(Exam(id: 'new', subject: 'Physics', date: '2027-03-15', start: '09:30')).end, '12:30');
  });

  test('pasted lines become topics without their bullets and numbers', () {
    expect(topicsFromText('- Motion\n\n * Waves \n1. Heat\n(2) Light\r\n•  Sound\n3D geometry\n2 body problem\n'),
        const [ExamTopic('Motion'), ExamTopic('Waves'), ExamTopic('Heat'), ExamTopic('Light'), ExamTopic('Sound'), ExamTopic('3D geometry'), ExamTopic('2 body problem')]);
    expect(topicsFromText(' \n '), isEmpty);
  });

  test('adding leaves out what is there already, and says what did not fit', () {
    final (more, left) = addTopics(topics, topicsFromText('waves\nHeat\nheat'));
    expect(more, [...topics, const ExamTopic('Heat')]);
    expect(left, 0);
    final (full, over) = addTopics(topics, [for (var i = 0; i < 70; i++) ExamTopic('Topic $i')]);
    expect(full, hasLength(maxTopics));
    expect(over, 12);
  });
}
