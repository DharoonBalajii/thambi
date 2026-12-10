import 'dart:math';

import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/signin_callback.dart';

void main() {
  const server = 'https://api.dhelix.site';
  final state = newSigninState(Random(1));
  final session = 'eyJ${'a' * 40}';
  String body({String? s, String? token}) => 'state=${Uri.encodeQueryComponent(s ?? state)}&session=${Uri.encodeQueryComponent(token ?? session)}';
  CallbackVerdict check({String method = 'POST', String path = signinCallbackPath, String? origin = 'null', String? form}) =>
      checkCallback(method: method, path: path, origin: origin, body: form ?? body(), expectedState: state, serverOrigin: originOf(server));

  group('phone sign-in hand-over', () {
    test('the state is 43 URL-safe characters and differs each time', () {
      expect(state, matches(RegExp(r'^[A-Za-z0-9_-]{43}$')));
      expect(newSigninState(), isNot(newSigninState()));
    });

    test('the page address carries the port and state', () {
      final uri = signinPageUri(server, 50123, state);
      expect(uri.path, '/account/phone');
      expect(uri.queryParameters, {'port': '50123', 'state': state});
    });

    test('accepts the right post, from the server or with no origin', () {
      expect(check().session, session);
      expect(check(origin: null).session, session);
      expect(check(origin: 'https://API.dhelix.site').session, session);
    });

    test('refuses anything else and keeps no token', () {
      expect(check(method: 'GET').status, 404);
      expect(check(path: '/favicon.ico').status, 404);
      expect(check(origin: 'https://evil.example').status, 403);
      expect(check(form: body(s: 'x' * 43)).status, 403);
      expect(check(form: 'session=$session').status, 403);
      expect(check(form: body(token: 'short')).status, 400);
      expect(check(form: body(token: 'a' * 9000)).status, 400);
      for (final v in [check(method: 'GET'), check(origin: 'https://evil.example'), check(form: body(s: 'nope'))]) {
        expect(v.session, isNull);
      }
    });

    test('state comparison', () {
      expect(sameState(state, state), isTrue);
      expect(sameState('${state}x', state), isFalse);
      expect(sameState('', state), isFalse);
    });

    test('the thank-you page escapes its text', () {
      expect(callbackPage('<b>'), contains('&lt;b&gt;'));
    });
  });
}
