// Adding an exam schedule: two fake screenshots, one fake AI reading, the check sheet, save.
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:image/image.dart' as img;
import 'package:image_picker_platform_interface/image_picker_platform_interface.dart';
import 'package:plugin_platform_interface/plugin_platform_interface.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/app_controller.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/pictures.dart';
import 'package:thambi_phone/core/session.dart';
import 'package:thambi_phone/design/tokens.dart';
import 'package:thambi_phone/features/exams/add_schedule_screen.dart';
import 'package:thambi_phone/main.dart';
import 'package:thambi_phone/rules/exam.dart';

import 'support/sample_data.dart';

/// A photo of a timetable, with a note inside it that must not leave the phone.
Uint8List photo(int width, int height) {
  final plain = img.encodeJpg(img.Image(width: width, height: height));
  final note = ascii.encode('GPS 13.0827 80.2707');
  return Uint8List.fromList([...plain.sublist(0, 2), 0xFF, 0xFE, 0, note.length + 2, ...note, ...plain.sublist(2)]);
}

class FakePicker extends ImagePickerPlatform with MockPlatformInterfaceMixin {
  FakePicker(this.pictures);
  final List<Uint8List> pictures;
  @override
  Future<List<XFile>> getMultiImageWithOptions({MultiImagePickerOptions options = const MultiImagePickerOptions()}) async =>
      [for (final (i, bytes) in pictures.indexed) XFile.fromData(bytes, name: 'shot$i.jpg', mimeType: 'image/jpeg')];
}

void main() {
  late List<Map<String, dynamic>> asked;
  late String reply;

  // The work in another isolate would not end while a widget test waits.
  setUp(() => Pictures.inBackground = false);
  tearDown(() => Pictures.inBackground = true);

  Future<(LocalStore, GoRouter)> open(WidgetTester tester, {bool withData = false, List<Uint8List>? pictures, Size size = const Size(1080, 2400), double textScale = 1}) async {
    tester.view.physicalSize = size;
    tester.view.devicePixelRatio = 2.625;
    tester.platformDispatcher.textScaleFactorTestValue = textScale;
    addTearDown(tester.view.reset);
    addTearDown(tester.platformDispatcher.clearTextScaleFactorTestValue);
    ImagePickerPlatform.instance = FakePicker(pictures ?? [photo(40, 60), photo(30, 50)]);
    asked = [];
    final store = agreedStore();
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
    await tester.ensureVisible(find.text('Choose screenshots'));
    await tester.pumpAndSettle();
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
    for (final block in content.where((b) => b['type'] == 'image')) {
      expect(block['source']['media_type'], 'image/jpeg');
      expect(latin1.decode(base64Decode(block['source']['data'] as String)), isNot(contains('GPS')), reason: 'where it was taken stays on the phone');
    }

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

  testWidgets('the syllabus and the reminders of a saved exam survive reading the timetable again', (tester) async {
    reply = jsonEncode([
      {'subject': 'Physics', 'date': dayFromToday(3), 'start': '10:00', 'confidence': 0.95},
    ]);
    final (store, _) = await open(tester, withData: true);
    store.putExam(store.exam('e-physics')!.copyWith(topics: const [ExamTopic('Motion', done: true)], reminders: const ['d1']));
    await pickAndRead(tester);
    await tester.tap(find.text('Looks right, save 1'));
    await tester.pumpAndSettle();
    await tester.pump(const Duration(milliseconds: 1200));
    await tester.pumpAndSettle();
    final physics = store.exam('e-physics')!;
    expect(physics.start, '10:00');
    expect(physics.venue, 'Hall A');
    expect(physics.topics, const [ExamTopic('Motion', done: true)]);
    expect(physics.reminders, ['d1']);
  });

  testWidgets('a big photo is made smaller before it is sent', (tester) async {
    reply = '[]';
    await open(tester, pictures: [photo(400, 2000)]);
    await tester.tap(find.text('Choose screenshots'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Read schedule'));
    await tester.pumpAndSettle();
    final content = (asked.single['messages'] as List).single['content'] as List;
    final sent = img.decodeJpg(base64Decode(content.firstWhere((b) => b['type'] == 'image')['source']['data'] as String))!;
    expect((sent.width, sent.height), (320, 1600));
  });

  testWidgets('a file that is no picture is said, and the others stay', (tester) async {
    await open(tester, pictures: [photo(40, 60), Uint8List.fromList([1, 2, 3, 4])]);
    await tester.tap(find.text('Choose screenshots'));
    await tester.pumpAndSettle();
    expect(find.text('1 of 3 · hold and drag to reorder'), findsOneWidget);
    expect(find.textContaining('could not be read'), findsOneWidget);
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

  for (final (name, size, textScale) in const [
    ('held sideways', Size(2400, 1080), 1.0),
    ('held sideways with large letters', Size(2400, 1080), 2.0),
    ('small with large letters', Size(945, 1680), 2.0),
  ]) {
    testWidgets('on a phone $name the schedule can be read and checked', (tester) async {
      reply = jsonEncode([
        {'subject': 'Biology', 'date': dayFromToday(12), 'start': '10:00', 'confidence': 0.95},
      ]);
      await open(tester, size: size, textScale: textScale);
      await pickAndRead(tester);
      expect(find.byType(VerifySheet), findsOneWidget);
      expect(find.text('Looks right, save 1').hitTestable(), findsOneWidget);
      expect(tester.takeException(), isNull);
    });
  }
}
