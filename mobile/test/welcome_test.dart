// The first pages, the sample to try, and the answer settings.
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/features/welcome/sample.dart';
import 'package:thambi_phone/rules/ask_sample.dart';
import 'package:thambi_phone/rules/scan.dart';

import 'support/fake_phone.dart';

void main() {
  late PhoneHarness phone;
  setUp(() => phone = PhoneHarness());

  group('the welcome pages', () {
    setUp(() => phone.app.settings.welcomeDone = false);

    testWidgets('three pages, then the app', (tester) async {
      await phone.open(tester, '/today');
      expect(phone.router.state.matchedLocation, '/welcome');
      expect(find.text('Your exams, notes and questions'), findsOneWidget);
      await tester.tap(find.text('Next'));
      await tester.pumpAndSettle();
      expect(find.text('Together with your computer'), findsOneWidget);
      await tester.drag(find.byType(PageView), const Offset(-350, 0));
      await tester.pumpAndSettle();
      expect(find.text('What stays private'), findsOneWidget);
      await tester.tap(find.text('Continue'));
      expect(phone.app.settings.welcomeDone, isTrue);
    });

    testWidgets('can be skipped', (tester) async {
      await phone.open(tester, '/welcome');
      await tester.tap(find.text('Skip'));
      expect(phone.app.settings.welcomeDone, isTrue);
    });

    testWidgets('fit with large letters on a small, dark screen', (tester) async {
      await phone.open(tester, '/welcome', brightness: Brightness.dark, textScale: 2, size: const Size(945, 1680));
      for (var i = 0; i < 2; i++) {
        expect(tester.takeException(), isNull);
        await tester.tap(find.text('Next'));
        await tester.pumpAndSettle();
      }
      expect(tester.takeException(), isNull);
    });
  });

  group('the sample', () {
    testWidgets('is offered only when there is nothing, and one press removes both parts', (tester) async {
      await withCloud(phone.cloud, () async {
        await phone.open(tester, '/today');
        await tester.tap(find.text('Try it with a sample'));
        await tester.pumpAndSettle();
        expect(find.text('Sample: Operating systems'), findsOneWidget);
        expect(find.text('Try it with a sample'), findsNothing);
        expect(phone.store.dirtyItems(), isEmpty);

        phone.router.go('/notes/$sampleNoteId');
        await tester.pumpAndSettle();
        expect(find.textContaining('This is a sample.'), findsOneWidget);
        await tester.tap(find.text('Remove the sample'));
        await tester.pumpAndSettle();
        expect(phone.store.documents(), isEmpty);
        expect(phone.store.exams(), isEmpty);
        expect(phone.store.dirtyItems(), isEmpty);
      });
    });

    test('is never sent, also not after it was read, changed or removed', () {
      final store = LocalStore.inMemory();
      addSample(store);
      expect((store.documents().length, store.exams().length), (1, 1));
      store
        ..put('document', sampleNoteId, '# Changed')
        ..putExam(store.exam(sampleExamId)!)
        ..setReadingPlace(sampleNoteId, 3);
      expect(store.dirtyItems(), isEmpty);
      store.remove('exam', sampleExamId);
      expect(store.dirtyItems(), isEmpty);
      removeSample(store);
      expect(store.documents(), isEmpty);
      expect(store.lastReading(), isNull);
      expect(store.dirtyItems(), isEmpty);
    });
  });

  group('the store', () {
    test('sends scanned pages a few at a time', () {
      final store = LocalStore.inMemory();
      for (var i = 0; i < 6; i++) {
        store.put('document', 'd$i', 'x' * 250 * 1024);
      }
      final first = store.dirtyItems();
      expect(first, hasLength(3), reason: '800 KB at once');
      store.markPushed(first);
      expect(store.dirtyItems(), hasLength(3));
      store.put('document', 'huge', 'x' * 2000 * 1024);
      store.markPushed(store.dirtyItems());
      expect(store.dirtyItems().single.id, 'huge', reason: 'one item always goes, whatever its size');
    });

    test('keeps a refused row aside until it is asked for again, and never loses it to an older copy', () {
      final store = LocalStore.inMemory()..put('document', 'd', '# Mine');
      store.markRefused(store.dirtyItems());
      expect(store.dirtyItems(), isEmpty);
      store.applyRemote([const SyncItem(kind: 'document', id: 'd', updatedAt: '2000-01-01T00:00:00Z', body: '# Older')]);
      expect(store.document('d')!.markdown, '# Mine');
      store.sendAgain('document', ['d']);
      expect(store.dirtyItems(), hasLength(1));
    });

    test('scanned pages keep their order, and signing out removes them', () {
      final store = LocalStore.inMemory()
        ..putDraftPage('a', photo())
        ..putDraftPage('b', photo())
        ..putDraftPage('c', photo())
        ..orderDraft(['c', 'a', 'b']);
      expect([for (final page in store.scanDraft()) page.id], ['c', 'a', 'b']);
      store.removeDraftPage('a');
      expect([for (final page in store.scanDraft()) page.id], ['c', 'b']);
      expect(store.scansWaiting(), isEmpty);
      expect(scanKind, 'scan_page');
      store.wipe();
      expect(store.scanDraft(), isEmpty);
    });
  });

  testWidgets('the settings show how this phone listens, and keep both switches', (tester) async {
    FakeVoice(tester, hearing: 'service');
    await withCloud(phone.cloud, () async {
      await phone.open(tester, '/settings');
      expect(find.text('Same as my question'), findsOneWidget);
      expect(find.textContaining('Your voice goes to that service, not to Thambi.'), findsOneWidget);
      for (final title in ['Use the speech service', 'Send when I let go']) {
        await tester.ensureVisible(find.text(title));
        await tester.pumpAndSettle();
        await tester.tap(find.text(title));
        await tester.pumpAndSettle();
      }
      expect((phone.app.settings.speechServiceAllowed, phone.app.settings.sendOnRelease), (true, true));
    });
  });
}
