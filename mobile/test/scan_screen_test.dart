// Scanning pages into the library: what is written for the computer, that pages survive the app
// being closed, and the list of what is still on its way.
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image_picker_platform_interface/image_picker_platform_interface.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/sync_engine.dart';
import 'package:thambi_phone/rules/scan.dart';
import 'package:thambi_phone/rules/sync_format.dart';

import 'support/fake_phone.dart';

void main() {
  late AskPhone phone;
  late FakePicker picker;
  setUp(() {
    phone = AskPhone(withData: true);
    phone.store.markPushed(phone.store.dirtyItems());
    picker = FakePicker([photo(shade: 10), photo(shade: 120), photo(shade: 240)]);
    ImagePickerPlatform.instance = picker;
  });

  Future<void> press(WidgetTester tester, Finder finder) async {
    await tester.ensureVisible(finder);
    await tester.pumpAndSettle();
    await tester.tap(finder);
    await arrive(tester);
  }

  List<Map<String, dynamic>> sent(LocalStore store) => [
        for (final item in store.dirtyItems()) if (item.kind == scanKind && !item.deleted) jsonDecode(item.body!) as Map<String, dynamic>,
      ];

  testWidgets('pages from the gallery and the camera become items the computer reads', (tester) async {
    await withCloud(phone.cloud, () async {
      await phone.open(tester, '/scan');
      expect(find.textContaining('"Send to my phone" switched on'), findsOneWidget);
      await press(tester, find.text('Gallery'));
      await press(tester, find.text('Next page'));
      expect(find.text('Page 4'), findsOneWidget);
      expect(picker.sources, [ImageSource.gallery, ImageSource.camera]);
      expect(sent(phone.store), isEmpty, reason: 'nothing goes before the student sends it');

      await press(tester, find.byTooltip('Remove page 2'));
      expect(phone.store.scanDraft(), hasLength(3));
      await tester.ensureVisible(find.byType(TextField));
      await tester.enterText(find.byType(TextField), 'Unit 3 notes');
      await press(tester, find.widgetWithText(ChoiceChip, 'Physics'));
      await press(tester, find.text('Send to my library'));

      final pages = sent(phone.store);
      expect(pages, hasLength(3));
      expect({for (final page in pages) page['scan']}, hasLength(1));
      expect([for (final page in pages) (page['page'], page['pages'], page['title'], page['subject'], page['type'])], [
        for (var i = 1; i <= 3; i++) (i, 3, 'Unit 3 notes', 'Physics', 'image/jpeg'),
      ]);
      for (final item in phone.store.dirtyItems()) {
        expect(SyncScanPage.decode(item.id, item.body!), isNotNull);
        expect(utf8.encode(item.body!).length, lessThanOrEqualTo(maxScanBody));
        expect(holds(base64Decode('${(jsonDecode(item.body!) as Map)['data']}'), 'GPS'), isFalse);
      }
      expect(phone.store.scanDraft(), isEmpty);
      expect(find.text('Waiting for your computer'), findsOneWidget);
      expect(find.text('Unit 3 notes'), findsOneWidget);
      expect(find.textContaining('3 pages'), findsOneWidget);
    });
  });

  testWidgets('pages and their name are still there after the app was closed', (tester) async {
    await withCloud(phone.cloud, () async {
      phone.store
        ..putDraftPage('a', photo())
        ..putDraftPage('b', photo(shade: 200))
        ..setMeta('scan.name', 'Unit 4');
      await phone.open(tester, '/scan');
      expect(find.text('Page 2'), findsOneWidget);
      expect(find.text('Unit 4'), findsOneWidget);
    });
  });

  testWidgets('taking a page again puts it in the same place', (tester) async {
    await withCloud(phone.cloud, () async {
      phone.store
        ..putDraftPage('a', photo(shade: 50))
        ..putDraftPage('b', photo(shade: 200));
      final before = phone.store.scanDraft();
      await phone.open(tester, '/scan');
      await press(tester, find.byTooltip('Take page 1 again'));
      final after = phone.store.scanDraft();
      expect([for (final page in after) page.id], ['a', 'b']);
      expect(after.first.jpeg, isNot(before.first.jpeg));
      expect(after.last.jpeg, before.last.jpeg);
    });
  });

  testWidgets('with sync off it says so and offers to turn it on', (tester) async {
    phone.app.settings.syncOn = false;
    phone.store.putDraftPage('a', photo());
    await withCloud(phone.cloud, () async {
      await phone.open(tester, '/scan');
      expect(find.text('Sync is off, so pages cannot reach your computer.'), findsOneWidget);
      expect(tester.widget<ButtonStyleButton>(find.ancestor(of: find.text('Send to my library'), matching: find.byWidgetPredicate((w) => w is ButtonStyleButton))).onPressed, isNull);
      await press(tester, find.text('Turn on sync'));
      expect(phone.app.settings.syncOn, isTrue);
      expect(find.text('Sync is off, so pages cannot reach your computer.'), findsNothing);
    });
  });

  testWidgets('when the space is too small it says how much is left, and does not send', (tester) async {
    phone.store.putDraftPage('a', photo());
    phone.app.sync = SyncEngine(phone.store, phone.app.api!)
      ..usedBytes = 20 * 1024 * 1024 - 100
      ..limitBytes = 20 * 1024 * 1024;
    await withCloud(phone.cloud, () async {
      await phone.open(tester, '/scan');
      expect(find.textContaining('of your Thambi Cloud space is left'), findsOneWidget);
      expect(tester.widget<ButtonStyleButton>(find.ancestor(of: find.text('Send to my library'), matching: find.byWidgetPredicate((w) => w is ButtonStyleButton))).onPressed, isNull);
    });
  });

  testWidgets('a waiting scan can be taken back, and a refused one sent again', (tester) async {
    final scan = 'a' * 32;
    phone.store.sendScan([
      for (var i = 1; i <= 2; i++) (id: scanPageId(scan, i), body: encodeScanPage(scan: scan, page: i, pages: 2, title: 'Unit 5', picture: base64Encode(photo()))!),
    ]);
    phone.store.markRefused(phone.store.dirtyItems());
    expect(phone.store.dirtyItems(), isEmpty);
    await withCloud(phone.cloud, () async {
      await phone.open(tester, '/scan');
      expect(find.textContaining('did not take it'), findsOneWidget);
      await press(tester, find.text('Send again'));
      expect(phone.store.dirtyItems(), hasLength(2));
      expect(find.textContaining('Not sent yet'), findsOneWidget);

      await press(tester, find.byTooltip('Remove'));
      await tester.tap(find.widgetWithText(TextButton, 'Remove'));
      await tester.pumpAndSettle();
      expect(find.text('Waiting for your computer'), findsNothing);
      expect(phone.store.dirtyItems().map((i) => i.deleted), [true, true], reason: 'Thambi Cloud hears that they are gone');
    });
  });

  testWidgets('large letters on a small, dark screen fit', (tester) async {
    phone.store.putDraftPage('a', photo());
    await withCloud(phone.cloud, () async {
      await phone.open(tester, '/scan', brightness: Brightness.dark, textScale: 2, size: const Size(945, 1680));
      expect(tester.takeException(), isNull);
      await tester.ensureVisible(find.text('Send to my library'));
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull);
    });
  });
}
