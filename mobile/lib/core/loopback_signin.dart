// The phone half of signing in with a Thambi account (see rules/signin_callback.dart).
// Only this phone can reach the listener (127.0.0.1); the state stops another page from handing
// over its own sign-in. Nothing here is logged.
import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:url_launcher/url_launcher.dart';

import '../rules/signin_callback.dart';

class LoopbackSignin {
  LoopbackSignin._(this._server, this.state, this._serverOrigin);

  final HttpServer _server;
  final String state;
  final String _serverOrigin;

  int get port => _server.port;

  static Future<LoopbackSignin> start(String server) async {
    final listener = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    return LoopbackSignin._(listener, newSigninState(), originOf(server));
  }

  /// Opens the sign-in page in the browser. False when no browser would open it.
  Future<bool> openBrowser(String server) =>
      launchUrl(signinPageUri(server, port, state), mode: LaunchMode.externalApplication);

  /// The Clerk session token, or null when the time runs out or [cancel] completes first.
  /// Requests that aren't the sign-in get an error page and the wait goes on.
  Future<String?> waitForSession({Duration timeout = const Duration(minutes: 5), Future<void>? cancel}) async {
    final result = Completer<String?>();
    final timer = Timer(timeout, () { if (!result.isCompleted) result.complete(null); });
    unawaited(cancel?.then((_) { if (!result.isCompleted) result.complete(null); }));
    final sub = _server.listen((request) async {
      try {
        final verdict = await _check(request);
        request.response
          ..statusCode = verdict.status
          ..headers.contentType = ContentType.html
          ..headers.set('cache-control', 'no-store')
          ..headers.set('referrer-policy', 'no-referrer')
          ..write(callbackPage(verdict.message));
        await request.response.close();
        if (verdict.session != null && !result.isCompleted) result.complete(verdict.session);
      } catch (_) {
        // A connection that broke off; keep waiting for the real one.
      }
    }, onDone: () { if (!result.isCompleted) result.complete(null); });
    try {
      return await result.future;
    } finally {
      timer.cancel();
      await sub.cancel();
      await _server.close(force: true);
    }
  }

  Future<CallbackVerdict> _check(HttpRequest request) async {
    final bytes = <int>[];
    await for (final chunk in request.timeout(const Duration(seconds: 5))) {
      bytes.addAll(chunk);
      if (bytes.length > maxCallbackBodyBytes) return const CallbackVerdict(413, 'Too long.');
    }
    return checkCallback(
      method: request.method,
      path: request.uri.path,
      origin: request.headers.value('origin'),
      body: utf8.decode(bytes, allowMalformed: true),
      expectedState: state,
      serverOrigin: _serverOrigin,
    );
  }

  Future<void> close() => _server.close(force: true);
}
