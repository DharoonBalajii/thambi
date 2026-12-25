// What Android shows for Thambi: the study reminders planned ahead and the home screen widget. Both
// follow the cards, and nothing is left of them after signing out or deleting.
import 'package:flutter/services.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/session.dart';
import 'package:thambi_phone/core/study_focus.dart';
import 'package:thambi_phone/core/study_reminder.dart';
import 'package:thambi_phone/core/study_upkeep.dart';
import 'package:thambi_phone/rules/fsrs.dart';

import 'support/fake_cloud.dart';
import 'support/sample_data.dart';
import 'support/study_phone.dart';

void main() {
  late List<MethodCall> widgetCalls;
  setUp(() {
    FlutterSecureStorage.setMockInitialValues({});
    widgetCalls = [];
  });

  /// Started and signed in, with sync off: what is tested here is not the syncing.
  Future<(StudyPhone, StudyUpkeep)> start(WidgetTester tester, {ThambiApi? api}) async {
    const channel = MethodChannel('thambi/widget');
    tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(channel, (call) async {
      widgetCalls.add(call);
      return null;
    });
    addTearDown(() => tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(channel, null));
    final phone = StudyPhone();
    phone.app.settings.syncOn = false;
    await phone.app.start();
    phone.app
      ..session = const Session(token: 'thb_phone', name: 'asha', deviceId: 1, server: 'https://api.dhelix.site')
      ..api = api;
    final upkeep = StudyUpkeep(phone.app)..start();
    addTearDown(upkeep.dispose);
    await tester.pump();
    return (phone, upkeep);
  }

  Map<Object?, Object?> shown() => widgetCalls.lastWhere((call) => call.method == 'update').arguments as Map<Object?, Object?>;

  testWidgets('reminders follow the cards a few seconds after the last change', (tester) async {
    final (phone, _) = await start(tester);
    // Noon today, whatever the time is while this runs.
    final now = DateTime.now();
    phone.clock = DateTime(now.year, now.month, now.day, 12);
    phone.app.settings.studyReminder = '19:00';
    await tester.pump();
    expect(phone.notices.planned, isEmpty, reason: 'nothing is due');

    addCard(phone.store, 1, subject: 'Physics', dueIn: const Duration(days: -2));
    await tester.pump(const Duration(seconds: 2));
    expect(phone.notices.planned, isEmpty);
    addCard(phone.store, 2, subject: 'Physics', dueIn: const Duration(days: -2));
    await tester.pump(const Duration(seconds: 2));
    expect(phone.notices.planned, isEmpty, reason: 'it waits for the last change');
    await tester.pump(const Duration(seconds: 1));
    expect(phone.notices.planned.keys, reminderNotices);
    expect(phone.notices.planned[900]!.at, DateTime(now.year, now.month, now.day, 19));
    for (final notice in phone.notices.planned.values) {
      expect((notice.title, notice.body, notice.location), ('Time to study', '2 cards to review.', '/practice'));
    }

    phone.app.settings.studyReminder = '07:30';
    await tester.pump();
    expect(phone.notices.planned[900]!.at, DateTime(now.year, now.month, now.day + 1, 7, 30));
    final changes = phone.notices.changes;
    phone.store.put('document', 'd-1', '# A note');
    await tester.pump(StudyUpkeep.wait);
    expect(phone.notices.changes, changes, reason: 'the same plan is not made twice');

    phone.app.settings.studyReminder = '';
    await tester.pump();
    expect(phone.notices.planned, isEmpty);
  });

  testWidgets('back in the app everything is planned again, and leaving does not wait', (tester) async {
    final (phone, upkeep) = await start(tester);
    phone.app.settings.studyReminder = '19:00';
    addCard(phone.store, 1);
    upkeep.left();
    await tester.pump();
    expect(phone.notices.planned, isNotEmpty);
    // Android forgot them.
    phone.notices.planned.clear();
    upkeep.back();
    await tester.pump();
    expect(phone.notices.planned, isNotEmpty);
  });

  testWidgets('the widget has the next exam and the due times; with the app lock on no subject', (tester) async {
    final (phone, _) = await start(tester);
    loadSampleData(phone.store);
    addCard(phone.store, 2, dueIn: const Duration(days: 2));
    final first = addCard(phone.store, 1);
    await tester.pump(StudyUpkeep.wait);
    expect((shown()['exam'], shown()['examDay']), ('Physics', dayFromToday(3)));
    expect(shown()['due'], hasLength(2));
    expect((shown()['due'] as List).first, first.due);

    phone.study.rate(first.id, StudyRating.good);
    await tester.pump(StudyUpkeep.wait);
    expect((shown()['due'] as List).first, isNot(first.due));

    phone.app.settings.appLock = true;
    await tester.pump();
    expect((shown()['exam'], shown()['examDay']), ('Next exam', dayFromToday(3)));
  });

  testWidgets('signing out takes back every reminder and the end of a focus session', (tester) async {
    final (phone, _) = await start(tester);
    phone.app.settings.studyReminder = '19:00';
    addCard(phone.store, 1);
    phone.app.focus.start(25);
    await tester.pump(StudyUpkeep.wait);
    expect(phone.notices.planned.keys, containsAll([900, focusNotice]));
    await phone.app.signOut();
    await tester.pump();
    expect(phone.notices.planned, isEmpty);
    expect(phone.app.focus.session, isNull);
    await tester.pump(StudyUpkeep.wait);
    expect(phone.notices.planned, isEmpty);
    expect(widgetCalls.last.method, 'clear', reason: 'nothing is written into the empty widget again');
  });

  for (final (name, delete) in [
    ('synced data', (StudyApp app) => app.deleteSynced()),
    ('the account', (StudyApp app) => app.deleteAccount()),
  ]) {
    testWidgets('deleting $name takes them back too, and not when it failed', (tester) async {
      final cloud = FakeCloud()..offline = true;
      final (phone, _) = await start(tester, api: ThambiApi(token: 'thb_phone', client: cloud.client()));
      phone.app.settings.studyReminder = '19:00';
      addCard(phone.store, 1);
      phone.app.focus.start(25);
      await tester.pump(StudyUpkeep.wait);
      await expectLater(delete(phone.app), throwsA(anything));
      await tester.pump();
      expect(phone.notices.planned.keys, containsAll([900, focusNotice]));

      cloud.offline = false;
      await delete(phone.app);
      await tester.pump();
      expect(phone.notices.planned, isEmpty);
      expect(phone.app.focus.session, isNull);
      await tester.pump(StudyUpkeep.wait);
      expect(phone.notices.planned, isEmpty, reason: 'they do not come back by themselves');
    });
  }
}
