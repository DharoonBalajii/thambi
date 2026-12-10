// Adding an exam schedule: two fake screenshots, one fake AI reading, the check sheet, save.
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:image_picker_platform_interface/image_picker_platform_interface.dart';
import 'package:plugin_platform_interface/plugin_platform_interface.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/app_controller.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/session.dart';
import 'package:thambi_phone/design/tokens.dart';
import 'package:thambi_phone/main.dart';

import 'support/sample_data.dart';

/// The smallest valid PNG, standing in for a screenshot.
final png = Uint8List.fromList(base64Decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII='));

class FakePicker extends ImagePickerPlatform with MockPlatformInterfaceMixin {
  int count = 2;
  @override
  Future<List<XFile>> getMultiImageWithOptions({MultiImagePickerOptions options = const MultiImagePickerOptions()}) async =>
      [for (var i = 0; i < count; i++) XFile.fromData(Uint8List.fromList(png), name: 'shot$i.png', mimeType: 'image/png')];
}

void main() {
  late List<Map<String, dynamic>> asked;
  late String reply;

  Future<(LocalStore, GoRouter)> open(WidgetTester tester, {bool withData = false}) async {
    tester.view.physicalSize = const Size(1080, 2400);
    tester.view.devicePixelRatio = 2.625;
    addTearDown(tester.view.reset);
    ImagePickerPlatform.instance = FakePicker();
    asked = [];
    final store = LocalStore.inMemory();
    if (withData) loadSampleData(store);
    final app = AppController(store: store, vault: SessionVault())
      ..ready = true
      ..session = const Session(token: 'thb_phone', name: 'asha', deviceId: 1, server: 'https://api.dhelix.site')
      ..api = ThambiApi(token: 'thb_phone', client: MockClient((r) async {
        asked.add(jsonDecode(r.body) as Map<String, dynamic>);
        return http.Response(jsonEncode({'content': [{'type': 'text', 'text': reply}]}), 200);
      }));
    final router = buildRouter(app)..go('/exams/add');
    await tester.pumpWidget(ProviderScope(
      overrides: [appProvider.overrideWith((ref) => app), storeProvider.overrideWith((ref) => store)],
      child: MaterialApp.router(theme: buildTheme(Brightness.light), routerConfig: router),
    ));
    await tester.pumpAndSettle();
    return (store, router);
  }

  Future<void> pickAndRead(WidgetTester tester) async {
    await tester.tap(find.text('Choose screenshots'));
    await tester.pumpAndSettle();
    expect(find.text('2 of 3 · hold and drag to reorder'), findsOneWidget);
    await tester.tap(find.text('Read schedule'));
    await tester.pumpAndSettle();
  }

  testWidgets('two screenshots go in one question; the check sheet lists what was found; save stores them', (tester) async {
    reply = jsonEncode([
      {'subject': 'Biology', 'date': dayFromToday(12), 'start': '10:00', 'venue': 'Room 4', 'source_image': 1, 'confidence': 0.95},
      {'subject': 'Geography', 'date': dayFromToday(15), 'start': '14:00', 'source_image': 2, 'confidence': 0.9},
    ]);
    final (store, router) = await open(tester);
    await pickAndRead(tester);

    expect(asked, hasLength(1), reason: 'one AI call for all the screenshots');
    final content = (asked.single['messages'] as List).single['content'] as List;
    expect(content.where((b) => b['type'] == 'image'), hasLength(2));
    expect(content.firstWhere((b) => b['type'] == 'image')['source']['media_type'], 'image/png');

    expect(find.text('Biology'), findsOneWidget);
    expect(find.text('Geography'), findsOneWidget);
    expect(store.exams(), isEmpty, reason: 'nothing is saved before the student says so');

    await tester.tap(find.text('Looks right, save 2'));
    await tester.pumpAndSettle();
    expect(find.text('2 exams saved'), findsOneWidget);
    await tester.pump(const Duration(milliseconds: 1200));  // the pop-up closes itself
    await tester.pumpAndSettle();
    expect(store.exams().map((e) => e.subject), ['Biology', 'Geography']);
    expect(store.dirtyItems().where((i) => i.kind == 'exam'), hasLength(2));
    expect(router.state.matchedLocation, '/exams');
  });

  testWidgets('an exam already saved is updated, not added twice', (tester) async {
    reply = jsonEncode([
      {'subject': 'physics', 'date': dayFromToday(3), 'start': '10:00', 'confidence': 0.95},
    ]);
    final (store, _) = await open(tester, withData: true);
    await pickAndRead(tester);
    await tester.tap(find.text('Looks right, save 1'));
    await tester.pumpAndSettle();
    await tester.pump(const Duration(milliseconds: 1200));
    await tester.pumpAndSettle();
    final physics = store.exams().where((e) => e.subject.toLowerCase() == 'physics').toList();
    expect(physics, hasLength(1));
    expect(physics.single.id, 'e-physics');
    expect(physics.single.start, '10:00');
  });

  testWidgets('a row without a date blocks saving until it is fixed', (tester) async {
    reply = jsonEncode([
      {'subject': 'Art', 'date': null, 'confidence': 0.4},
      {'subject': 'Music', 'date': dayFromToday(9), 'confidence': 0.95},
    ]);
    final (store, _) = await open(tester);
    await pickAndRead(tester);
    expect(find.text('Add a date to 1 exam to save.'), findsOneWidget);
    expect(store.exams(), isEmpty);
  });

  testWidgets('a reply with no exams in it, or a refusal, is said plainly', (tester) async {
    reply = 'Sorry, I cannot read that picture.';
    await open(tester);
    await pickAndRead(tester);
    expect(find.text('Looks right, save 1'), findsNothing);
    expect(tester.takeException(), isNull);
  });
}
