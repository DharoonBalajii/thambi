import 'dart:convert';
import 'dart:io';
import 'dart:math';

import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/fsrs.dart';
import 'package:thambi_phone/rules/sync_format.dart';

// The same files, the same expected values as on the Mac, on Windows and on the server.
Map<String, Object?> fixture(String name) => jsonDecode(File('../Tests/fixtures/sync/$name.json').readAsStringSync()) as Map<String, Object?>;
List<Map<String, Object?>> rows(Object? list) => (list as List).cast<Map<String, Object?>>();

/// Reads a body of any kind and writes it again. Null when it does not fit.
String? rewritten(String kind, String id, String body) => switch (kind) {
      'card' => SyncCard.decode(id, body)?.encode(),
      'plan' => SyncPlan.decode(id, body)?.encode(),
      'tick' => SyncTick.decode(id, body)?.encode(),
      'day' => SyncDay.decode(id, body)?.encode(),
      'scan_page' => SyncScanPage.decode(id, body)?.encode(),
      'exam' => SyncExam.decode(id, body)?.encode(),
      _ => null,
    };

void main() {
  final items = rows(fixture('items')['items']);
  Map<String, Object?> named(String name) => items.firstWhere((row) => row['name'] == name);
  String bodyOf(String name) => named(name)['body'] as String;

  group('times and days', () {
    test('are written with three decimals and read whatever a device wrote', () {
      final stamps = fixture('stamps');
      for (final row in rows(stamps['write'])) {
        expect(SyncTime.text(row['unix_ms'] as int), row['text']);
        expect(SyncTime.milliseconds(row['text'] as String), row['unix_ms']);
      }
      for (final row in rows(stamps['read'])) {
        expect(SyncTime.milliseconds(row['text'] as String), row['unix_ms'], reason: '${row['text']}');
      }
    });

    test('what is not a time is not read as one', () {
      for (final text in [
        '2026-02-30T10:00:00Z',
        '2026-12-24T24:00:00Z',
        '2026-12-24T10:60:00Z',
        '2026-12-24T10:00:00',
        '2026-12-24T10:00:00.Z',
        '2026-12-24 10:00:00Z',
        '2026-12-24T10:00:00+0530',
        '2026-12-24T10:00:00Zz',
        '0000-01-01T00:00:00Z',
        '２０２６-12-24T10:00:00Z',
      ]) {
        expect(SyncTime.milliseconds(text), isNull, reason: text);
      }
      expect(SyncTime.milliseconds('1969-12-31T23:59:59.999Z'), -1);
      expect(SyncTime.text(-1), '1969-12-31T23:59:59.999Z');
      expect(SyncTime.text(1 << 62), '9999-12-31T23:59:59.999Z');
      expect(SyncTime.milliseconds('2028-02-29T00:00:00.5Z'), SyncTime.milliseconds('2028-02-29T00:00:00.500Z'));
    });

    test('days in a row, across a year and a leap day', () {
      expect(SyncDate.number('2027-01-01')! - SyncDate.number('2026-12-31')!, 1);
      expect(SyncDate.number('2028-03-01')! - SyncDate.number('2028-02-28')!, 2);
      expect(SyncDate.number('2027-02-29'), isNull);
      expect(SyncDate.number('1999-12-31'), isNull);
    });
  });

  group('ids and text', () {
    test('a tick has the same id on every device', () {
      for (final row in rows(fixture('ticks')['ticks'])) {
        final task = PlanTask(PlanTaskKind.values.byName(row['kind'] as String), row['unit'] as String?).on(row['day'] as String);
        final tick = SyncTick(plan: row['plan'] as String, task: task, done: true);
        expect(task, row['task']);
        expect(tick.id, row['id']);
        expect(SyncTick.decode(tick.id, tick.encode())?.task, task);
      }
    });

    test('ids', () {
      expect(SyncId.isValid('plan-_9'), isTrue);
      for (final id in ['', 'a b', 'é', 'a' * 65]) {
        expect(SyncId.isValid(id), isFalse, reason: id);
      }
      expect(SyncId.isUuid('3f2504e0-4f89-41d3-9a0c-0305e82c3301'), isTrue);
      expect(SyncId.isUuid('3F2504E0-4F89-41D3-9A0C-0305E82C3301'), isFalse);
      expect(SyncId.isDevice(SyncId.newDevice(Random(1))), isTrue);
      expect(SyncId.isDevice('K3V9X2AB'), isFalse);
      expect(SyncId.page('ab', 3), 'ab-03');
      expect(SyncId.page('ab', 12), 'ab-12');
      expect(SyncId.day('2026-12-24', 'k3v9x2ab'), 'd-20261224-k3v9x2ab');
      expect(SyncKind.values.map((kind) => kind.code), ['exam', 'plan', 'tick', 'card', 'day', 'document', 'scan_page', 'reading_pos']);
    });

    test('text and numbers are written the way the computers write them', () {
      expect(SyncText.quoted('a"b\\c\n\t\r\b\f\u0001/é😀'), r'"a\"b\\c\n\t\r\b\f\u0001/é😀"');
      for (final (value, text) in [(3.7145, '3.7145'), (0.0, '0'), (14.808100506, '14.808101'), (40000.0, '40000'), (0.0000004, '0'), (-0.0000004, '0'), (-1.5, '-1.5'), (0.1 + 0.2, '0.3'), (double.infinity, '0'), (double.nan, '0')]) {
        expect(SyncText.number(value), text);
      }
      expect(SyncText.cut('ab😀c', 3), 'ab');
      expect(SyncText.cut('ab😀c', 4), 'ab😀');
      expect(SyncText.cut('ab', 2), 'ab');
    });
  });

  group('bodies', () {
    for (final row in items) {
      test('${row['name']}', () {
        final kind = row['kind'] as String, id = row['id'] as String, body = row['body'] as String;
        final again = rewritten(kind, id, body);
        expect(again != null, row['ok']);
        if (again != null) expect(rewritten(kind, id, again), again);
        if (row['topics'] != null) {
          final expected = jsonEncode(row['topics']);
          expect(jsonEncode(SyncExam.decode(id, body)!.topics), expected);
          expect(jsonEncode(SyncExam.decode(id, again!)!.topics), expected);
        }
      });
    }

    test('are written with their fields in the order of the examples', () {
      for (final name in ['a reviewed card', 'a new card in Tamil, no source, no last review', 'a plan', 'a plan with no questions', 'a tick', 'a tick taken back', 'a study day', 'a scanned page', 'a scanned page with no subject']) {
        final row = named(name);
        expect(rewritten(row['kind'] as String, row['id'] as String, bodyOf(name)), bodyOf(name), reason: name);
      }
    });

    test('of another version, or under another id, are left alone', () {
      const id = '3f2504e0-4f89-41d3-9a0c-0305e82c3301';
      expect(SyncCard.decode(id, bodyOf('a reviewed card').replaceFirst('"v":1', '"v":2')), isNull);
      expect(SyncCard.decode(id.toUpperCase(), bodyOf('a reviewed card')), isNull);
      for (final body in ['', 'null', '5', '{', '{"v":true}', '[' * 5000]) {
        expect(SyncCard.decode(id, body), isNull, reason: body.length > 20 ? 'a deep list' : body);
      }
    });

    test('an exam keeps what this version does not know, and nothing that is too deep', () {
      final exam = SyncExam.decode('e', bodyOf('an exam with its syllabus'))!;
      expect(exam.others.keys.toList()..sort(), ['end', 'reminders', 'start', 'venue']);
      expect(exam.others['reminders'], '["d7","d1"]');
      expect(exam.topics.first.done, isTrue);
      expect(SyncExam.decode('e', '{"subject":"DBMS","date":"2027-01-10","x":${'[' * 600}${']' * 600}}'), isNull);
    });

    test('a syllabus is cut on the way out too', () {
      final topics = [const SyncTopic(' '), for (var i = 2; i <= 70; i++) SyncTopic(' $i ${'x' * 130}', done: i == 2)];
      final read = SyncExam.decode('e', SyncExam(id: 'e', subject: 'DBMS', date: '2027-01-10', topics: topics).encode())!;
      expect(read.topics, hasLength(60));
      expect(read.topics.first.done, isTrue);
      expect(read.topics.every((topic) => topic.text.length == 120), isTrue);
    });

    test('a card that is empty or too long says so', () {
      final card = SyncCard.decode('3f2504e0-4f89-41d3-9a0c-0305e82c3301', bodyOf('a reviewed card'))!;
      expect(card.fits, isTrue);
      expect(SyncCard(id: card.id, front: ' ', back: 'b', created: 0, due: 0).fits, isFalse);
      expect(SyncCard(id: card.id, front: 'க' * 2001, back: 'b', created: 0, due: 0).fits, isFalse);
    });

    test('task names', () {
      expect(SyncTick.isTask('2026-12-24|learn|A|B'), isTrue);
      expect(SyncTick.isTask('2026-12-24|papers|'), isTrue);
      for (final task in ['2026-12-24|sleep|A', '2026-12-24|learn', '24|learn|A', '2026-12-24|learn| ', '2026-12-24|learn|${'u' * 81}']) {
        expect(SyncTick.isTask(task), isFalse, reason: task);
      }
    });
  });

  test('study days of all devices are added up', () {
    for (final row in rows(fixture('days')['cases'])) {
      final days = rows(row['rows']).map((day) => SyncDay(day: day['day'] as String, device: day['device'] as String, reviews: day['reviews'] as int, minutes: day['minutes'] as int));
      final totals = SyncDay.totals(days, row['today'] as String);
      expect([totals.reviewsToday, totals.minutesToday, totals.streak, totals.longest], [row['reviewsToday'], row['minutesToday'], row['streak'], row['longest']], reason: '${row['name']}');
    }
  });

  test('a day never goes below nothing or above a day', () {
    const day = SyncDay(day: '2026-12-24', device: 'k3v9x2ab', reviews: 1, minutes: 1430);
    expect(day.adding(reviews: 1).reviews, 2);
    expect(day.adding(reviews: -2).reviews, 0);
    expect(day.adding(minutes: 25).minutes, 1440);
    expect(SyncDay.decode(day.id, day.adding(minutes: 25).encode())?.minutes, 1440);
  });

  test('notes get their title as a heading, and lose it again', () {
    for (final row in rows(fixture('notes')['cases'])) {
      final title = row['title'] as String, file = row['file'] as String, document = row['document'] as String;
      expect(SyncNotes.document(title: title, file: file), document);
      expect(SyncNotes.file(title: title, document: document), file);
    }
    expect(SyncNotes.file(title: 'A', document: '# A\n\n# B\n'), '# A\n\n# B\n');
    expect(SyncNotes.heading('\n #tag\nx'), isNull);
    expect(SyncNotes.heading('  ### Cells  \nx'), 'Cells');
    expect(SyncNotes.heading('####### x'), isNull);
    expect(SyncNotes.heading('# \nx'), isNull);
    // A letter's own mark at the start of the heading does not swallow the space before it.
    expect(SyncNotes.heading('# \u0301x'), '\u0301x');
    expect(SyncNotes.heading('\u00A0# Cells'), 'Cells');
  });

  test('a scanned page is a JPEG and nothing else', () {
    String page(String data) => SyncScanPage(scan: 'a' * 32, page: 1, pages: 1, title: 't', data: data).encode();
    final id = '${'a' * 32}-01';
    for (final data in ['/9j/', '/9j/AAA=', '/9j/AA==', '/9j/+/09azAZ', '/9j/${'A' * 200000}']) {
      expect(SyncScanPage.decode(id, page(data))?.data, data);
    }
    for (final data in ['/9j/A', '/9j/A===', '/9j/A=AA', '/9j/AA.A', '/9j/AA A', 'iVBORw0K']) {
      expect(SyncScanPage.decode(id, page(data)), isNull, reason: data);
    }
  });

  group('the schedule', () {
    for (final sequence in rows(fixture('card-schedule')['sequences'])) {
      test('${sequence['name']}', () {
        var card = const SyncCard(id: '3f2504e0-4f89-41d3-9a0c-0305e82c3301', front: 'f', back: 'b', created: 0, due: 0);
        for (final review in rows(sequence['reviews'])) {
          final at = DateTime.fromMillisecondsSinceEpoch(SyncTime.milliseconds(review['at'] as String)!);
          final rating = StudyRating.values.firstWhere((rating) => rating.value == review['rating']);
          expect([for (final rating in StudyRating.values) Fsrs.scheduledDays(card, rating, at)], review['days_before']);
          expect([for (final rating in StudyRating.values) Fsrs.label(card, rating, at)], review['labels_before']);
          card = Fsrs.review(card, rating, at);
          expect(card.stability, closeTo(review['stability'] as num, 1e-6));
          expect(card.difficulty, closeTo(review['difficulty'] as num, 1e-6));
          expect(SyncTime.text(card.due), review['due']);
          expect(card.lastReview, at.millisecondsSinceEpoch);
          expect([card.state.code, card.reviews, card.lapses], [review['state'], review['reviews'], review['lapses']]);
          // What the other devices get is what this one has.
          expect(SyncCard.decode(card.id, card.encode())?.due, card.due);
        }
      });
    }

    test('a clock that went back, and a card as stable as they come', () {
      final now = DateTime.utc(2026, 11, 17, 9);
      final card = Fsrs.review(const SyncCard(id: 'a', front: 'f', back: 'b', created: 0, due: 0), StudyRating.good, now);
      final earlier = Fsrs.review(card, StudyRating.good, now.subtract(const Duration(days: 3)));
      expect(earlier.stability, greaterThanOrEqualTo(card.stability));
      final veteran = card.scheduled(state: CardState.review, stability: 40000, difficulty: 1, due: 0, lastReview: 0, reviews: 9, lapses: 0);
      expect(Fsrs.scheduledDays(veteran, StudyRating.good, now), Fsrs.maximumIntervalDays);
      expect(Fsrs.label(veteran, StudyRating.good, now), '3.0 yr');
      expect(Fsrs.intervalDays(7), closeTo(7, 1e-9));
      expect(Fsrs.retrievability(elapsedDays: 7, stability: 7), closeTo(0.9, 1e-9));
    });
  });
}
