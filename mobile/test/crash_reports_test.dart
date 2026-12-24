// The crash sender: only with a yes, only a few a day, and nothing left behind when it is off.
import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:thambi_phone/core/crash_reports.dart';
import 'package:thambi_phone/core/phone_settings.dart';
import 'package:thambi_phone/core/sent_counter.dart';
import 'package:thambi_phone/rules/crash_scrub.dart';
import 'package:thambi_phone/rules/policy.dart';
import 'package:thambi_phone/rules/sent_counts.dart';

import 'support/sample_data.dart';

void main() {
  late Directory folder;
  late PhoneSettings settings;
  late SentCounter sent;
  late List<http.Request> requests;
  late int status;
  late bool offline;
  late DateTime clock;

  setUp(() {
    CrashReports.address = CrashAddress.parse('https://0123456789abcdef0123456789abcdef@reports.example.org/7');
    folder = Directory.systemTemp.createTempSync('thambi-crash');
    final store = agreedStore();
    settings = PhoneSettings(store);
    requests = [];
    status = 200;
    offline = false;
    clock = DateTime(2027, 3, 1, 12, 34);
    sent = SentCounter(store)..now = () => clock;
  });

  tearDown(() {
    CrashReports.address = null;
    folder.deleteSync(recursive: true);
  });

  CrashReports open() => CrashReports(
        settings: settings,
        sent: sent,
        folder: folder,
        client: () => MockClient((request) async {
          if (offline) throw http.ClientException('no network');
          requests.add(request);
          return http.Response('{}', status);
        }),
      )
        ..version = '0.1.0+1'
        ..android = '16'
        ..now = () => clock;

  /// Another fault each time: the first of Thambi's functions differs.
  StackTrace at(int line) => StackTrace.fromString('#0      NotesScreen.build (package:thambi_phone/features/notes/notes_screen.dart:$line:7)\n');
  bool anythingWaits() => folder.listSync().isNotEmpty;

  test('what fails is written down, and sent at the next start without its words', () async {
    open().record(StateError('the answer was osmosis'), at(12));
    expect(requests, isEmpty);
    final waiting = folder.listSync().whereType<File>().single.readAsStringSync();
    expect(waiting, isNot(contains('osmosis')));

    await open().sendWaiting();
    final request = requests.single;
    expect('${request.url}', 'https://reports.example.org/api/7/envelope/');
    expect(request.headers['content-type'], 'application/x-sentry-envelope');
    expect(request.headers['x-sentry-auth'], contains('sentry_key=0123456789abcdef0123456789abcdef'));
    expect(request.followRedirects, isFalse);
    expect(request.body, contains('NotesScreen.build'));
    expect(request.body, contains('StateError'));
    expect(request.body, isNot(contains('osmosis')));
    expect(request.body, contains('"timestamp":"${CrashReport.toTheHour(clock).toIso8601String()}"'));
    expect(anythingWaits(), isFalse);
    expect(sent.today(Sent.crashReports), 1);
  });

  test('nothing is written without a yes to the policy, with the switch off, or without an address', () {
    settings.agreedPolicy = currentPolicyVersion - 1;
    open().record(StateError('x'), at(1));
    expect(anythingWaits(), isFalse);

    settings.agreedPolicy = currentPolicyVersion;
    settings.crashReports = false;
    open().record(StateError('x'), at(1));
    expect(anythingWaits(), isFalse);

    settings.crashReports = true;
    CrashReports.address = null;
    open().record(StateError('x'), at(1));
    expect(anythingWaits(), isFalse);
    expect(CrashReports.isSetUp, isFalse);
  });

  test('turning the switch off deletes what waits', () async {
    final reports = open()..record(StateError('x'), at(1));
    expect(anythingWaits(), isTrue);
    settings.crashReports = false;
    expect(anythingWaits(), isFalse);
    await reports.sendWaiting();
    expect(requests, isEmpty);
  });

  test('the same fault is written once', () {
    final reports = open()
      ..record(StateError('x'), at(1))
      ..record(StateError('y'), at(1))
      ..record(StateError('y'), at(2));
    expect(jsonDecode(folder.listSync().whereType<File>().single.readAsStringSync()), hasLength(2));
    reports.dispose();
  });

  test('at most five a day; the rest waits for tomorrow', () async {
    final reports = open();
    for (var line = 1; line <= 7; line++) {
      reports.record(StateError('x'), at(line));
    }
    await reports.sendWaiting();
    expect(requests, hasLength(5));
    await reports.sendWaiting();
    expect(requests, hasLength(5));
    clock = clock.add(const Duration(days: 1));
    await reports.sendWaiting();
    expect(requests, hasLength(7));
    expect(anythingWaits(), isFalse);
  });

  test('without a connection, or when the other side is busy, it waits; a "no" ends it', () async {
    final reports = open()..record(StateError('x'), at(1));
    offline = true;
    await reports.sendWaiting();
    expect(anythingWaits(), isTrue);
    expect(sent.today(Sent.crashReports), 0, reason: 'nothing left the phone');
    offline = false;
    for (final busy in [429, 503]) {
      status = busy;
      await reports.sendWaiting();
      expect(anythingWaits(), isTrue, reason: '$busy');
    }
    status = 400;
    await reports.sendWaiting();
    expect(anythingWaits(), isFalse);
  });

  test('a report nobody could take for a month is dropped', () async {
    final reports = open()..record(StateError('x'), at(1));
    clock = clock.add(const Duration(days: 40));
    await reports.sendWaiting();
    expect(requests, isEmpty);
    expect(anythingWaits(), isFalse);
  });

  test('a damaged file is no reason to fail', () async {
    File('${folder.path}/crash-reports.json').writeAsStringSync('[{"id": 4}, "x"');
    final reports = open()..record(StateError('x'), at(1));
    await reports.sendWaiting();
    expect(requests, hasLength(1));
  });
}
