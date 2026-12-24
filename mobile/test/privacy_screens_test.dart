// The privacy part of Settings and "What leaves this phone": a switch only moves when the server
// knows, and deleting deletes everywhere or nowhere.
import 'package:flutter/material.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/crash_reports.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/phone_settings.dart';
import 'package:thambi_phone/core/session.dart';
import 'package:thambi_phone/rules/crash_scrub.dart';
import 'package:thambi_phone/rules/sent_counts.dart';

import 'support/fake_cloud.dart';
import 'support/harness.dart';
import 'support/sample_data.dart';

void main() {
  late FakeCloud cloud;

  setUp(() {
    FlutterSecureStorage.setMockInitialValues({});
    cloud = FakeCloud()..writeFromMac('exam', 'e-physics', '{"subject":"Physics","date":"2027-03-15"}');
  });

  /// Signed in, with sync off: what is tested here is not the syncing.
  PhoneHarness signedIn() {
    final store = agreedStore();
    PhoneSettings(store).syncOn = false;
    return PhoneHarness(store: store, api: ThambiApi(token: 'thb_phone', client: cloud.client()));
  }

  Future<void> tap(WidgetTester tester, Finder what) async {
    await tester.ensureVisible(what);
    await tester.pumpAndSettle();
    await tester.tap(what);
    await tester.pumpAndSettle();
  }

  group('the subject in reminders', () {
    testWidgets('is off at first, and on only after the server knows', (tester) async {
      final h = signedIn();
      await h.pump(tester, location: '/settings');
      expect(h.app.settings.subjectInReminders, isFalse);
      await tap(tester, find.text('Show the subject in reminders'));
      expect(cloud.deviceUpdates, [{'reminder_text': 'full'}]);
      expect(h.app.settings.subjectInReminders, isTrue);
      await tap(tester, find.text('Show the subject in reminders'));
      expect(cloud.deviceUpdates.last, {'reminder_text': 'private'});
      expect(h.app.settings.subjectInReminders, isFalse);
    });

    testWidgets('without a connection it stays as it was and says so', (tester) async {
      cloud.offline = true;
      final h = signedIn();
      await h.pump(tester, location: '/settings');
      await tap(tester, find.text('Show the subject in reminders'));
      expect(h.app.settings.subjectInReminders, isFalse);
      expect(find.textContaining('No connection.'), findsOneWidget);
    });
  });

  group('deleting synced data', () {
    testWidgets('empties the server and this phone, and keeps the student\'s choices', (tester) async {
      final h = signedIn();
      h.store
        ..syncedRev = 7
        ..setMeta('draft.new', 'x');
      h.app.settings.focusMinutes = 50;
      await h.pump(tester, location: '/settings');
      await tap(tester, find.text('Delete synced data'));
      expect(find.textContaining('What is saved on your computer stays there.'), findsOneWidget);
      await tap(tester, find.widgetWithText(TextButton, 'Delete'));
      expect(cloud.items, isEmpty);
      expect(h.store.exams(), isEmpty);
      expect(h.store.documents(), isEmpty);
      expect(h.store.syncedRev, 0);
      expect(h.store.meta('draft.new'), isNull);
      expect(h.app.settings.focusMinutes, 50);
      expect(h.app.hasAgreed, isTrue);
      expect(h.app.signedIn, isTrue);
    });

    testWidgets('without a connection nothing is deleted anywhere', (tester) async {
      cloud.offline = true;
      final h = signedIn();
      await h.pump(tester, location: '/settings');
      await tap(tester, find.text('Delete synced data'));
      await tap(tester, find.widgetWithText(TextButton, 'Delete'));
      expect(find.text('No connection. Nothing was deleted.'), findsOneWidget);
      expect(cloud.items, isNotEmpty);
      expect(h.store.exams(), hasLength(4));
      // The dialog is still there, to try again or to leave.
      cloud.offline = false;
      await tap(tester, find.widgetWithText(TextButton, 'Delete'));
      expect(h.store.exams(), isEmpty);
    });
  });

  group('deleting the account', () {
    testWidgets('needs the word, shows what the server says is left, and signs out here', (tester) async {
      cloud.accountNote = 'Remove Thambi from your Google account yourself.';
      await SessionVault().save(const Session(token: 'thb_phone', name: 'asha', deviceId: 1, server: 'https://api.dhelix.site'));
      final h = signedIn();
      await h.pump(tester, location: '/settings');
      await tap(tester, find.text('Delete my account'));
      final button = find.widgetWithText(TextButton, 'Delete my account');
      expect(tester.widget<TextButton>(button).onPressed, isNull);
      await tester.enterText(find.byType(TextField), 'delet');
      await tester.pump();
      expect(tester.widget<TextButton>(button).onPressed, isNull);
      await tester.enterText(find.byType(TextField), ' Delete ');
      await tester.pump();
      await tap(tester, button);
      expect(cloud.items, isEmpty);
      expect(find.text('Remove Thambi from your Google account yourself.'), findsOneWidget);
      await tap(tester, find.text('OK'));
      expect(h.app.signedIn, isFalse);
      expect(h.store.exams(), isEmpty);
      expect(await SessionVault().load(), isNull);
      expect(h.location, '/consent');
    });

    testWidgets('without a connection nothing is deleted and the student stays signed in', (tester) async {
      cloud.offline = true;
      final h = signedIn();
      await h.pump(tester, location: '/settings');
      await tap(tester, find.text('Delete my account'));
      await tester.enterText(find.byType(TextField), 'delete');
      await tester.pump();
      await tap(tester, find.widgetWithText(TextButton, 'Delete my account'));
      expect(find.text('No connection. Nothing was deleted.'), findsOneWidget);
      expect(h.app.signedIn, isTrue);
      expect(h.store.exams(), hasLength(4));
      await tap(tester, find.text('Cancel'));
      expect(h.location, '/settings');
    });
  });

  testWidgets('with sync off the account section says so quietly', (tester) async {
    final h = signedIn();
    await h.pump(tester, location: '/settings');
    expect(find.textContaining('Not syncing.'), findsOneWidget);
    expect(find.text('Sync now'), findsNothing);
  });

  testWidgets('What leaves this phone lists it all, with today\'s numbers', (tester) async {
    final h = signedIn();
    h.app.sent
      ..add(Sent.questions, 12)
      ..add(Sent.pictures, 34)
      ..add(Sent.reports, 56);
    await h.pump(tester, location: '/settings');
    await tap(tester, find.text('What leaves this phone'));
    for (final title in ['Questions and pictures', 'Report this answer', 'Sync with your computer', 'Exam reminders', 'Crash reports', 'Signing in', 'Where and when a picture was taken', 'The focus timer']) {
      expect(find.text(title), findsWidgets, reason: title);
    }
    expect(find.text('12'), findsOneWidget);
    expect(find.text('34'), findsOneWidget);
    expect(find.text('56'), findsOneWidget);
    expect(find.textContaining('Not set up in this build'), findsOneWidget);
  });

  testWidgets('crash reports have a switch only where they can be sent', (tester) async {
    CrashReports.address = CrashAddress.parse('https://0123456789abcdef@reports.example.org/7');
    addTearDown(() => CrashReports.address = null);
    final h = signedIn();
    await h.pump(tester, location: '/leaves');
    await tap(tester, find.text('Send crash reports'));
    expect(h.app.settings.crashReports, isFalse);
  });

  testWidgets('everything fits with text twice as large, in the dark', (tester) async {
    for (final page in ['/settings', '/leaves']) {
      final h = signedIn();
      await h.pump(tester, location: page, textScale: 2, brightness: Brightness.dark);
      expect(tester.takeException(), isNull, reason: page);
      await tester.pumpWidget(const SizedBox.shrink());
    }
  });

  group('the server and the switch for reminders', () {
    test('off: the server forgets this phone\'s address first', () async {
      final h = signedIn();
      expect(await h.app.turnReminders(on: false), isFalse);
      expect(cloud.deviceUpdates, [{'fcm_token': null}]);
      expect(h.app.settings.examReminders, isFalse);
    });

    test('off without a connection: it stays on', () async {
      cloud.offline = true;
      final h = signedIn();
      await expectLater(h.app.turnReminders(on: false), throwsA(anything));
      expect(h.app.settings.examReminders, isTrue);
    });
  });

  group('today\'s numbers count', () {
    late Map<Sent, int> counted;
    late ThambiApi api;
    setUp(() {
      counted = {};
      api = ThambiApi(token: 'thb_phone', client: cloud.client(), onSent: (what, count) => counted[what] = (counted[what] ?? 0) + count);
    });
    const picture = {'type': 'image', 'source': {'type': 'base64', 'media_type': 'image/jpeg', 'data': ''}};
    const words = {'type': 'text', 'text': 'What is this?'};

    test('a question and its pictures, also when the answer is an error', () async {
      await expectLater(api.ask(system: 's', content: const [picture, picture, words]), throwsA(isA<ApiError>()));
      expect(counted, {Sent.questions: 1, Sent.pictures: 2});
    });

    test('a reported answer, but not one the server could not take', () async {
      await expectLater(api.report(const {'reason': 'wrong', 'answer': 'A'}), throwsA(isA<ApiError>()));
      expect(counted, isEmpty);
      final taking = ThambiApi(client: MockClient((_) async => http.Response('{"sent":true}', 201)), onSent: (what, count) => counted[what] = count);
      await taking.report(const {'reason': 'wrong', 'answer': 'A'});
      expect(counted, {Sent.reports: 1});
    });

    test('nothing without a connection', () async {
      cloud.offline = true;
      await expectLater(api.ask(system: 's', content: const [picture, words]), throwsA(anything));
      await expectLater(api.pull(0), throwsA(anything));
      expect(counted, isEmpty);
    });

    test('a sync once, however many pages it has', () async {
      cloud.pageSize = 1;
      cloud.writeFromMac('exam', 'e-chem', '{"subject":"Chemistry","date":"2027-03-16"}');
      final first = await api.pull(0);
      expect(first.more, isTrue);
      await api.pull(first.rev);
      expect(counted, {Sent.syncs: 1});
    });
  });

  test('forgetting what was synced also forgets where syncing stopped', () {
    final store = LocalStore.inMemory();
    loadSampleData(store);
    store
      ..syncedRev = 9
      ..setMeta('epoch', '3')
      ..setMeta('set.lock', '1')
      ..forgetSynced();
    expect(store.dirtyItems(), isEmpty);
    expect((store.syncedRev, store.meta('epoch'), store.meta('set.lock')), (0, null, '1'));
  });
}
