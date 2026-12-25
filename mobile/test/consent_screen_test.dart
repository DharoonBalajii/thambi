// Nothing is sent and no page opens before the student agreed to the privacy policy.
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/phone_settings.dart';
import 'package:thambi_phone/rules/policy.dart';

import 'support/harness.dart';

void main() {
  LocalStore welcomed({int agreed = 0}) {
    final store = LocalStore.inMemory();
    PhoneSettings(store)
      ..welcomeDone = true
      ..agreedPolicy = agreed;
    return store;
  }

  testWidgets('there is no way around it, signed in or not', (tester) async {
    for (final signedIn in [true, false]) {
      final h = PhoneHarness(store: welcomed(), signedIn: signedIn);
      await h.pump(tester);
      for (final page in ['/today', '/practice', '/ask', '/notes', '/exams', '/settings', '/leaves', '/notes/d-physics', '/pair', '/scan', '/write', '/welcome']) {
        h.router.go(page);
        await tester.pumpAndSettle();
        expect(h.location, '/consent', reason: page);
      }
      expect(find.byType(Checkbox), findsNothing);
      expect(h.app.hasAgreed, isFalse);
      await tester.pumpWidget(const SizedBox.shrink());
    }
  });

  testWidgets('the first time it says that nothing was sent, and "I agree" goes on to signing in', (tester) async {
    final h = PhoneHarness(store: welcomed(), signedIn: false, withData: false);
    await h.pump(tester);
    expect(find.text('Before you start'), findsOneWidget);
    expect(find.text('Nothing has been sent yet.'), findsOneWidget);
    await tester.ensureVisible(find.text('I agree'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('I agree'));
    await tester.pumpAndSettle();
    expect(h.app.settings.agreedPolicy, currentPolicyVersion);
    expect(h.location, '/pair');
  });

  testWidgets('the whole policy can be read first, and reading it is not agreeing', (tester) async {
    final h = PhoneHarness(store: welcomed(), signedIn: false, withData: false);
    await h.pump(tester);
    await tester.ensureVisible(find.text('Read the privacy policy'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Read the privacy policy'));
    await tester.pumpAndSettle();
    expect(find.text('Thambi Privacy Policy'), findsOneWidget);
    expect(find.text('The short version'), findsOneWidget);
    await tester.scrollUntilVisible(find.textContaining('has "Report this answer"'), 2000, scrollable: find.byType(Scrollable).first, maxScrolls: 100);
    await tester.pageBack();
    await tester.pumpAndSettle();
    expect(h.location, '/consent');
    expect(h.app.hasAgreed, isFalse);
  });

  testWidgets('after an older version it says that the policy changed', (tester) async {
    final h = PhoneHarness(store: welcomed(agreed: currentPolicyVersion - 1));
    await h.pump(tester);
    expect(h.location, '/consent');
    expect(find.text('The privacy policy changed'), findsOneWidget);
    expect(find.text('What is new'), findsOneWidget);
    expect(find.textContaining('you can report an answer'), findsOneWidget, reason: 'in the policy\'s own words');
    expect(find.text('Nothing is sent until you agree.'), findsOneWidget);
    expect(find.text('Nothing has been sent yet.'), findsNothing);
    await tester.ensureVisible(find.text('I agree'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('I agree'));
    await tester.pumpAndSettle();
    expect(h.location, '/today');
  });

  testWidgets('with text twice as large the button can still be reached', (tester) async {
    final h = PhoneHarness(store: welcomed(), signedIn: false, withData: false);
    await h.pump(tester, textScale: 2, brightness: Brightness.dark);
    expect(tester.takeException(), isNull);
    await tester.scrollUntilVisible(find.text('I agree'), 400, scrollable: find.byType(Scrollable).first);
    await tester.pumpAndSettle();
    await tester.tap(find.text('I agree'));
    await tester.pumpAndSettle();
    expect(h.app.hasAgreed, isTrue);
  });
}
