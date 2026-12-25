// The exam plan, and the study part of Today: ticking tasks here and there.
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/rules/sync_format.dart';

import 'support/sample_data.dart';
import 'support/study_phone.dart';

void main() {
  String task(int day, String rest) => '${dayFromToday(day)}|$rest';

  testWidgets('without a plan it says where they are made', (tester) async {
    final phone = StudyPhone();
    await phone.open(tester, '/plan');
    expect(find.text('No exam plan yet'), findsOneWidget);
  });

  testWidgets('shows today, what is left, and the progress', (tester) async {
    final phone = StudyPhone();
    addPlan(phone.store);
    await phone.open(tester, '/plan');
    expect(find.text('Physics'), findsOneWidget);
    expect(find.textContaining('5 days to the exam'), findsOneWidget);
    expect(find.textContaining('0 of 4', findRichText: true), findsOneWidget);
    expect(find.text('Learn Unit 2'), findsOneWidget);
    expect(find.text('Previous-year questions'), findsOneWidget);
    expect(find.text('Left from earlier days'), findsOneWidget);
    expect(find.text('Learn Unit 1'), findsOneWidget);
    expect(find.text('Revise everything'), findsNothing, reason: 'the coming days are folded');
    await tester.tap(find.text('Coming days'));
    await tester.pumpAndSettle();
    expect(find.text('Tomorrow'), findsOneWidget);
    expect(find.text('Revise everything'), findsOneWidget);
  });

  testWidgets('a tick is saved, taken back and saved again, and counts as study once', (tester) async {
    final phone = StudyPhone();
    addPlan(phone.store);
    await phone.open(tester, '/plan');
    final key = task(0, 'learn|Unit 2');
    for (final isDone in [true, false, true]) {
      await tester.tap(find.text('Learn Unit 2'));
      await tester.pumpAndSettle();
      expect(phone.study.isDone(planId, key), isDone);
    }
    expect(find.textContaining('1 of 4', findRichText: true), findsOneWidget);
    expect(phone.study.totals().reviewsToday, 1);
    expect(phone.store.dirtyItems().where((item) => item.kind == 'tick'), hasLength(1));
  });

  testWidgets('a task of an earlier day stays in its place after the tick, until the page is left', (tester) async {
    final phone = StudyPhone();
    addPlan(phone.store);
    await phone.open(tester, '/plan');
    await tester.tap(find.text('Learn Unit 1'));
    await tester.pumpAndSettle();
    expect(phone.study.isDone(planId, task(-1, 'learn|Unit 1')), isTrue);
    expect(find.text('Learn Unit 1'), findsOneWidget);
    phone.router.go('/today');
    await tester.pumpAndSettle();
    phone.router.go('/plan');
    await tester.pumpAndSettle();
    expect(find.text('Left from earlier days'), findsNothing);
  });

  testWidgets('a tick on the computer, and a plan deleted there, show while the page is open', (tester) async {
    final phone = StudyPhone();
    addPlan(phone.store);
    await phone.open(tester, '/plan');
    final tick = SyncTick(plan: planId, task: task(0, 'papers|'), done: true);
    phone.store.applyRemote([SyncItem(kind: 'tick', id: tick.id, updatedAt: SyncTime.text(DateTime.now().millisecondsSinceEpoch), body: tick.encode())]);
    await tester.pumpAndSettle();
    expect(find.textContaining('1 of 4', findRichText: true), findsOneWidget);
    phone.store
      ..markPushed(phone.store.dirtyItems())
      ..forgetSyncedElsewhere();
    await tester.pumpAndSettle();
    expect(find.text('No exam plan yet'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('likely questions are folded, and can be copied', (tester) async {
    final phone = StudyPhone(), copied = catchCopies(tester);
    addPlan(phone.store);
    await phone.open(tester, '/plan');
    expect(find.text('State the laws of motion.'), findsNothing);
    await tester.tap(find.text('Likely questions'));
    await tester.pumpAndSettle();
    expect(find.text('asked 3 times, 5 marks, 2023, 2024'), findsOneWidget);
    await tester.tap(find.byTooltip('Copy'));
    await tester.pumpAndSettle();
    expect(find.text('Copied'), findsOneWidget);
    expect(copied, ['State the laws of motion.']);
  });

  testWidgets('a plan of 400 days opens, and builds only what is near the screen', (tester) async {
    final phone = StudyPhone();
    addPlan(phone.store, days: [
      for (var i = -100; i < 300; i++) PlanDay(dayFromToday(i), const [PlanTask(PlanTaskKind.learn, 'Unit 1'), PlanTask(PlanTaskKind.papers)]),
    ]);
    await phone.open(tester, '/plan');
    expect(find.textContaining('of 800', findRichText: true), findsOneWidget);
    expect(tester.widgetList(find.byType(CheckboxListTile)).length, lessThan(60));
    expect(tester.takeException(), isNull);
  });

  testWidgets('fits with 200% text in the dark', (tester) async {
    final phone = StudyPhone();
    addPlan(phone.store, subject: 'A subject with quite a long name that goes on and on');
    await phone.open(tester, '/plan', brightness: Brightness.dark, textScale: 2, still: true);
    expect(tester.takeException(), isNull);
  });

  group('Today', () {
    testWidgets('has no study part when there is nothing to say', (tester) async {
      final phone = StudyPhone();
      await phone.open(tester, '/today');
      expect(find.text('Your study today'), findsNothing);
    });

    testWidgets('shows cards due and today\'s tasks, and a task is ticked right there', (tester) async {
      final phone = StudyPhone();
      addCard(phone.store, 1);
      addPlan(phone.store, days: [
        PlanDay(dayFromToday(0), [for (var i = 1; i <= 6; i++) PlanTask(PlanTaskKind.learn, 'Unit $i')]),
      ]);
      await phone.open(tester, '/today');
      expect(find.text('Your study today'), findsOneWidget);
      expect(find.text('1 card due'), findsOneWidget);
      expect(find.text('Learn Unit 4'), findsOneWidget);
      expect(find.text('Learn Unit 5'), findsNothing);
      expect(find.text('2 more on the plan'), findsOneWidget);
      await tester.ensureVisible(find.text('Learn Unit 1'));
      await tester.pumpAndSettle();
      await tester.tap(find.byType(Checkbox).first);
      await tester.pumpAndSettle();
      expect(phone.study.isDone(planId, task(0, 'learn|Unit 1')), isTrue);
      expect(phone.location, '/today');
      await tester.ensureVisible(find.text('Learn Unit 2'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Learn Unit 2'));
      await tester.pumpAndSettle();
      expect(phone.location, '/plan');
    });

    testWidgets('a lost streak is not mentioned', (tester) async {
      final phone = StudyPhone();
      final now = DateTime.now();
      phone.clock = DateTime(now.year, now.month, now.day - 4, 12);
      phone.study.countReview();
      phone.clock = null;
      await phone.open(tester, '/today');
      expect(find.textContaining('in a row'), findsNothing);
      expect(find.text('Your study today'), findsNothing);
    });
  });
}
