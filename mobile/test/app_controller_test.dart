// Signing in (pairing), keeping the session in secure storage, and signing out, against a fake
// Thambi Cloud.
import 'dart:convert';

import 'package:flutter/services.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:thambi_phone/core/app_controller.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/session.dart';
import 'package:thambi_phone/rules/policy.dart';

import 'support/sample_data.dart';

/// Android lost the key to its safe storage.
class _LostVault extends SessionVault {
  @override
  Future<Session?> load() async => throw PlatformException(code: 'read');
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  late List<String> calls;
  late http.Client cloud;

  setUp(() {
    FlutterSecureStorage.setMockInitialValues({});
    calls = [];
    cloud = MockClient((r) async {
      calls.add('${r.method} ${r.url.path}');
      return switch ('${r.method} ${r.url.path}') {
        'POST /v1/devices/pair' => http.Response(jsonEncode({'token': 'thb_phone', 'name': 'asha', 'device_id': 9}), 200),
        'GET /v1/sync' => http.Response(jsonEncode({'rev': 0, 'more': false, 'items': []}), 200),
        'POST /v1/sync' => http.Response(jsonEncode({'rev': 1, 'results': []}), 200),
        'PUT /v1/devices/me' => http.Response('{}', 200),
        'DELETE /v1/devices/9' => http.Response('{}', 200),
        _ => http.Response(jsonEncode({'error': {'type': 'not_found_error', 'message': 'Not found.'}}), 404),
      };
    });
  });

  test('a fresh phone starts signed out', () => http.runWithClient(() async {
        final app = AppController(store: agreedStore(), vault: SessionVault());
        await app.start();
        expect(app.ready, isTrue);
        expect(app.signedIn, isFalse);
        expect(app.push.available, isFalse, reason: 'no Firebase in tests');
      }, () => cloud));

  test('pairing signs in, keeps the token in secure storage, and syncs at once', () => http.runWithClient(() async {
        final app = AppController(store: agreedStore(), vault: SessionVault());
        await app.start();
        await app.pair('ABCDE-FGHJK', 'Android phone');
        expect(app.signedIn, isTrue);
        expect(app.session!.name, 'asha');
        await app.sync!.run();
        expect(calls, containsAll(['POST /v1/devices/pair', 'GET /v1/sync']));
        final saved = await SessionVault().load();
        expect(saved!.token, 'thb_phone');
        expect(saved.deviceId, 9);
      }, () => cloud));

  test('a saved session is picked up on the next launch', () => http.runWithClient(() async {
        await SessionVault().save(const Session(token: 'thb_phone', name: 'asha', deviceId: 9, server: 'https://api.dhelix.site'));
        final app = AppController(store: agreedStore(), vault: SessionVault());
        await app.start();
        expect(app.signedIn, isTrue);
        expect(app.api!.token, 'thb_phone');
      }, () => cloud));

  test('a stored value that is not a Thambi token is ignored', () async {
    FlutterSecureStorage.setMockInitialValues({'token': 'something-else', 'name': 'x'});
    expect(await SessionVault().load(), isNull);
  });

  test('signing out removes the phone from the account and deletes its copy', () => http.runWithClient(() async {
        final store = agreedStore();
        final app = AppController(store: store, vault: SessionVault());
        await app.start();
        await app.pair('ABCDE-FGHJK', 'Android phone');
        loadSampleData(store);
        await app.signOut();
        expect(calls, contains('DELETE /v1/devices/9'));
        expect(app.signedIn, isFalse);
        expect(store.exams(), isEmpty);
        expect(store.documents(), isEmpty);
        expect(await SessionVault().load(), isNull);
      }, () => cloud));

  test('sign out still clears the phone when the server cannot be reached', () async {
    final store = agreedStore();
    final app = AppController(store: store, vault: SessionVault());
    await http.runWithClient(() async {
      await app.start();
      await app.pair('ABCDE-FGHJK', 'Android phone');
    }, () => cloud);
    loadSampleData(store);
    await http.runWithClient(() => app.signOut(), () => MockClient((_) async => throw http.ClientException('offline')));
    expect(app.signedIn, isFalse);
    expect(store.exams(), isEmpty);
  });

  test('when the server says this phone was removed, it signs itself out', () async {
    final store = agreedStore();
    final app = AppController(store: store, vault: SessionVault());
    await http.runWithClient(() async {
      await app.start();
      await app.pair('ABCDE-FGHJK', 'Android phone');
      await app.sync!.run();
    }, () => cloud);
    loadSampleData(store);
    final removed = MockClient((_) async => http.Response(jsonEncode({'error': {'type': 'authentication_error', 'message': 'Signed out.'}}), 401));
    // The next sync runs with a client the server refuses.
    await http.runWithClient(() async {
      await SessionVault().save(app.session!);
      final relaunched = AppController(store: store, vault: SessionVault());
      await relaunched.start();
      await relaunched.sync!.run();
      await Future<void>.delayed(Duration.zero);
      expect(relaunched.signedIn, isFalse);
      expect(store.exams(), isEmpty);
    }, () => removed);
  });

  test('nothing is sent before the privacy policy is agreed to', () => http.runWithClient(() async {
        await SessionVault().save(const Session(token: 'thb_phone', name: 'asha', deviceId: 9, server: 'https://api.dhelix.site'));
        final store = LocalStore.inMemory();
        final app = AppController(store: store, vault: SessionVault());
        await app.start();
        await pumpEventQueue();
        expect(app.signedIn, isTrue);
        expect(app.inUse, isFalse);
        expect(app.sync, isNull);
        expect(calls, isEmpty);

        app.settings.agreedPolicy = currentPolicyVersion;
        await app.sync!.run();
        expect(app.inUse, isTrue);
        expect(calls, contains('GET /v1/sync'));
      }, () => cloud));

  test('an older agreement is asked for again', () {
    final store = LocalStore.inMemory();
    final app = AppController(store: store, vault: SessionVault());
    app.settings.agreedPolicy = currentPolicyVersion - 1;
    expect(app.hasAgreed, isFalse);
    app.settings.agreedPolicy = currentPolicyVersion;
    expect(app.hasAgreed, isTrue);
  });

  test('with sync off the phone keeps its copy and sends nothing; on again it catches up', () => http.runWithClient(() async {
        final store = agreedStore();
        final app = AppController(store: store, vault: SessionVault());
        await app.start();
        await app.pair('ABCDE-FGHJK', 'Android phone');
        await app.sync!.run();
        app.settings.syncOn = false;
        expect(app.sync, isNull);
        calls.clear();
        loadSampleData(store);
        await pumpEventQueue();
        expect(calls, isEmpty);
        expect(store.exams(), isNotEmpty);

        app.settings.syncOn = true;
        await app.sync!.run();
        expect(calls, contains('POST /v1/sync'));
      }, () => cloud));

  test('an edit right after something that stays on the phone is sent too', () => http.runWithClient(() async {
        final store = agreedStore();
        final app = AppController(store: store, vault: SessionVault());
        await app.start();
        await app.pair('ABCDE-FGHJK', 'Android phone');
        await app.sync!.run();
        calls.clear();
        store.putHere('document', 'here', '# Stays here');
        store.put('document', 'd1', '# A note');
        // It waits two seconds for more edits.
        await Future<void>.delayed(const Duration(milliseconds: 2300));
        expect(calls, contains('POST /v1/sync'));
      }, () => cloud));

  test('a sign-in that cannot be read any more asks for a new one', () async {
    final app = AppController(store: agreedStore(), vault: _LostVault());
    await app.start();
    expect(app.ready, isTrue);
    expect(app.signedIn, isFalse);
  });

  test('signing out asks the next student for the policy, but does not show the welcome pages again', () => http.runWithClient(() async {
        final app = AppController(store: agreedStore(), vault: SessionVault());
        await app.start();
        await app.pair('ABCDE-FGHJK', 'Android phone');
        app.settings.appLock = true;
        await app.signOut();
        expect(app.settings.welcomeDone, isTrue);
        expect(app.hasAgreed, isFalse);
        expect(app.settings.appLock, isFalse, reason: 'the last student\'s choices are gone');
      }, () => cloud));
}
