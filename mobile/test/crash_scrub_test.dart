// What a crash report may carry: the same cases as the Mac's core tests, and what only a phone has.
import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/crash_scrub.dart';

void main() {
  test('only a Sentry address is an address', () {
    final address = CrashAddress.parse('https://0123456789abcdef0123456789abcdef@o12345.ingest.example.io/678')!;
    expect(address.key, '0123456789abcdef0123456789abcdef');
    expect('${address.envelope}', 'https://o12345.ingest.example.io/api/678/envelope/');
    for (final other in [
      null,
      '',
      'http://0123456789abcdef@o1.ingest.example.io/1',
      'https://o1.example.io/1',
      'https://0123456789abcdef@o1.example.io/1?x=1',
      'https://0123456789abcdef@o1.example.io/${'1' * 300}',
    ]) {
      expect(CrashAddress.parse(other), isNull, reason: '$other');
    }
  });

  test('names, addresses, tokens and keys are taken out, as on the Mac', () {
    expect(scrub('/Users/asha/Library/Application Support/Thambi/x.json'), '/Users/~/Library/Application Support/Thambi/x.json');
    expect(scrub(r'C:\Users\Asha Rao\AppData'), r'C:\Users\~\AppData');
    expect(scrub(r'D:\users\asha\x'), r'D:\Users\~\x');
    expect(scrub('mail asha.rao@college.edu'), 'mail <email>');
    expect(scrub('t thb_${'a' * 43}'), 't thb_<token>');
    expect(scrub('k sk-or-v1-abcdef123456'), 'k <key>');
    expect(scrub('c INV-ABCD-EFGH-JKLM'), 'c <invite>');
    expect(scrub('x' * 50, maxLength: 10), 'x' * 10);
    expect(scrub('/Users/Asha Rao/Documents/x'), '/Users/~/Documents/x');
    expect(scrub('/Volumes/Asha USB/notes.pdf'), '/Volumes/~/notes.pdf');
    expect(scrub(r'\\ASHA-PC\share\x'), r'\\~\~\x');
    expect(scrub(null), '');
  });

  test('a place on the phone goes to the end of the line: file names can have spaces', () {
    expect(scrub('open /data/user/0/site.dhelix.thambi/cache/My secret notes.pdf'), 'open <path>');
    expect(scrub('open /storage/emulated/0/Download/Physics.pdf\nnext'), 'open <path>\nnext');
    expect(scrub('content://media/external/images/12 failed'), '<path>');
    expect(scrub('file:///sdcard/DCIM/a b.jpg'), '<path>');
  });

  test('the words of an error are kept only when they are one of Thambi\'s own', () {
    expect(keptMessage(const FormatException('not a JPEG')), 'not a JPEG');
    expect(keptMessage(const FormatException('Unexpected character: My diary')), isNull);
    expect(keptMessage(StateError('the answer was osmosis')), isNull);
    expect(keptMessage(ArgumentError.value('osmosis', 'answer', 'not a JPEG, osmosis')), isNull);
    expect(keptMessage(Exception('not a JPEG')), isNull, reason: 'an unknown class is never read');
    expect(keptMessage('not a JPEG'), isNull);
  });

  test('every fixed sentence is still in the code, word for word', () {
    final code = [
      for (final file in Directory('lib').listSync(recursive: true).whereType<File>())
        if (file.path.endsWith('.dart') && !file.path.endsWith('crash_scrub.dart')) file.readAsStringSync(),
    ].join('\n');
    for (final words in fixedMessages) {
      expect(code, contains("'$words'"));
    }
  });

  test('only Thambi\'s own functions stay in a stack trace, without file names', () {
    const stack = '''
#0      _ReaderScreenState._restore (package:thambi_phone/features/notes/notes_screen.dart:142:7)
#1      State.setState (package:flutter/src/widgets/framework.dart:1219:30)
#2      List.[] (dart:core-patch/growable_array.dart:264:36)
#3      new Exam.fromStored.<anonymous closure> (package:thambi_phone/rules/exam.dart:98)
<asynchronous suspension>
#4      main (file:///Users/asha/thambi/mobile/test/x.dart:4:3)
''';
    expect(ownFrames(stack), [const CrashFrame('_ReaderScreenState._restore', 142), const CrashFrame('new Exam.fromStored.<anonymous closure>', 98)]);
    expect(ownFrames('').isEmpty, isTrue);
    final many = [for (var i = 0; i < 100; i++) '#$i      f$i (package:thambi_phone/a.dart:$i:1)'].join('\n');
    expect(ownFrames(many), hasLength(maxFrames));
  });

  test('the kind of an error is the name of its class', () {
    expect(errorType(StateError('x')), 'StateError');
    expect(errorType(const FormatException('x')), 'FormatException');
    expect(errorType('just words'), 'String');
  });

  final report = CrashReport(
    id: '0123456789abcdef0123456789abcdef',
    type: 'StateError',
    frames: const [CrashFrame('first', 1), CrashFrame('second', 2)],
    version: '0.1.0+1',
    android: '16',
    hour: CrashReport.toTheHour(DateTime.utc(2027, 3, 1, 12, 34, 56, 789)),
  );

  test('the time is kept to the hour', () {
    expect(report.hour, DateTime.utc(2027, 3, 1, 12));
  });

  test('a saved report is read back as it was, and nothing else is', () {
    final saved = jsonDecode(jsonEncode(report.toJson())) as Map<String, dynamic>;
    final back = CrashReport.fromJson(saved)!;
    expect(back.toJson(), report.toJson());
    expect(back.frames, report.frames);
    for (final (key, value) in <(String, Object?)>[
      ('id', '../../etc'),
      ('type', 'The answer was osmosis.'),
      ('frames', 'x'),
      ('frames', [['f', 'x']]),
      ('frames', [['My diary: today', 4]]),
      ('version', 'asha'),
      ('hour', 'noon'),
    ]) {
      expect(CrashReport.fromJson({...saved, key: value}), isNull, reason: '$key = $value');
    }
    expect(CrashReport.fromJson({...saved, 'message': 'osmosis'})!.message, isNull);
    expect(CrashReport.fromJson({...saved, 'android': 'Asha\'s phone'})!.android, isNull);
    expect(CrashReport.fromJson([1, 2]), isNull);
  });

  test('the same fault is known again by its kind and its first function', () {
    CrashReport other({String type = 'StateError', List<CrashFrame> frames = const [CrashFrame('first', 1)]}) =>
        CrashReport(id: 'f' * 32, type: type, frames: frames, version: '1', hour: report.hour);
    expect(report.isLike(other()), isTrue);
    expect(report.isLike(other(type: 'RangeError')), isFalse);
    expect(report.isLike(other(frames: const [CrashFrame('first', 9)])), isFalse);
    expect(report.isLike(other(frames: const [])), isFalse);
  });

  test('the envelope is three lines, with the failing function last and nothing about the phone\'s owner', () {
    final lines = crashEnvelope(report).split('\n');
    expect(lines, hasLength(4), reason: 'three lines and the end of the last one');
    expect(lines.last, isEmpty);
    expect(jsonDecode(lines[0]), {'event_id': report.id});
    expect(jsonDecode(lines[1]), {'type': 'event', 'length': utf8.encode(lines[2]).length});
    final event = jsonDecode(lines[2]) as Map<String, dynamic>;
    expect(event.keys.toSet(), {'event_id', 'timestamp', 'platform', 'level', 'release', 'environment', 'exception', 'contexts', 'sdk'});
    expect(event['timestamp'], '2027-03-01T12:00:00.000Z');
    final value = ((event['exception'] as Map)['values'] as List).single as Map;
    expect(value.containsKey('value'), isFalse, reason: 'this error had words Thambi does not know');
    expect((((value['stacktrace'] as Map)['frames'] as List).last as Map)['function'], 'first');
  });
}
