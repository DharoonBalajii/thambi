import 'dart:async';
import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/sync_engine.dart';

import 'support/fake_cloud.dart';
import 'support/sample_data.dart';

http.Response json(int status, Object body) => http.Response(jsonEncode(body), status, headers: {'content-type': 'application/json'});

void main() {
  group('API client', () {
    test('pairing sends the code and reads the device token', () async {
      late Map<String, dynamic> sent;
      final api = ThambiApi(client: MockClient((r) async {
        expect(r.url.path, '/v1/devices/pair');
        expect(r.headers.containsKey('authorization'), isFalse);
        sent = jsonDecode(r.body) as Map<String, dynamic>;
        return json(200, {'token': 'thb_phone', 'name': 'asha', 'device_id': 7});
      }));
      final result = await api.pair('ABCDE-FGHJK', 'Android phone');
      expect(sent, {'code': 'ABCDE-FGHJK', 'name': 'Android phone', 'platform': 'android'});
      expect((result.token, result.name, result.deviceId), ('thb_phone', 'asha', 7));
    });

    test("the server's error message reaches the student", () async {
      final api = ThambiApi(client: MockClient((_) async => json(410, {'error': {'type': 'code_expired', 'message': 'That code has run out. Make a new one on your Mac.'}})));
      expect(() => api.pair('ABCDE-FGHJK', 'p'), throwsA(isA<ApiError>().having((e) => e.message, 'message', contains('run out')).having((e) => e.type, 'type', 'code_expired')));
    });

    test('text is read as UTF-8 even when the server names no charset', () async {
      final api = ThambiApi(token: 't', client: MockClient((_) async => http.Response.bytes(utf8.encode(jsonEncode({'name': 'அஷா – today’s'})), 200, headers: {'content-type': 'application/json'})));
      expect((await api.me())['name'], 'அஷா – today’s');
    });

    test('questions are sent without the thinking that would use up the answer', () async {
      final sent = <Map<String, dynamic>>[];
      http.Client cloud() => MockClient((r) async {
            sent.add(jsonDecode(r.body) as Map<String, dynamic>);
            return json(200, {'content': [{'type': 'text', 'text': 'ok'}]});
          });
      final api = ThambiApi(token: 't', client: cloud());
      await api.ask(system: 's', content: [{'type': 'text', 'text': 'q'}]);
      await http.runWithClient(() => api.stream(system: 's', turns: [Turn.student([{'type': 'text', 'text': 'q'}])]).drain<void>(), cloud);
      expect(sent, hasLength(2));
      for (final body in sent) {
        expect(body['thinking'], {'type': 'disabled'});
      }
    });

    test('a server failure without a body gets a plain message', () async {
      final api = ThambiApi(client: MockClient((_) async => http.Response('<html>bad gateway</html>', 502)));
      expect(() => api.me(), throwsA(isA<ApiError>().having((e) => e.message, 'message', contains('not answering'))));
    });

    testWidgets('an answer that is slow is waited for, one that stops in the middle is not', (tester) async {
      final body = StreamController<List<int>>();
      final api = ThambiApi(token: 'thb_phone', client: MockClient.streaming((_, _) async => http.StreamedResponse(body.stream, 200)));
      Object? problem;
      unawaited(api.me().then((_) {}, onError: (Object error) {
        problem = error;
      }));
      await tester.pump(const Duration(seconds: 20));
      body.add(utf8.encode('{"name":'));
      await tester.pump(const Duration(seconds: 20));
      expect(problem, isNull);
      await tester.pump(const Duration(seconds: 20));
      expect(problem, isA<TimeoutException>());
    });

    test('account sign-in sends the Clerk pass, the device and the invite', () async {
      late http.Request seen;
      final api = ThambiApi(client: MockClient((r) async {
        seen = r;
        return json(200, {'token': 'thb_new', 'name': 'asha', 'device_id': 3, 'new_account': false});
      }));
      final result = await api.accountToken('clerk.session.jwt', 'Android phone', invite: '  INV-1 ');
      expect(seen.url.path, '/v1/account/token');
      expect(seen.headers['authorization'], 'Bearer clerk.session.jwt');
      expect(jsonDecode(seen.body), {'device': {'name': 'Android phone', 'platform': 'android'}, 'invite': 'INV-1'});
      expect(result.token, 'thb_new');
    });

    test('account sign-in: invite needed is reported by type', () async {
      final api = ThambiApi(client: MockClient((_) async => json(403, {'error': {'type': 'invite_required', 'message': 'Enter your invite code.'}})));
      expect(() => api.accountToken('jwt', 'p'), throwsA(isA<ApiError>().having((e) => e.type, 'type', 'invite_required')));
    });

    test('account sign-in: an answer without a token is refused', () async {
      final api = ThambiApi(client: MockClient((_) async => json(200, {'name': 'asha'})));
      expect(() => api.accountToken('jwt', 'p'), throwsA(isA<ApiError>()));
    });

    test('ask joins the text blocks of a whole answer', () async {
      final api = ThambiApi(token: 'thb_phone', client: MockClient((r) async {
        expect(r.headers['authorization'], 'Bearer thb_phone');
        return json(200, {'content': [{'type': 'text', 'text': '[{"subject":'}, {'type': 'text', 'text': '"Physics"}]'}]});
      }));
      expect(await api.ask(system: 's', content: [{'type': 'text', 'text': 'q'}]), '[{"subject":"Physics"}]');
    });
  });

  group('sync with Thambi Cloud', () {
    late FakeCloud cloud;
    late LocalStore store;
    late SyncEngine sync;
    setUp(() {
      cloud = FakeCloud();
      store = LocalStore.inMemory();
      sync = SyncEngine(store, ThambiApi(token: 'thb_phone', client: cloud.client()));
    });

    test("the phone's exams and notes go up and stop being dirty", () async {
      loadSampleData(store);
      await sync.run();
      expect(sync.state, SyncState.idle);
      expect(cloud.items.keys, containsAll(['exam/e-physics', 'document/d-physics', 'reading_pos/d-physics']));
      expect(store.dirtyItems(), isEmpty);
      expect(store.syncedRev, cloud.rev);
    });

    test('a note written on the Mac comes down', () async {
      cloud.writeFromMac('document', 'mac-1', '# Biology: cells\n\nCells are small.');
      await sync.run();
      expect(store.document('mac-1')!.title, 'Biology: cells');
    });

    test('a delete on the Mac removes it on the phone', () async {
      loadSampleData(store);
      await sync.run();
      cloud.writeFromMac('document', 'd-chem', null, deleted: true);
      await sync.run();
      expect(store.document('d-chem'), isNull);
    });

    test('many changes come down page by page', () async {
      cloud.pageSize = 3;
      for (var i = 0; i < 10; i++) {
        cloud.writeFromMac('document', 'n$i', '# Note $i');
      }
      await sync.run();
      expect(store.documents(), hasLength(10));
      expect(cloud.requests.where((r) => r == 'GET /v1/sync').length, 4);
    });

    test('a newer copy on the server wins over an older phone edit', () async {
      cloud.writeFromMac('document', 'd1', '# Newer, from the Mac');
      store.applyRemote(const []);
      store.put('document', 'd1', '# Older phone edit');
      // The phone edit is stamped now; the Mac's is 5 seconds ahead.
      await sync.run();
      expect(store.document('d1')!.markdown, '# Newer, from the Mac');
      expect(store.dirtyItems(), isEmpty);
    });

    test('no network: edits stay on the phone and go up later', () async {
      loadSampleData(store);
      cloud.offline = true;
      await sync.run();
      expect(sync.state, SyncState.offline);
      expect(sync.lastError, contains('saved on this phone'));
      expect(store.dirtyItems(), isNotEmpty);
      cloud.offline = false;
      await sync.run();
      expect(sync.state, SyncState.idle);
      expect(store.dirtyItems(), isEmpty);
    });

    test('a removed phone is told it is signed out', () async {
      cloud.signedOut = true;
      await sync.run();
      expect(sync.state, SyncState.signedOut);
    });

    int pushes() => cloud.requests.where((r) => r == 'POST /v1/sync').length;

    test('full space is reported and the rows are not retried forever', () async {
      cloud.full = true;
      loadSampleData(store);
      await sync.run();
      expect(sync.lastError, contains('space is full'));
      expect(store.dirtyItems(), isEmpty);
      expect(store.hasRefused, isTrue);
      await sync.run();
      expect(pushes(), 1);
      expect(sync.lastError, contains('space is full'));
    });

    test('what waited for space goes up when the student deletes something', () async {
      loadSampleData(store);
      await sync.run();
      cloud.full = true;
      store.put('document', 'd-new', '# New');
      await sync.run();
      expect(cloud.items.keys, isNot(contains('document/d-new')));
      cloud.full = false;
      store.remove('document', 'd-chem');
      await sync.run();
      expect(cloud.items.keys, contains('document/d-new'));
      expect(store.hasRefused, isFalse);
      expect(sync.lastError, isNull);
    });

    test('and when another device deletes something, or the app is opened again', () async {
      loadSampleData(store);
      await sync.run();
      cloud.full = true;
      store.put('document', 'd-new', '# New');
      await sync.run();
      cloud.full = false;
      cloud.writeFromMac('document', 'd-chem', null, deleted: true);
      await sync.run();
      expect(cloud.items.keys, contains('document/d-new'));
      expect(sync.lastError, isNull);

      cloud.full = true;
      store.put('document', 'd-newer', '# Newer');
      await sync.run();
      cloud.full = false;
      await SyncEngine(store, ThambiApi(token: 'thb_phone', client: cloud.client())).run();
      expect(cloud.items.keys, contains('document/d-newer'));
    });

    test('still full after a deletion: tried once more, then it waits again', () async {
      loadSampleData(store);
      await sync.run();
      cloud.full = true;
      store.put('document', 'd-new', '# New');
      store.remove('document', 'd-chem');
      await sync.run();
      // The change and the deletion together, then the change alone.
      expect(pushes(), 3);
      expect(store.hasRefused, isTrue);
      expect(sync.lastError, contains('space is full'));
    });

    test('synced data deleted on another device goes from this phone too', () async {
      loadSampleData(store);
      await sync.run();
      expect(store.syncedEpoch, 1);
      cloud.deleteEverything();
      await sync.run();
      expect(store.documents(), isEmpty);
      expect(cloud.items, isEmpty);
      expect(store.syncedEpoch, 2);
      expect(sync.state, SyncState.idle);
      expect(sync.lastError, contains('deleted from another device'));
    });

    test('and what this phone never sent is kept and goes up', () async {
      loadSampleData(store);
      await sync.run();
      cloud.deleteEverything();
      store.put('document', 'd-train', '# Written on the train');
      store.remove('document', 'd-chem');
      await sync.run();
      expect(store.documents().map((d) => d.id), ['d-train']);
      expect(cloud.items.keys, ['document/d-train']);
      expect(store.syncedEpoch, 2);
      expect(store.dirtyItems(), isEmpty);
    });

    test('what the Mac wrote after the deletion comes down', () async {
      loadSampleData(store);
      await sync.run();
      cloud.deleteEverything();
      cloud.writeFromMac('document', 'after', '# After');
      await sync.run();
      expect(store.documents().map((d) => d.id), ['after']);
    });

    test('a server that sends no epoch changes nothing', () async {
      cloud.epoch = null;
      loadSampleData(store);
      await sync.run();
      await sync.run();
      expect(store.syncedEpoch, isNull);
      expect(store.documents(), isNotEmpty);
      expect(sync.lastError, isNull);
    });

    test('runs asked for during a run join it', () async {
      loadSampleData(store);
      final first = sync.run();
      final second = sync.run();
      await Future.wait([first, second]);
      expect(cloud.requests.where((r) => r == 'POST /v1/sync').length, 1);
    });
  });
}
