// The phone's screens, drawn with the sample student's data and no network.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:thambi_phone/core/app_controller.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/session.dart';
import 'package:thambi_phone/design/tokens.dart';
import 'package:thambi_phone/main.dart';
import 'package:thambi_phone/rules/policy.dart';

import 'support/sample_data.dart';

class Harness {
  Harness({bool signedIn = true, bool withData = true, bool agreed = true}) : store = agreed ? agreedStore() : LocalStore.inMemory() {
    if (withData) loadSampleData(store);
    app.ready = true;
    if (signedIn) app.session = const Session(token: 'thb_phone', name: 'asha', deviceId: 1, server: 'https://api.dhelix.site');
  }
  final LocalStore store;
  late final app = AppController(store: store, vault: SessionVault());
  late final GoRouter router = buildRouter(app);

  Future<void> pump(WidgetTester tester, [String? location]) async {
    // A phone-sized screen (Medium Phone), not the 800x600 test default.
    tester.view.physicalSize = const Size(1080, 2400);
    tester.view.devicePixelRatio = 2.625;
    addTearDown(tester.view.reset);
    if (location != null) router.go(location);
    await tester.pumpWidget(ProviderScope(
      overrides: [appProvider.overrideWith((ref) => app), storeProvider.overrideWith((ref) => store)],
      child: MaterialApp.router(theme: buildTheme(Brightness.light), darkTheme: buildTheme(Brightness.dark), routerConfig: router),
    ));
    await tester.pumpAndSettle();
  }
}

void main() {
  testWidgets('signed out: the first screen offers the code and the account sign-in', (tester) async {
    final h = Harness(signedIn: false, withData: false);
    await h.pump(tester);
    expect(h.router.state.matchedLocation, '/pair');
    expect(find.text('Thambi on your phone'), findsOneWidget);
    expect(find.text('Scan the code'), findsOneWidget);
    expect(find.text('Sign in with a Thambi account'), findsOneWidget);
  });

  testWidgets('a code that is not a Thambi code is explained, not sent', (tester) async {
    final h = Harness(signedIn: false, withData: false);
    await h.pump(tester);
    await tester.enterText(find.byType(TextField), 'hello');
    await tester.testTextInput.receiveAction(TextInputAction.done);
    await tester.pumpAndSettle();
    expect(find.textContaining('That is not a Thambi code'), findsOneWidget);
  });

  testWidgets('signed in: Today shows the next exam, what comes after, and where reading stopped', (tester) async {
    final h = Harness();
    await h.pump(tester);
    expect(h.router.state.matchedLocation, '/today');
    expect(find.text('Next exam'), findsOneWidget);
    expect(find.text('Physics'), findsOneWidget);
    expect(find.text('days to go'), findsOneWidget);
    expect(find.text('Chemistry'), findsOneWidget);
    expect(find.text('History'), findsNothing, reason: 'past exams are not coming up');
    expect(find.text('Continue reading'), findsOneWidget);
    expect(find.text('Physics: motion'), findsOneWidget);
    // The last part lies at the lower edge of the screen, or under it when the greeting is long.
    await tester.scrollUntilVisible(find.text('Chemistry: bonding'), 200, scrollable: find.byType(Scrollable).first);
    expect(find.text('Chemistry: bonding'), findsOneWidget);
  });

  testWidgets('Today with nothing yet says how to start', (tester) async {
    final h = Harness(withData: false);
    await h.pump(tester);
    expect(find.text('No exams yet'), findsOneWidget);
  });

  testWidgets('Exams lists upcoming ones and keeps past ones aside', (tester) async {
    final h = Harness();
    await h.pump(tester, '/exams');
    expect(find.text('Upcoming'), findsOneWidget);
    expect(find.text('Mathematics'), findsOneWidget);
    expect(find.text('Past (1)'), findsOneWidget);
  });

  testWidgets('an exam opens with its time, place and reminders', (tester) async {
    final h = Harness();
    await h.pump(tester, '/exams/e-physics');
    expect(find.text('Physics'), findsOneWidget);
    expect(find.text('09:30'), findsOneWidget);
    expect(find.text('Hall A'), findsOneWidget);
    expect(find.text('7 days before, 7 pm'), findsOneWidget);
    expect(find.text('The morning of'), findsOneWidget);
  });

  testWidgets('an exam removed elsewhere says so', (tester) async {
    final h = Harness();
    await h.pump(tester, '/exams/gone');
    expect(find.text('Exam not found'), findsOneWidget);
  });

  testWidgets('Notes lists both notes and opens one as headings, lists and a table', (tester) async {
    final h = Harness();
    await h.pump(tester, '/notes');
    expect(find.text('Physics: motion'), findsOneWidget);
    await tester.tap(find.text('Physics: motion'));
    await tester.pumpAndSettle();
    expect(find.text('Equations'), findsOneWidget);
    expect(find.textContaining('v = u + at'), findsOneWidget);
    expect(find.textContaining('Acceleration'), findsOneWidget);
  });

  testWidgets('Add on the Notes page offers writing, Write for me and scanning', (tester) async {
    final h = Harness();
    await h.pump(tester, '/notes');
    await tester.tap(find.text('Add'));
    await tester.pumpAndSettle();
    expect(find.text('Write a note'), findsOneWidget);
    expect(find.text('Scan into my library'), findsOneWidget);
    await tester.tap(find.text('Write for me'));
    await tester.pumpAndSettle();
    expect(h.router.state.matchedLocation, '/write');
  });

  testWidgets('a note can be deleted, and it is queued to leave the computer too', (tester) async {
    final h = Harness();
    h.store.markPushed(h.store.dirtyItems());
    await h.pump(tester, '/notes/d-chem');
    await tester.tap(find.byType(PopupMenuButton<String>));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Delete').last);
    await tester.pumpAndSettle();
    await tester.tap(find.widgetWithText(TextButton, 'Delete'));
    await tester.pumpAndSettle();
    expect(h.store.document('d-chem'), isNull);
    expect(h.store.dirtyItems().where((i) => i.id == 'd-chem' && i.deleted), hasLength(1));
    expect(h.router.state.matchedLocation, '/notes');
  });

  testWidgets('an exam opened from a reminder can be removed, and the app lands on Exams', (tester) async {
    final h = Harness();
    await h.pump(tester, '/exams/e-chem');
    await tester.tap(find.text('Edit'));
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.text('Remove this exam'));
    await tester.tap(find.text('Remove this exam'));
    await tester.pumpAndSettle();
    expect(h.store.exam('e-chem'), isNull);
    expect(h.router.state.matchedLocation, '/exams');
    expect(tester.takeException(), isNull);
  });

  testWidgets('editing an exam saves the change for sync', (tester) async {
    final h = Harness();
    h.store.markPushed(h.store.dirtyItems());
    await h.pump(tester, '/exams/e-maths');
    await tester.tap(find.text('Edit'));
    await tester.pumpAndSettle();
    await tester.enterText(find.widgetWithText(TextField, 'Mathematics'), 'Further Mathematics');
    await tester.ensureVisible(find.text('Done'));
    await tester.tap(find.text('Done'));
    await tester.pumpAndSettle();
    expect(h.store.exam('e-maths')!.subject, 'Further Mathematics');
    expect(h.store.dirtyItems().single.id, 'e-maths');
  });

  testWidgets('empty Notes explains Send to my phone', (tester) async {
    final h = Harness(withData: false);
    await h.pump(tester, '/notes');
    expect(find.text('No notes yet'), findsOneWidget);
  });

  testWidgets('Settings shows the account and that reminders need Firebase in this build', (tester) async {
    final h = Harness();
    await h.pump(tester, '/settings');
    expect(find.text('asha'), findsOneWidget);
    expect(find.textContaining('Not available in this build.'), findsWidgets);
    expect(find.text('Sign out of this phone', skipOffstage: false), findsOneWidget);
  });

  testWidgets('the bottom bar moves between all five pages', (tester) async {
    final h = Harness();
    await h.pump(tester);
    for (final (label, location) in [('Practice', '/practice'), ('Ask', '/ask'), ('Notes', '/notes'), ('Exams', '/exams'), ('Today', '/today')]) {
      await tester.tap(find.descendant(of: find.byType(NavigationBar), matching: find.text(label)));
      await tester.pumpAndSettle();
      expect(h.router.state.matchedLocation, location);
    }
  });

  testWidgets('a new student sees the welcome, then the privacy page, then signing in', (tester) async {
    final h = Harness(signedIn: false, withData: false, agreed: false);
    await h.pump(tester);
    expect(h.router.state.matchedLocation, '/welcome');
    h.app.settings.welcomeDone = true;
    h.router.refresh();
    await tester.pumpAndSettle();
    expect(h.router.state.matchedLocation, '/consent');
    h.router.push('/policy');
    await tester.pumpAndSettle();
    expect(h.router.state.matchedLocation, '/policy', reason: 'the policy can be read before agreeing to it');
    h.router.pop();
    h.app.settings.agreedPolicy = currentPolicyVersion;
    h.router.refresh();
    await tester.pumpAndSettle();
    expect(h.router.state.matchedLocation, '/pair');
  });

  testWidgets('a page inside the app cannot be opened before agreeing to the policy', (tester) async {
    final h = Harness(agreed: false);
    await h.pump(tester, '/notes');
    expect(h.router.state.matchedLocation, '/welcome');
  });

  testWidgets('dark mode draws too', (tester) async {
    tester.platformDispatcher.platformBrightnessTestValue = Brightness.dark;
    addTearDown(tester.platformDispatcher.clearPlatformBrightnessTestValue);
    final h = Harness();
    await h.pump(tester);
    expect(find.text('Physics'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
}
