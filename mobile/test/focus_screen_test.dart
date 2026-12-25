// The focus timer's page, also after Thambi was closed, and the daily reminder in Settings.
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/study_focus.dart';
import 'package:thambi_phone/core/study_store.dart';

import 'support/study_phone.dart';

void main() {
  late DateTime clock;
  setUp(() => clock = DateTime(2026, 11, 25, 20));

  Future<void> press(WidgetTester tester, String text) async {
    await tester.tap(find.text(text));
    await tester.pumpAndSettle();
  }

  testWidgets('a session counts down, and its minutes count at the end', (tester) async {
    final phone = StudyPhone()..clock = clock;
    await phone.open(tester, '/focus');
    await press(tester, '15 min');
    expect(phone.app.settings.focusMinutes, 15);
    await press(tester, 'Start');
    expect(find.text('15:00'), findsOneWidget);
    expect(phone.notices.planned.keys, [focusNotice]);

    phone.clock = clock.add(const Duration(minutes: 5));
    await tester.pump(const Duration(seconds: 1));
    expect(find.text('10:00'), findsOneWidget);

    phone.clock = clock.add(const Duration(minutes: 15));
    await tester.pump(const Duration(seconds: 1));
    await tester.pumpAndSettle();
    expect(find.text('15 minutes done. Take a short break.'), findsOneWidget);
    expect(find.text('15 min today'), findsOneWidget);
    expect(find.text('Start'), findsOneWidget);
    expect(phone.study.totals().minutesToday, 15);
  });

  testWidgets('stopping early counts whole minutes', (tester) async {
    final phone = StudyPhone()..clock = clock;
    await phone.open(tester, '/focus');
    await press(tester, 'Start');
    phone.clock = clock.add(const Duration(minutes: 7, seconds: 40));
    await press(tester, 'Stop');
    expect(find.text('7 minutes counted.'), findsOneWidget);
    expect(phone.study.totals().minutesToday, 7);
    expect(phone.notices.planned, isEmpty);
  });

  testWidgets('goes on after Thambi was closed', (tester) async {
    final phone = StudyPhone();
    StudyFocus(StudyStore(phone.store, now: () => clock), FakeNotices()).start(25);
    phone.clock = clock.add(const Duration(minutes: 9));
    await phone.open(tester, '/focus');
    expect(find.text('16:00'), findsOneWidget);
  });

  testWidgets('one that ended while Thambi was closed is counted once', (tester) async {
    final phone = StudyPhone();
    StudyFocus(StudyStore(phone.store, now: () => clock), FakeNotices()).start(25);
    phone.clock = clock.add(const Duration(hours: 2));
    await phone.open(tester, '/focus');
    expect(find.text('25 minutes done. Take a short break.'), findsOneWidget);
    expect(phone.study.totals().minutesToday, 25);
    phone.router.go('/today');
    await tester.pumpAndSettle();
    phone.router.go('/focus');
    await tester.pumpAndSettle();
    expect(find.textContaining('Take a short break'), findsNothing);
    expect(phone.study.totals().minutesToday, 25);
  });

  testWidgets('asks for notifications only when the student presses', (tester) async {
    final phone = StudyPhone(allowed: false)..clock = clock;
    await phone.open(tester, '/focus');
    await press(tester, 'Start');
    expect(find.text('Thambi can tell you when the time is up.'), findsOneWidget);
    expect(phone.notices.planned, isEmpty);
    phone.notices.allowed = true;
    await press(tester, 'Allow');
    expect(phone.notices.planned.keys, [focusNotice]);
    expect(find.text('Thambi can tell you when the time is up.'), findsNothing);
  });

  testWidgets('fits with 200% text in the dark, without animations', (tester) async {
    final phone = StudyPhone(allowed: false)..clock = clock;
    await phone.open(tester, '/focus', brightness: Brightness.dark, textScale: 2, still: true);
    expect(tester.takeException(), isNull);
    await press(tester, 'Start');
    expect(find.text('25:00'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  group('the daily reminder in Settings', () {
    Future<void> turn(WidgetTester tester) async {
      await tester.ensureVisible(find.text('Remind me to study'));
      await tester.pumpAndSettle();
      await press(tester, 'Remind me to study');
    }

    testWidgets('is on once Android allows it, and shows its time', (tester) async {
      final phone = StudyPhone();
      await phone.open(tester, '/settings');
      await turn(tester);
      expect(phone.app.settings.studyReminder, '19:00');
      expect(find.text('Time'), findsOneWidget);
      await turn(tester);
      expect(phone.app.settings.studyReminder, '');
    });

    testWidgets('goes back off when Android refuses, and says where to allow it', (tester) async {
      final phone = StudyPhone(allowed: false);
      await phone.open(tester, '/settings');
      await turn(tester);
      expect(phone.app.settings.studyReminder, '');
      expect(find.text('Android does not let Thambi show notifications.'), findsOneWidget);
    });
  });
}
