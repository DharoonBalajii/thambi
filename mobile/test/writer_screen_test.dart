// "Write for me" end to end on the phone, with a fake Thambi Cloud that plans 3 sections and
// streams each one as server-sent events.
import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/app_controller.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/session.dart';
import 'package:thambi_phone/design/tokens.dart';
import 'package:thambi_phone/main.dart';

import 'support/sample_data.dart';

String sse(String text) => [
      'event: message_start\ndata: {"type":"message_start"}\n\n',
      for (final word in text.split(' ')) 'event: content_block_delta\ndata: ${jsonEncode({'type': 'content_block_delta', 'delta': {'type': 'text_delta', 'text': '$word '}})}\n\n',
      'event: message_delta\ndata: {"type":"message_delta","delta":{"stop_reason":"end_turn"}}\n\n',
      'event: message_stop\ndata: {"type":"message_stop"}\n\n',
    ].join();

class WriterCloud {
  int sections = 0;
  bool failPlan = false;

  /// When set, a plan is sent only once this is done.
  Completer<void>? plan;
  http.Client client() => MockClient.streaming((request, body) async {
        final sent = jsonDecode(await body.bytesToString()) as Map<String, dynamic>;
        if (failPlan) {
          return http.StreamedResponse(Stream.value(utf8.encode(jsonEncode({'error': {'type': 'rate_limit_error', 'message': 'You have used today’s questions.'}}))), 429);
        }
        if (sent['stream'] != true) {
          await plan?.future;
          final outline = '# Photosynthesis\n## Light reactions\n## Dark reactions\n## Why it matters';
          return http.StreamedResponse(Stream.value(utf8.encode(jsonEncode({'content': [{'type': 'text', 'text': outline}]}))), 200);
        }
        sections++;
        final heading = ['Light reactions', 'Dark reactions', 'Why it matters'][sections - 1];
        return http.StreamedResponse(Stream.value(utf8.encode(sse('## $heading\n\nPlants turn light into sugar in section $sections.'))), 200,
            headers: {'content-type': 'text/event-stream'});
      });
}

void main() {
  Future<(LocalStore, GoRouter)> open(WidgetTester tester, WriterCloud cloud) async {
    tester.view.physicalSize = const Size(1080, 2400);
    tester.view.devicePixelRatio = 2.625;
    addTearDown(tester.view.reset);
    final store = agreedStore();
    final app = AppController(store: store, vault: SessionVault())
      ..ready = true
      ..session = const Session(token: 'thb_phone', name: 'asha', deviceId: 1, server: 'https://api.dhelix.site')
      ..api = ThambiApi(token: 'thb_phone', client: cloud.client());
    final router = buildRouter(app)..go('/write');
    await tester.pumpWidget(ProviderScope(
      overrides: [appProvider.overrideWith((ref) => app), storeProvider.overrideWith((ref) => store)],
      child: MediaQuery(data: const MediaQueryData(disableAnimations: true), child: MaterialApp.router(theme: buildTheme(Brightness.light), routerConfig: router)),
    ));
    await tester.pumpAndSettle();
    return (store, router);
  }

  testWidgets('a topic becomes an outline, then three sections written in order, then a saved note', (tester) async {
    final cloud = WriterCloud();
    await http.runWithClient(() async {
      final (store, router) = await open(tester, cloud);
      expect(find.text('Write for me'), findsWidgets);
      await tester.enterText(find.byType(TextField), 'Photosynthesis');
      await tester.pump();
      await tester.tap(find.text('Write'));
      for (var i = 0; i < 100 && find.text('Save note').evaluate().isEmpty; i++) {
        await tester.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 20)));
        await tester.pump(const Duration(milliseconds: 50));
      }
      expect(cloud.sections, 3);
      await tester.tap(find.text('Save note'));
      await tester.pumpAndSettle();
      final doc = store.documents().single;
      expect(doc.title, 'Photosynthesis');
      expect(doc.markdown.indexOf('## Light reactions'), lessThan(doc.markdown.indexOf('## Dark reactions')));
      expect(doc.markdown, contains('section 3'));
      expect(router.state.matchedLocation, startsWith('/notes/'));
      expect(store.dirtyItems().where((i) => i.kind == 'document'), hasLength(1));
    }, cloud.client);
  });

  testWidgets('a refusal from Thambi Cloud is shown and nothing is saved', (tester) async {
    final cloud = WriterCloud()..failPlan = true;
    final (store, _) = await open(tester, cloud);
    await tester.enterText(find.byType(TextField), 'Photosynthesis');
    await tester.pump();
    await tester.tap(find.text('Write'));
    for (var i = 0; i < 20; i++) {
      await tester.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 10)));
      await tester.pump(const Duration(milliseconds: 50));
    }
    expect(find.textContaining('today’s questions'), findsOneWidget);
    expect(store.documents(), isEmpty);
  });

  testWidgets('Stop while planning, then Write again: only the second one is written', (tester) async {
    final cloud = WriterCloud()..plan = Completer<void>();
    await http.runWithClient(() async {
      final (store, _) = await open(tester, cloud);
      await tester.enterText(find.byType(TextField), 'Photosynthesis');
      await tester.pump();
      await tester.tap(find.text('Write'));
      await tester.pump();
      await tester.tap(find.text('Stop'));
      await tester.pump();
      await tester.tap(find.text('Write'));
      await tester.pump();
      // Both plans arrive now.
      cloud.plan!.complete();
      for (var i = 0; i < 100 && find.text('Save note').evaluate().isEmpty; i++) {
        await tester.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 20)));
        await tester.pump(const Duration(milliseconds: 50));
      }
      expect(cloud.sections, 3);
      await tester.tap(find.text('Save note'));
      await tester.pumpAndSettle();
      expect('## Light reactions'.allMatches(store.documents().single.markdown), hasLength(1));
    }, cloud.client);
  });

  testWidgets('Write stays off until there is a topic', (tester) async {
    await open(tester, WriterCloud());
    final button = tester.widget<ButtonStyleButton>(find.ancestor(of: find.text('Write'), matching: find.byWidgetPredicate((w) => w is ButtonStyleButton)));
    expect(button.onPressed, isNull);
  });
}
