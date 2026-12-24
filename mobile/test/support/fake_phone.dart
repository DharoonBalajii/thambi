// Stand-ins for the tests of Ask, scanning and listening: a Thambi Cloud that answers questions
// (piece by piece when a test wants that), a camera and gallery, and the phone's voice and hearing.
import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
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
import 'package:thambi_phone/core/pictures.dart';
import 'package:thambi_phone/core/session.dart';
import 'package:thambi_phone/design/tokens.dart';
import 'package:thambi_phone/main.dart';

import 'sample_data.dart';

/// One piece of an answer as the server sends it.
List<int> piece(String text) => utf8.encode('event: content_block_delta\ndata: ${jsonEncode({'type': 'content_block_delta', 'delta': {'type': 'text_delta', 'text': text}})}\n\n');

/// The end of an answer.
List<int> ending([String reason = 'end_turn']) => utf8.encode('event: message_delta\ndata: ${jsonEncode({'type': 'message_delta', 'delta': {'stop_reason': reason}})}\n\nevent: message_stop\ndata: {"type":"message_stop"}\n\n');

class AskCloud {
  /// What was asked, exactly as it arrived.
  final asked = <Map<String, dynamic>>[];
  final kinds = <String?>[];
  final reports = <Map<String, dynamic>>[];

  String answer = 'A short answer.';
  String stopReason = 'end_turn';

  /// When set, the test writes the answer itself.
  StreamController<List<int>>? pieces;
  bool offline = false;

  /// Status, type and message of a refusal of the next questions.
  (int, String, String)? refusal;

  /// The same for reports.
  (int, String, String)? reportRefusal;
  int questionsLeft = 38;
  int uploadsLeft = 20;

  http.Client client() => MockClient.streaming((request, body) async {
        final sent = await body.bytesToString();
        if (offline) throw http.ClientException('no network');
        switch ('${request.method} ${request.url.path}') {
          case 'GET /v1/me':
            return _json(200, {'left': {'questions': questionsLeft, 'uploads': uploadsLeft}});
          case 'POST /v1/reports':
            final refusal = reportRefusal;
            if (refusal != null) return _refuse(refusal);
            reports.add(jsonDecode(sent) as Map<String, dynamic>);
            return _json(201, {'sent': true});
          case 'POST /v1/messages':
            asked.add(jsonDecode(sent) as Map<String, dynamic>);
            kinds.add(request.headers['x-thambi-kind']);
            final refusal = this.refusal;
            if (refusal != null) return _refuse(refusal);
            questionsLeft--;
            return http.StreamedResponse(pieces?.stream ?? Stream.fromIterable([piece(answer), ending(stopReason)]), 200,
                headers: {'content-type': 'text/event-stream', 'x-thambi-questions-left': '$questionsLeft', 'x-thambi-uploads-left': '$uploadsLeft'});
          default:
            return _refuse((404, 'not_found_error', 'Not found.'));
        }
      });

  static http.StreamedResponse _json(int status, Object body) => http.StreamedResponse(Stream.value(utf8.encode(jsonEncode(body))), status, headers: {'content-type': 'application/json'});
  static http.StreamedResponse _refuse((int, String, String) refusal) => _json(refusal.$1, {'type': 'error', 'error': {'type': refusal.$2, 'message': refusal.$3}});
}

/// A small photograph, with the words a camera writes next to it.
Uint8List photo({int width = 60, int height = 40, int shade = 0}) {
  final picture = img.Image(width: width, height: height)..clear(img.ColorRgb8(shade, shade, shade));
  final plain = img.encodeJpg(picture);
  final notes = [
    ...ascii.encode('Exif'), 0, 0,
    ...ascii.encode('MM'), 0, 42, 0, 0, 0, 8, // big-endian, first list at byte 8
    0, 1, // one entry
    0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0, // held upright
    0, 0, 0, 0,
    ...ascii.encode('GPS 13.0827 80.2707'),
  ];
  return Uint8List.fromList([...plain.sublist(0, 2), 0xFF, 0xE1, (notes.length + 2) >> 8, (notes.length + 2) & 0xFF, ...notes, ...plain.sublist(2)]);
}

bool holds(List<int> bytes, String word) => latin1.decode(bytes).contains(word);

/// The camera and the gallery. The camera gives the first of [photos], the gallery all of them.
class FakePicker extends ImagePickerPlatform with MockPlatformInterfaceMixin {
  FakePicker(this.photos);
  List<Uint8List> photos;
  bool refusesCamera = false;
  final sources = <ImageSource>[];

  XFile _file(int i) => XFile.fromData(photos[i], name: 'photo$i.jpg', mimeType: 'image/jpeg');

  @override
  Future<XFile?> getImageFromSource({required ImageSource source, ImagePickerOptions options = const ImagePickerOptions()}) async {
    sources.add(source);
    if (refusesCamera && source == ImageSource.camera) throw PlatformException(code: 'camera_access_denied');
    return photos.isEmpty ? null : _file(0);
  }

  @override
  Future<List<XFile>> getMultiImageWithOptions({MultiImagePickerOptions options = const MultiImagePickerOptions()}) async {
    sources.add(ImageSource.gallery);
    return [for (var i = 0; i < photos.length; i++) _file(i)];
  }
}

/// The Kotlin side of `thambi/voice`.
class FakeVoice {
  FakeVoice(this._tester, {this.hearing = 'phone'}) {
    _messenger.setMockMethodCallHandler(_channel, (call) async {
      calls.add(call);
      return call.method == 'hearing' ? hearing : null;
    });
    addTearDown(() => _messenger.setMockMethodCallHandler(_channel, null));
  }
  final WidgetTester _tester;
  final String hearing;
  static const _channel = MethodChannel('thambi/voice');

  /// What the app asked for, in order.
  final calls = <MethodCall>[];
  List<String> get names => [for (final call in calls) call.method];
  MethodCall last(String method) => calls.lastWhere((call) => call.method == method);

  TestDefaultBinaryMessenger get _messenger => _tester.binding.defaultBinaryMessenger;

  /// Android tells the app something.
  Future<void> tell(String event, [Object? value]) async {
    await _messenger.handlePlatformMessage(_channel.name, const StandardMethodCodec().encodeMethodCall(MethodCall(event, value)), (_) {});
    await _tester.pump();
  }
}

/// The app on a phone-sized screen, signed in, with [cloud] behind it.
class PhoneHarness {
  PhoneHarness({AskCloud? cloud, bool withData = false}) : cloud = cloud ?? AskCloud() {
    if (withData) loadSampleData(store);
    app
      ..ready = true
      ..session = const Session(token: 'thb_phone', name: 'asha', deviceId: 1, server: 'https://api.dhelix.site')
      ..api = ThambiApi(token: 'thb_phone', client: this.cloud.client());
  }
  final AskCloud cloud;
  final store = agreedStore();
  late final app = AppController(store: store, vault: SessionVault());
  late final GoRouter router = buildRouter(app);

  Future<void> open(WidgetTester tester, String location, {Brightness brightness = Brightness.light, double textScale = 1, Size size = const Size(1080, 2400)}) async {
    tester.view.physicalSize = size;
    tester.view.devicePixelRatio = 2.625;
    tester.platformDispatcher.textScaleFactorTestValue = textScale;
    addTearDown(tester.view.reset);
    addTearDown(tester.platformDispatcher.clearTextScaleFactorTestValue);
    Pictures.inBackground = false;
    addTearDown(() => Pictures.inBackground = true);
    router.go(location);
    await tester.pumpWidget(ProviderScope(
      overrides: [appProvider.overrideWith((ref) => app), storeProvider.overrideWith((ref) => store)],
      child: MaterialApp.router(theme: buildTheme(brightness), routerConfig: router),
    ));
    await arrive(tester);
  }
}

/// Lets answers arrive: the page gathers their pieces for a moment before it shows them.
Future<void> arrive(WidgetTester tester) async {
  for (var i = 0; i < 6; i++) {
    await tester.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 1)));
    await tester.pump(const Duration(milliseconds: 50));
  }
  await tester.pumpAndSettle();
}

/// Runs [test] with every connection going to [cloud].
Future<void> withCloud(AskCloud cloud, Future<void> Function() test) => http.runWithClient(test, cloud.client);
