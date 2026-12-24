// What a crash report may carry. The rules are the Mac's (ThambiCrashScrub.swift) and the Windows
// app's (CrashReportRules.cs), plus what only a phone needs. A report holds the kind of error, the
// app's own functions with their line numbers, the versions of Thambi and Android, and the hour:
// never the words of an error (unless they are one of Thambi's own fixed sentences), a path, a
// name, a title, or anything typed. Pure Dart, unit-tested.
import 'dart:convert';

/// A Sentry address: https://(public key)@(host)/(project number). Nothing else is used.
class CrashAddress {
  const CrashAddress._(this.key, this.envelope);
  final String key;

  /// Where a report is sent.
  final Uri envelope;

  static final _shape = RegExp(r'^https://([0-9a-f]{16,64})@([A-Za-z0-9.-]+)/([0-9]+)$');

  /// Null when [text] is empty or anything but a Sentry address.
  static CrashAddress? parse(String? text) {
    if (text == null || text.length > 300) return null;
    final match = _shape.firstMatch(text);
    if (match == null) return null;
    final envelope = Uri.tryParse('https://${match[2]}/api/${match[3]}/envelope/');
    return envelope == null || envelope.host.isEmpty ? null : CrashAddress._(match[1]!, envelope);
  }
}

final _replacements = <(RegExp, String Function(Match))>[
  (RegExp(r'([A-Za-z]:)?\\Users\\[^\\/:*?"<>|\r\n]+', caseSensitive: false), (m) => '${m[1] ?? ''}\\Users\\~'),
  (RegExp(r'/(Users|home|Volumes)/[^/]+'), (m) => '/${m[1]}/~'),
  (RegExp(r'\\\\[^\\/]+\\[^\\/]+'), (_) => r'\\~\~'),
  (RegExp(r'[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}'), (_) => '<email>'),
  (RegExp(r'eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}(\.[A-Za-z0-9_-]*)?'), (_) => '<token>'),
  (RegExp(r'thb_[A-Za-z0-9_-]{8,}'), (_) => 'thb_<token>'),
  (RegExp(r'\b(sk|pk|rk)[-_][A-Za-z0-9_-]{8,}'), (_) => '<key>'),
  (RegExp(r'\bINV-[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}\b', caseSensitive: false), (_) => '<invite>'),
  // A phone's own places. File names there can be the student's words, with spaces in them, so
  // the rest of the line goes too.
  (RegExp(r'((content|file)://|/(data|storage|sdcard|mnt)/)[^\r\n]*'), (_) => '<path>'),
];

/// Removes user names in paths, paths on the phone, email addresses, tokens, keys and invite codes,
/// and caps the length.
String scrub(String? text, {int maxLength = 300}) {
  var result = text ?? '';
  for (final (pattern, replacement) in _replacements) {
    result = result.replaceAllMapped(pattern, replacement);
  }
  return result.length > maxLength ? result.substring(0, maxLength) : result;
}

/// Sentences Thambi itself throws. They are the same on every phone, so they say nothing about
/// the student. The test checks that each is still in the code, word for word.
const fixedMessages = {'not a JPEG', 'damaged JPEG'};

/// The words of an error, only when they are exactly one of [fixedMessages].
String? keptMessage(Object error) {
  final words = switch (error) {
    FormatException(:final message) => message,
    StateError(:final message) => message,
    ArgumentError(:final message) => message is String ? message : null,
    _ => null,
  };
  return fixedMessages.contains(words) ? words : null;
}

/// One function that was running: only its name and the line, never a file name.
class CrashFrame {
  const CrashFrame(this.function, this.line);
  final String function;
  final int line;

  @override
  bool operator ==(Object other) => other is CrashFrame && other.function == function && other.line == line;
  @override
  int get hashCode => Object.hash(function, line);
  @override
  String toString() => '$function:$line';
}

const maxFrames = 30;
final _ownFrame = RegExp(r'^#\d+\s+(.+?) \(package:thambi_phone/[^)]*?:(\d+)(?::\d+)?\)$');
final _functionName = RegExp(r'^[A-Za-z0-9_$.<>=\[\] ]{1,160}$');

/// Thambi's own functions in a stack trace, the one that failed first. Functions of Flutter,
/// Dart and the packages are left out: they say nothing Thambi could fix.
List<CrashFrame> ownFrames(String stack) {
  final frames = <CrashFrame>[];
  for (final line in const LineSplitter().convert(stack)) {
    final match = _ownFrame.firstMatch(line.trim());
    if (match == null) continue;
    final name = scrub(match[1], maxLength: 160), number = int.tryParse(match[2]!);
    if (number == null || !_functionName.hasMatch(name)) continue;
    frames.add(CrashFrame(name, number));
    if (frames.length == maxFrames) break;
  }
  return frames;
}

final _typeName = RegExp(r'^[A-Za-z_$][A-Za-z0-9_$<>, ?]{0,80}$');

/// The kind of error, as the name of its class. Anything that does not look like one is "Error".
String errorType(Object error) {
  final name = '${error.runtimeType}';
  return _typeName.hasMatch(name) ? name : 'Error';
}

/// One report, as it waits on the phone and as it is sent. Nothing else is ever added to it.
class CrashReport {
  const CrashReport({required this.id, required this.type, required this.frames, required this.version, required this.hour, this.message, this.android});

  /// Made up for this report: it leads to nobody.
  final String id;
  final String type;
  final String? message;
  final List<CrashFrame> frames;
  final String version;
  final String? android;

  /// When it happened, to the hour, in world time.
  final DateTime hour;

  static DateTime toTheHour(DateTime time) {
    final utc = time.toUtc();
    return DateTime.utc(utc.year, utc.month, utc.day, utc.hour);
  }

  /// The same fault again: one report is enough.
  bool isLike(CrashReport other) => other.type == type && (frames.isEmpty ? other.frames.isEmpty : other.frames.isNotEmpty && other.frames.first == frames.first);

  Map<String, Object?> toJson() => {
        'id': id,
        'type': type,
        'message': ?message,
        'frames': [for (final frame in frames) [frame.function, frame.line]],
        'version': version,
        'android': ?android,
        'hour': hour.toIso8601String(),
      };

  static final _id = RegExp(r'^[0-9a-f]{32}$');
  static final _version = RegExp(r'^[0-9][0-9A-Za-z.+-]{0,30}$');

  /// Reads a saved report back, with the same limits as when it was written. Null when it is not one.
  static CrashReport? fromJson(Object? json) {
    if (json is! Map) return null;
    final id = json['id'], type = json['type'], message = json['message'], frames = json['frames'], version = json['version'], android = json['android'], hour = json['hour'];
    if (id is! String || !_id.hasMatch(id) || type is! String || !_typeName.hasMatch(type) || frames is! List || version is! String || !_version.hasMatch(version) || hour is! String) return null;
    final time = DateTime.tryParse(hour);
    if (time == null) return null;
    final own = <CrashFrame>[];
    for (final frame in frames.take(maxFrames)) {
      if (frame is! List || frame.length != 2) return null;
      final function = frame[0], line = frame[1];
      if (function is! String || !_functionName.hasMatch(function) || line is! int) return null;
      own.add(CrashFrame(function, line));
    }
    return CrashReport(
      id: id,
      type: type,
      message: message is String && fixedMessages.contains(message) ? message : null,
      frames: own,
      version: version,
      android: android is String && _version.hasMatch(android) ? android : null,
      hour: toTheHour(time),
    );
  }
}

/// A report in the form Sentry takes (an "envelope": three lines of JSON).
String crashEnvelope(CrashReport report) {
  final event = jsonEncode({
    'event_id': report.id,
    'timestamp': report.hour.toIso8601String(),
    'platform': 'other',
    'level': 'error',
    'release': 'thambi-phone@${report.version}',
    'environment': 'production',
    'exception': {
      'values': [
        {
          'type': report.type,
          'value': ?report.message,
          // Sentry wants the function that failed last.
          if (report.frames.isNotEmpty)
            'stacktrace': {
              'frames': [for (final frame in report.frames.reversed) {'function': frame.function, 'lineno': frame.line, 'in_app': true}],
            },
        },
      ],
    },
    'contexts': {
      'os': {'type': 'os', 'name': 'Android', 'version': ?report.android},
    },
    // Asks Sentry not to work out or keep the phone's internet address.
    'sdk': {
      'name': 'thambi.phone',
      'version': report.version,
      'settings': {'infer_ip': 'never'},
    },
  });
  return '${jsonEncode({'event_id': report.id})}\n${jsonEncode({'type': 'event', 'length': utf8.encode(event).length})}\n$event\n';
}
