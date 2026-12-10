// The real listener on 127.0.0.1, posted to the way the browser page does.
import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/loopback_signin.dart';

Future<(int, String)> post(int port, String path, String body, {String? origin}) async {
  final client = HttpClient();
  try {
    final request = await client.postUrl(Uri.parse('http://127.0.0.1:$port$path'));
    request.headers.contentType = ContentType('application', 'x-www-form-urlencoded');
    if (origin != null) request.headers.set('origin', origin);
    request.write(body);
    final response = await request.close();
    return (response.statusCode, await response.transform(utf8.decoder).join());
  } finally {
    client.close(force: true);
  }
}

void main() {
  const server = 'https://api.dhelix.site';
  final session = 'eyJ${'x' * 60}';

  test('wrong tries are refused, then the real hand-over is taken and the listener closes', () async {
    final signin = await LoopbackSignin.start(server);
    final port = signin.port;
    final waiting = signin.waitForSession(timeout: const Duration(seconds: 10));

    final wrongState = await post(port, '/thambi-callback', 'state=${'a' * 43}&session=$session', origin: 'null');
    expect(wrongState.$1, 403);
    final elsewhere = await post(port, '/thambi-callback', 'state=${signin.state}&session=$session', origin: 'https://evil.example');
    expect(elsewhere.$1, 403);
    final notFound = await post(port, '/favicon.ico', '');
    expect(notFound.$1, 404);

    final ok = await post(port, '/thambi-callback', 'state=${signin.state}&session=$session', origin: 'null');
    expect(ok.$1, 200);
    expect(ok.$2, contains('Go back to the Thambi app'));
    expect(await waiting, session);

    await expectLater(post(port, '/thambi-callback', 'state=${signin.state}&session=$session'), throwsA(isA<SocketException>()));
  });

  test('only listens on this device', () async {
    final signin = await LoopbackSignin.start(server);
    expect(signin.port, greaterThan(1023));
    await signin.close();
  });

  test('gives up after the time limit or when cancelled', () async {
    final a = await LoopbackSignin.start(server);
    expect(await a.waitForSession(timeout: const Duration(milliseconds: 100)), isNull);
    final b = await LoopbackSignin.start(server);
    expect(await b.waitForSession(cancel: Future<void>.delayed(const Duration(milliseconds: 50))), isNull);
  });

  test('an oversized post is refused', () async {
    final signin = await LoopbackSignin.start(server);
    final waiting = signin.waitForSession(timeout: const Duration(seconds: 5));
    final big = await post(signin.port, '/thambi-callback', 'state=${signin.state}&session=${'x' * 20000}');
    expect(big.$1, 413);
    await signin.close();
    expect(await waiting.timeout(const Duration(seconds: 1)), isNull);  // closing ends the wait at once
  });
}
