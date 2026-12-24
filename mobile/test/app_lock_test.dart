// The app lock on the real pages: nothing to read while it is locked, nothing lost under it, and
// everything that wants to open a page waits.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/app_controller.dart';
import 'package:thambi_phone/core/app_lock.dart';
import 'package:thambi_phone/core/phone_settings.dart';
import 'package:thambi_phone/core/session.dart';
import 'package:thambi_phone/design/tokens.dart';
import 'package:thambi_phone/features/lock/app_lock_gate.dart';
import 'package:thambi_phone/main.dart';

import 'support/sample_data.dart';

void main() {
  late List<String> asked;
  late List<bool> hidden;
  late bool hasScreenLock;
  late bool answer;
  late DateTime clock;

  setUp(() {
    TestWidgetsFlutterBinding.ensureInitialized();
    asked = [];
    hidden = [];
    hasScreenLock = true;
    answer = true;
    clock = DateTime(2027, 3, 1, 12);
    final messenger = TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
    messenger.setMockMethodCallHandler(const MethodChannel('thambi/lock'), (call) async {
      switch (call.method) {
        case 'canConfirm':
          return hasScreenLock;
        case 'confirm':
          asked.add('${(call.arguments as Map)['title']}');
          return answer;
        case 'hideInRecents':
          hidden.add((call.arguments as Map)['on'] == true);
        case 'goAway':
          asked.add('goAway');
      }
      return null;
    });
    messenger.setMockMethodCallHandler(const MethodChannel('thambi/share'), (call) async => null);
  });

  tearDown(() {
    final messenger = TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
    messenger.setMockMethodCallHandler(const MethodChannel('thambi/lock'), null);
    messenger.setMockMethodCallHandler(const MethodChannel('thambi/share'), null);
  });

  void phoneSized(WidgetTester tester) {
    tester.view.physicalSize = const Size(1080, 2400);
    tester.view.devicePixelRatio = 2.625;
    addTearDown(tester.view.reset);
  }

  /// The whole app, signed in, with the lock on or off.
  Future<AppController> openApp(WidgetTester tester, {bool lock = true}) async {
    phoneSized(tester);
    final store = agreedStore();
    loadSampleData(store);
    PhoneSettings(store).appLock = lock;
    final app = AppController(store: store, vault: SessionVault())
      ..ready = true
      ..session = const Session(token: 'thb_phone', name: 'asha', deviceId: 1, server: 'https://api.dhelix.site');
    app.lock.now = () => clock;
    await tester.pumpWidget(ProviderScope(
      overrides: [appProvider.overrideWith((ref) => app), storeProvider.overrideWith((ref) => store)],
      child: ThambiPhone(app: app),
    ));
    await tester.pumpAndSettle();
    return app;
  }

  /// Off the screen and back, in the steps Android reports.
  Future<void> away(WidgetTester tester, Duration time) async {
    const out = [AppLifecycleState.inactive, AppLifecycleState.hidden, AppLifecycleState.paused];
    const back = [AppLifecycleState.hidden, AppLifecycleState.inactive, AppLifecycleState.resumed];
    for (final state in out) {
      tester.binding.handleAppLifecycleStateChanged(state);
    }
    clock = clock.add(time);
    for (final state in back) {
      tester.binding.handleAppLifecycleStateChanged(state);
    }
    await tester.pumpAndSettle();
  }

  testWidgets('a cold start asks once, and until it is unlocked nothing can be read', (tester) async {
    final semantics = tester.ensureSemantics();
    answer = false;
    await openApp(tester);
    expect(asked, ['Unlock Thambi']);
    expect(find.text('Thambi is locked'), findsOneWidget);
    expect(find.text('Physics'), findsNothing);
    expect(find.bySemanticsLabel(RegExp('Physics')), findsNothing, reason: 'a screen reader must not read it out either');
    expect(find.text('Physics', skipOffstage: false), findsOneWidget, reason: 'the page is alive under the lock');

    answer = true;
    await tester.tap(find.text('Unlock'));
    await tester.pumpAndSettle();
    expect(asked, hasLength(2));
    expect(find.text('Thambi is locked'), findsNothing);
    expect(find.text('Physics'), findsOneWidget);
    semantics.dispose();
  });

  testWidgets('without the lock nothing asks', (tester) async {
    await openApp(tester, lock: false);
    await away(tester, const Duration(hours: 5));
    expect(asked, isEmpty);
    expect(hidden, [false]);
    expect(find.text('Physics'), findsOneWidget);
  });

  testWidgets('under a minute away stays open, longer locks', (tester) async {
    await openApp(tester);
    expect(hidden, [true]);
    asked.clear();
    await away(tester, const Duration(seconds: 50));
    expect(asked, isEmpty);
    expect(find.text('Physics'), findsOneWidget);
    answer = false;
    await away(tester, const Duration(minutes: 2));
    expect(asked, ['Unlock Thambi']);
    expect(find.text('Physics'), findsNothing);
  });

  testWidgets('a tapped reminder waits behind the lock', (tester) async {
    answer = false;
    final app = await openApp(tester);
    app.openNext.value = '/exams/e-physics';
    await tester.pumpAndSettle();
    expect(app.openNext.value, '/exams/e-physics');
    answer = true;
    await tester.tap(find.text('Unlock'));
    await tester.pumpAndSettle();
    expect(app.openNext.value, isNull);
    expect(find.text('Hall A'), findsOneWidget);
  });

  testWidgets('back on the lock page leaves the app and does not move the page under it', (tester) async {
    final app = await openApp(tester);
    app.openNext.value = '/exams/e-physics';
    await tester.pumpAndSettle();
    asked.clear();
    answer = false;
    await away(tester, const Duration(minutes: 2));
    await tester.binding.handlePopRoute();
    await tester.pumpAndSettle();
    expect(asked, ['Unlock Thambi', 'goAway']);
    expect(find.text('Hall A'), findsNothing);
    answer = true;
    await tester.tap(find.text('Unlock'));
    await tester.pumpAndSettle();
    expect(find.text('Hall A'), findsOneWidget, reason: 'still on the same exam');
  });

  testWidgets('what was typed is still there after unlocking', (tester) async {
    phoneSized(tester);
    final settings = PhoneSettings(agreedStore())..appLock = true;
    final lock = AppLock(settings)..now = () => clock;
    await tester.pumpWidget(MaterialApp(
      theme: buildTheme(Brightness.light),
      builder: (context, child) => AppLockGate(lock: lock, child: child!),
      home: const Scaffold(body: TextField()),
    ));
    await tester.pumpAndSettle();
    await tester.enterText(find.byType(TextField), 'my own words');
    answer = false;
    await away(tester, const Duration(minutes: 5));
    expect(find.text('my own words'), findsNothing);
    answer = true;
    await tester.tap(find.text('Unlock'));
    await tester.pumpAndSettle();
    expect(find.text('my own words'), findsOneWidget);
  });

  testWidgets('a phone whose screen lock was removed opens, turns the switch off and says so', (tester) async {
    hasScreenLock = false;
    final app = await openApp(tester);
    expect(asked, isEmpty);
    expect(app.settings.appLock, isFalse);
    expect(find.text('The app lock is off'), findsOneWidget);
    await tester.tap(find.text('Continue'));
    await tester.pumpAndSettle();
    expect(find.text('Physics'), findsOneWidget);
    expect(hidden.last, isFalse);
  });

  group('the switch', () {
    late PhoneSettings settings;
    late AppLock lock;
    setUp(() {
      settings = PhoneSettings(agreedStore());
      lock = AppLock(settings)..now = () => clock;
    });

    test('turning it on asks once and does not lock at once', () async {
      expect(await lock.turnOn(), LockChange.done);
      expect(asked, ['Turn on the app lock']);
      expect(settings.appLock, isTrue);
      expect(lock.locked, isFalse);
      expect(hidden, [true]);
    });

    test('without a screen lock it cannot be turned on', () async {
      hasScreenLock = false;
      expect(await lock.turnOn(), LockChange.noScreenLock);
      expect(settings.appLock, isFalse);
    });

    test('a "no" changes nothing, either way', () async {
      answer = false;
      expect(await lock.turnOn(), LockChange.notConfirmed);
      expect(settings.appLock, isFalse);
      answer = true;
      await lock.turnOn();
      answer = false;
      expect(await lock.turnOff(), LockChange.notConfirmed);
      expect(settings.appLock, isTrue);
      answer = true;
      expect(await lock.turnOff(), LockChange.done);
      expect(settings.appLock, isFalse);
      expect(hidden.last, isFalse);
    });

    test('signing out turns it off, and the next student is not locked out', () {
      settings.appLock = true;
      final locked = AppLock(settings);
      expect(locked.locked, isTrue);
      settings.appLock = false;
      expect(locked.locked, isFalse);
    });
  });
}
