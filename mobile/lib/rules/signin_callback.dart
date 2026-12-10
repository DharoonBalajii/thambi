// What the phone accepts on its one-time sign-in listener (pure, unit-tested).
//
// Signing in with a Thambi account happens in the browser (RFC 8252): the phone listens on
// 127.0.0.1 at a port the system picks, opens the server's /account/phone page with that port and a
// random state, and the page posts the state and a short-lived Clerk session token back to
// http://127.0.0.1:<port>/thambi-callback. Same rules as the Windows app's LoopbackSignin.
import 'dart:convert';
import 'dart:math';

const signinCallbackPath = '/thambi-callback';
const maxCallbackBodyBytes = 16 * 1024;

/// 43 random URL-safe characters (256 bits).
String newSigninState([Random? random]) {
  final r = random ?? Random.secure();
  final bytes = List<int>.generate(32, (_) => r.nextInt(256));
  return base64Url.encode(bytes).replaceAll('=', '');
}

/// The browser page the phone opens.
Uri signinPageUri(String server, int port, String state) =>
    Uri.parse('$server/account/phone').replace(queryParameters: {'port': '$port', 'state': state});

class CallbackVerdict {
  const CallbackVerdict(this.status, this.message, [this.session]);
  final int status;
  final String message;

  /// The Clerk session token, only when the sign-in is accepted.
  final String? session;
}

/// Decides what to do with one request to the listener. [origin] is the Origin header, if any:
/// with the page's no-referrer policy a browser sends "null"; any real origin must be the server's.
CallbackVerdict checkCallback({
  required String method,
  required String path,
  required String? origin,
  required String body,
  required String expectedState,
  required String serverOrigin,
}) {
  if (method != 'POST' || path != signinCallbackPath) return const CallbackVerdict(404, 'Nothing here.');
  if (origin != null && origin != 'null' && origin.toLowerCase() != serverOrigin.toLowerCase()) {
    return const CallbackVerdict(403, 'That sign-in came from somewhere else.');
  }
  Map<String, String> form;
  try {
    form = Uri.splitQueryString(body);
  } catch (_) {
    return const CallbackVerdict(400, "That wasn't a sign-in.");
  }
  final state = form['state'];
  if (state == null || !sameState(state, expectedState)) {
    return const CallbackVerdict(403, 'That sign-in was for another try. Start again from Thambi.');
  }
  final session = form['session'];
  if (session == null || session.length < 20 || session.length > 8192) {
    return const CallbackVerdict(400, "The sign-in didn't come through. Start again from Thambi.");
  }
  return CallbackVerdict(200, 'Signed in. Go back to the Thambi app.', session);
}

/// Compares in time that does not depend on where the strings differ.
bool sameState(String given, String expected) {
  final a = utf8.encode(given);
  final b = utf8.encode(expected);
  if (a.length != b.length) return false;
  var diff = 0;
  for (var i = 0; i < a.length; i++) {
    diff |= a[i] ^ b[i];
  }
  return diff == 0;
}

/// "https://api.dhelix.site/x" -> "https://api.dhelix.site".
String originOf(String server) {
  final u = Uri.parse(server);
  return u.hasPort ? '${u.scheme}://${u.host}:${u.port}' : '${u.scheme}://${u.host}';
}

/// A tiny page the browser shows after the hand-over. [message] is one of ours, never user text.
String callbackPage(String message) => '<!doctype html><html lang="en"><head><meta charset="utf-8">'
    '<meta name="viewport" content="width=device-width, initial-scale=1"><title>Thambi</title>'
    '<style>:root{color-scheme:light dark}body{font:17px/1.5 system-ui,sans-serif;max-width:440px;margin:64px auto;padding:0 20px}</style>'
    '</head><body><p>${const HtmlEscape().convert(message)}</p></body></html>';
