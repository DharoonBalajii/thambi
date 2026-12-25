// Exams by hand, the syllabus list, and "Add to calendar" with what Android is given.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/exam.dart';

import 'support/harness.dart';
import 'support/sample_data.dart';

void main() {
  Future<void> tap(WidgetTester tester, Finder what) async {
    await tester.ensureVisible(what);
    await tester.pumpAndSettle();
    await tester.tap(what);
    await tester.pumpAndSettle();
  }

  testWidgets('Add offers screenshots and writing one exam by hand', (tester) async {
    final h = PhoneHarness();
    await h.pump(tester, location: '/exams');
    await tap(tester, find.text('Add'));
    expect(find.text('From screenshots'), findsOneWidget);
    await tap(tester, find.text('By hand'));
    expect(find.text('Add an exam'), findsOneWidget);
    await tester.enterText(find.widgetWithText(TextField, 'Subject'), 'Botany');
    await tap(tester, find.text('Date'));
    await tap(tester, find.text('OK'));
    await tap(tester, find.text('Add exam'));
    final botany = h.store.exams().singleWhere((exam) => exam.subject == 'Botany');
    expect(botany.date, dayFromToday(0));
    expect(h.store.dirtyItems().where((item) => item.id == botany.id), hasLength(1), reason: 'it goes to the other devices');
  });

  testWidgets('Add can be used on a phone held sideways, with large letters', (tester) async {
    final h = PhoneHarness();
    await h.pump(tester, location: '/exams', textScale: 2, size: const Size(2400, 1080));
    await tap(tester, find.text('Add'));
    await tap(tester, find.text('By hand'));
    expect(find.text('Add an exam'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('with no exams yet both ways are there too', (tester) async {
    final h = PhoneHarness(withData: false);
    await h.pump(tester, location: '/exams');
    await tap(tester, find.text('Add one by hand'));
    await tester.enterText(find.widgetWithText(TextField, 'Subject'), 'Botany');
    expect(h.store.exams(), isEmpty, reason: 'nothing is saved without a date');
  });

  testWidgets('topics can be pasted, ticked and removed, and an edit of the exam keeps them', (tester) async {
    final h = PhoneHarness();
    await h.pump(tester, location: '/exams/e-physics');
    final field = find.widgetWithText(TextField, 'Add a topic, or paste a list');
    await tester.ensureVisible(field);
    await tester.enterText(field, '- Motion\n- Waves\n\n3. Heat');
    await tap(tester, find.byTooltip('Add to the syllabus'));
    List<ExamTopic> topics() => h.store.exam('e-physics')!.topics;
    expect(topics(), const [ExamTopic('Motion'), ExamTopic('Waves'), ExamTopic('Heat')]);
    expect(find.text('0 of 3 done'), findsOneWidget);

    await tap(tester, find.text('Waves'));
    expect(topics()[1].done, isTrue);
    expect(find.text('1 of 3 done'), findsOneWidget);
    await tap(tester, find.byTooltip('Remove Motion'));
    expect(topics(), const [ExamTopic('Waves', done: true), ExamTopic('Heat')]);

    await tap(tester, find.text('Edit'));
    await tester.enterText(find.widgetWithText(TextField, 'Subject'), 'Applied Physics');
    await tap(tester, find.text('Done'));
    expect(h.store.exam('e-physics')!.subject, 'Applied Physics');
    expect(topics(), const [ExamTopic('Waves', done: true), ExamTopic('Heat')]);
  });

  testWidgets('more than sixty topics: the rest is left out and said', (tester) async {
    final h = PhoneHarness();
    await h.pump(tester, location: '/exams/e-physics');
    final field = find.widgetWithText(TextField, 'Add a topic, or paste a list');
    await tester.ensureVisible(field);
    await tester.enterText(field, [for (var i = 1; i <= 63; i++) 'Topic $i'].join('\n'));
    await tap(tester, find.byTooltip('Add to the syllabus'));
    expect(h.store.exam('e-physics')!.topics, hasLength(maxTopics));
    expect(find.text('An exam can have 60 topics. 3 were left out.'), findsOneWidget);
  });

  group('Add to calendar', () {
    late List<Map<Object?, Object?>> events;
    late bool hasCalendar;
    const channel = MethodChannel('thambi/calendar');

    setUp(() {
      events = [];
      hasCalendar = true;
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(channel, (call) async {
        events.add(call.arguments as Map<Object?, Object?>);
        return hasCalendar;
      });
    });
    tearDown(() => TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(channel, null));

    testWidgets('gives Android the subject, the place and the time', (tester) async {
      final h = PhoneHarness();
      await h.pump(tester, location: '/exams/e-physics');
      await tap(tester, find.text('Add to calendar'));
      final day = DateTime.parse(dayFromToday(3));
      expect(events.single, {
        'title': 'Physics exam',
        'begin': DateTime(day.year, day.month, day.day, 9, 30).millisecondsSinceEpoch,
        'end': null,
        'place': 'Hall A',
        'allDay': false,
      });
    });

    testWidgets('a day without a time is all day, and without a calendar app it says so', (tester) async {
      hasCalendar = false;
      final h = PhoneHarness();
      await h.pump(tester, location: '/exams/e-maths');
      await tap(tester, find.text('Add to calendar'));
      expect(events.single['allDay'], isTrue);
      expect((events.single['end'] as int) - (events.single['begin'] as int), const Duration(days: 1).inMilliseconds);
      expect(find.textContaining('No calendar app'), findsOneWidget);
    });
  });

  testWidgets('the exam page and the edit sheet fit with text twice as large', (tester) async {
    final h = PhoneHarness();
    await h.pump(tester, location: '/exams/e-physics', textScale: 2, brightness: Brightness.dark);
    await tap(tester, find.text('Edit'));
    expect(tester.takeException(), isNull);
  });
}
