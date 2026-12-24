// Crash reports from the phone app, without a package: what may be in one is in
// rules/crash_scrub.dart. A report waits in one small file and is sent when Thambi is opened the
// next time. Nothing is written or sent before the student agreed to the privacy policy, nor with
// the switch off, nor in a build without an address (--dart-define=THAMBI_CRASH_DSN=...).
import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:flutter/foundation.dart';
import 'package:http/http.dart' as http;
import 'package:path/path.dart' as p;
import 'package:uuid/uuid.dart';

import '../rules/crash_scrub.dart';
import '../rules/policy.dart';
import '../rules/sent_counts.dart';
import 'phone_parts.dart';
import 'phone_settings.dart';
import 'sent_counter.dart';

class CrashReports {
  CrashReports({required this.settings, required this.sent, required Directory folder, http.Client Function()? client})
      : _file = File(p.join(folder.path, 'crash-reports.json')),
        _client = client ?? http.Client.new {
    settings.addListener(_onSettings);
    _onSettings();
  }

  /// Where reports go. Null in normal builds: then there is nothing to switch on.
  static CrashAddress? address = CrashAddress.parse(const String.fromEnvironment('THAMBI_CRASH_DSN'));
  static bool get isSetUp => address != null;

  static const perDay = 5;
  static const _mostWaiting = 20;
  static const _tooOld = Duration(days: 30);
  static const _timeout = Duration(seconds: 20);

  final PhoneSettings settings;
  final SentCounter sent;
  final File _file;
  final http.Client Function() _client;
  bool _sending = false;

  String version = '0';
  String? android;

  @visibleForTesting
  DateTime Function() now = DateTime.now;

  bool get _allowed => isSetUp && settings.crashReports && settings.agreedPolicy >= currentPolicyVersion;

  /// Called once, before the first screen: from here on, what fails is written down.
  static void start({required PhoneSettings settings, required SentCounter sent, required Directory folder}) {
    final reports = CrashReports(settings: settings, sent: sent, folder: folder);
    final shown = FlutterError.onError;
    // Outside a debug build nothing is printed but the kind of error: its words could be the
    // student's, and other apps on the phone may be allowed to read the log.
    FlutterError.onError = (details) {
      if (kDebugMode) shown?.call(details);
      if (!details.silent) reports.record(details.exception, details.stack);
    };
    PlatformDispatcher.instance.onError = (error, stack) {
      reports.record(error, stack);
      return !kDebugMode;
    };
    unawaited(reports._sendFromLastTime());
  }

  Future<void> _sendFromLastTime() async {
    final versions = await PhoneApp.versions();
    version = versions.app ?? version;
    android = versions.android;
    await sendWaiting();
  }

  /// Writes down where Thambi failed. Never throws: it is called when something already went wrong.
  void record(Object error, StackTrace? stack) {
    if (!kDebugMode) debugPrint('Thambi failed: ${errorType(error)}');
    if (!_allowed) return;
    try {
      final report = CrashReport(
        id: const Uuid().v4().replaceAll('-', ''),
        type: errorType(error),
        message: keptMessage(error),
        frames: ownFrames('${stack ?? ''}'),
        version: version,
        android: android,
        hour: CrashReport.toTheHour(now()),
      );
      final waiting = _read();
      if (waiting.length >= _mostWaiting || waiting.any((other) => other.isLike(report))) return;
      _write([...waiting, report]);
    } catch (_) {
      // A full phone, most likely. One report less.
    }
  }

  /// Sends what waits, at most five a day. What cannot be sent now stays for the next start.
  Future<void> sendWaiting() async {
    if (_sending || !_allowed) return;
    _sending = true;
    final client = _client();
    try {
      for (final report in _read()) {
        if (now().difference(report.hour) > _tooOld) {
          _forget(report);
          continue;
        }
        // Looked at again each time: the switch can be turned off in between.
        final to = address;
        if (to == null || !_allowed || sent.today(Sent.crashReports) >= perDay) return;
        final status = await _send(client, to, report);
        sent.add(Sent.crashReports);
        // Too many, or a fault over there: try again another day. Any other "no" is final.
        final done = (status >= 200 && status < 300) || (status >= 400 && status < 500 && status != 429);
        if (!done) return;
        _forget(report);
      }
    } on TimeoutException {
      // It may have arrived: it counts, and is tried again at the next start.
      sent.add(Sent.crashReports);
    } catch (_) {
      // No connection.
    } finally {
      client.close();
      _sending = false;
    }
  }

  Future<int> _send(http.Client client, CrashAddress to, CrashReport report) async {
    final request = http.Request('POST', to.envelope)
      ..followRedirects = false
      ..headers['content-type'] = 'application/x-sentry-envelope'
      ..headers['x-sentry-auth'] = 'Sentry sentry_version=7, sentry_client=thambi.phone/${report.version}, sentry_key=${to.key}'
      ..bodyBytes = utf8.encode(crashEnvelope(report));
    final response = await client.send(request).timeout(_timeout);
    await response.stream.drain<void>().timeout(_timeout);
    return response.statusCode;
  }

  /// The switch went off, or the student signed out: what waited is deleted, not sent later.
  void _onSettings() {
    if (!_allowed) _write(const []);
  }

  void _forget(CrashReport report) => _write([for (final other in _read()) if (other.id != report.id) other]);

  /// The reports that wait. A file that is damaged or far too long counts as none.
  List<CrashReport> _read() {
    try {
      if (!_file.existsSync() || _file.lengthSync() > 256 * 1024) return const [];
      final saved = jsonDecode(_file.readAsStringSync());
      if (saved is! List) return const [];
      return [for (final one in saved.take(_mostWaiting)) ?CrashReport.fromJson(one)];
    } catch (_) {
      return const [];
    }
  }

  void _write(List<CrashReport> reports) {
    try {
      if (reports.isEmpty) {
        if (_file.existsSync()) _file.deleteSync();
        return;
      }
      // Beside it first, then in its place: a phone that switches off leaves the old file or the
      // new one, never half of one.
      final fresh = File('${_file.path}.new')..writeAsStringSync(jsonEncode([for (final report in reports) report.toJson()]), flush: true);
      fresh.renameSync(_file.path);
    } catch (_) {
      // Nothing else depends on this file.
    }
  }

  void dispose() => settings.removeListener(_onSettings);
}
