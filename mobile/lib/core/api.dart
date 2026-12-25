// Talks to Thambi Cloud. Every call carries the phone's own device token; nothing else about the
// student is sent. The AI calls use the same Anthropic-style /v1/messages the Mac uses.
import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:http/http.dart' as http;

import '../rules/ask_allowance.dart';
import '../rules/sent_counts.dart';
import '../rules/writer.dart';

const defaultServer = 'https://api.dhelix.site';

class ApiError implements Exception {
  ApiError(this.status, this.type, this.message);
  final int status;
  final String type;
  final String message;
  bool get isSignedOut => status == 401;

  /// The student deleted their synced data on another device since this phone last synced.
  bool get isDeletedElsewhere => status == 409 && type == 'sync_epoch';
  @override
  String toString() => message;
}

/// What is left of today's allowance, as the server counts it.
class Allowance {
  const Allowance({this.questions, this.uploads, required this.learnedAt});
  final int? questions;
  final int? uploads;

  /// When the server said so. On another day (its day, in India) the numbers mean nothing.
  final DateTime learnedAt;

  int? questionsOn(DateTime now) => stillTrue(questions, learnedOn: countingDay(learnedAt), now: now);
  int? uploadsOn(DateTime now) => stillTrue(uploads, learnedOn: countingDay(learnedAt), now: now);
}

/// One message of a conversation: what the student sent, or what Thambi answered.
class Turn {
  /// [content] is a piece of text, or a list of text and picture blocks.
  const Turn.student(this.content) : role = 'user';
  const Turn.thambi(String text)
      : role = 'assistant',
        content = text;
  final String role;
  final Object content;
  Map<String, Object> toJson() => {'role': role, 'content': content};
}

class PairResult {
  const PairResult(this.token, this.name, this.deviceId);
  final String token;
  final String name;
  final int deviceId;
}

class SyncItem {
  const SyncItem({required this.kind, required this.id, required this.updatedAt, this.deleted = false, this.body, this.rev = 0});
  final String kind;
  final String id;
  final String updatedAt;
  final bool deleted;
  final String? body;
  final int rev;

  Map<String, Object?> toJson() => {'kind': kind, 'id': id, 'updated_at': updatedAt, if (deleted) 'deleted': true, if (!deleted) 'body': body};

  static SyncItem fromJson(Map<String, dynamic> json) => SyncItem(
        kind: json['kind'] as String,
        id: json['id'] as String,
        updatedAt: json['updated_at'] as String,
        deleted: json['deleted'] == true,
        body: json['body'] as String?,
        rev: (json['rev'] as num?)?.toInt() ?? 0,
      );
}

class SyncPull {
  const SyncPull(this.rev, this.more, this.items, {this.epoch, this.usedBytes, this.limitBytes});
  final int rev;
  final bool more;
  final List<SyncItem> items;

  /// Goes up each time the student deletes their synced data. Null from a server that does not say.
  final int? epoch;

  /// The student's space in Thambi Cloud. Null from a server that does not say.
  final int? usedBytes;
  final int? limitBytes;
}

class ThambiApi {
  ThambiApi({this.baseUrl = defaultServer, this.token, http.Client? client, this.onSent}) : _client = client ?? http.Client();

  final String baseUrl;
  final String? token;
  final http.Client _client;

  /// Told what left the phone, as a number, for "What leaves this phone".
  final void Function(Sent what, int count)? onSent;
  static const _timeout = Duration(seconds: 30);

  /// A whole answer arrives only when it is finished, after its pictures went up. This is as long
  /// as the server itself waits for the AI.
  static const _answerTimeout = Duration(seconds: 120);

  /// Haiku thinks before it answers unless told not to, and that counts toward the length of the
  /// answer. The Mac and Windows apps send the same.
  static const _noThinking = {'type': 'disabled'};

  /// Questions and pictures left today, from the last answer. Null until the server has said.
  final allowance = ValueNotifier<Allowance?>(null);

  void _readAllowance(Map<String, String> headers) {
    final questions = int.tryParse(headers['x-thambi-questions-left'] ?? ''), uploads = int.tryParse(headers['x-thambi-uploads-left'] ?? '');
    if (questions == null && uploads == null) return;
    final now = DateTime.now(), before = allowance.value;
    allowance.value = Allowance(questions: questions ?? before?.questionsOn(now), uploads: uploads ?? before?.uploadsOn(now), learnedAt: now);
  }

  /// Asks the server what is left today (when the Ask page opens).
  Future<void> refreshAllowance() async {
    final left = (await me())['left'];
    if (left is! Map) return;
    final questions = left['questions'], uploads = left['uploads'];
    allowance.value = Allowance(questions: questions is num ? questions.toInt() : null, uploads: uploads is num ? uploads.toInt() : null, learnedAt: DateTime.now());
  }

  Map<String, String> get _headers => {
        'content-type': 'application/json',
        if (token != null) 'authorization': 'Bearer $token',
      };

  /// Sends [request] and reads the whole answer. Each piece of it may take [timeout], not all of them
  /// together: a slow connection gets there, and one that died in the middle does not hold the app up
  /// for ever (a sync that never ends would be the last one).
  Future<http.Response> _answerTo(http.Request request, Duration timeout) async {
    final answer = await _client.send(request).timeout(timeout);
    final bytes = await http.ByteStream(answer.stream.timeout(timeout)).toBytes();
    return http.Response.bytes(bytes, answer.statusCode, headers: answer.headers);
  }

  Future<Map<String, dynamic>> _json(String method, String path, [Object? body, String? kind, Duration timeout = _timeout]) async {
    final request = http.Request(method, Uri.parse('$baseUrl$path'))..headers.addAll(_headers);
    if (kind != null) request.headers['x-thambi-kind'] = kind;
    if (body != null) request.body = jsonEncode(body);
    final response = await _answerTo(request, timeout);
    _readAllowance(response.headers);
    // JSON is always UTF-8 (RFC 8259); don't let a missing charset turn it into Latin-1.
    final text = utf8.decode(response.bodyBytes, allowMalformed: true);
    Object? decoded;
    try {
      decoded = text.isEmpty ? <String, dynamic>{} : jsonDecode(text);
    } catch (_) {
      decoded = null;
    }
    if (response.statusCode >= 400) throw _errorFrom(response.statusCode, decoded);
    if (decoded is! Map<String, dynamic>) throw ApiError(response.statusCode, 'api_error', 'Thambi Cloud sent an answer it could not read.');
    return decoded;
  }

  ApiError _errorFrom(int status, Object? decoded) {
    if (decoded is Map && decoded['error'] is Map) {
      final error = decoded['error'] as Map;
      return ApiError(status, '${error['type'] ?? 'api_error'}', '${error['message'] ?? 'Something went wrong.'}');
    }
    return ApiError(status, 'api_error', status >= 500 ? 'Thambi Cloud is not answering. Try again soon.' : 'Something went wrong ($status).');
  }

  /// Swaps the code shown on the computer for this phone's own token.
  Future<PairResult> pair(String code, String deviceName) async {
    final json = await _json('POST', '/v1/devices/pair', {'code': code, 'name': deviceName, 'platform': 'android'});
    return PairResult(json['token'] as String, json['name'] as String, (json['device_id'] as num).toInt());
  }

  /// Trades a short-lived Clerk session token (from the browser sign-in) for this phone's own
  /// device token. The computer keeps its token: a phone gets a new device row, never a rotation.
  Future<PairResult> accountToken(String clerkSession, String deviceName, {String? invite}) async {
    final request = http.Request('POST', Uri.parse('$baseUrl/v1/account/token'))
      ..headers['content-type'] = 'application/json'
      ..headers['authorization'] = 'Bearer $clerkSession'
      ..body = jsonEncode({
        'device': {'name': deviceName, 'platform': 'android'},
        if (invite != null && invite.trim().isNotEmpty) 'invite': invite.trim(),
      });
    final response = await _answerTo(request, _timeout);
    Object? decoded;
    try {
      decoded = jsonDecode(utf8.decode(response.bodyBytes, allowMalformed: true));
    } catch (_) {}
    if (response.statusCode >= 400) throw _errorFrom(response.statusCode, decoded);
    if (decoded is! Map<String, dynamic> || decoded['token'] is! String || decoded['device_id'] is! num) {
      throw ApiError(response.statusCode, 'api_error', 'Thambi Cloud sent an answer it could not read.');
    }
    return PairResult(decoded['token'] as String, '${decoded['name'] ?? ''}', (decoded['device_id'] as num).toInt());
  }

  /// A question that reached the way out, whatever came back. Without a connection nothing left.
  void _countQuestion(Iterable<Object> contents) {
    onSent?.call(Sent.questions, 1);
    final pictures = contents.whereType<List<Object?>>().expand((blocks) => blocks).where((block) => block is Map && block['type'] == 'image').length;
    if (pictures > 0) onSent?.call(Sent.pictures, pictures);
  }

  /// [reminderText] is "private" (a reminder says only that an exam is close) or "full".
  Future<void> updateDevice({String? fcmToken, String? timeZone, String? reminderText}) async {
    await _json('PUT', '/v1/devices/me', {'fcm_token': ?fcmToken, 'time_zone': ?timeZone, 'reminder_text': ?reminderText});
  }

  /// Thambi Cloud forgets where to send this phone's notifications, so none come any more.
  Future<void> forgetNotifications() async => _json('PUT', '/v1/devices/me', {'fcm_token': null});

  /// Removes every synced exam, note, card and plan of this student from Thambi Cloud.
  Future<void> deleteSynced() async => _json('DELETE', '/v1/sync');

  /// Removes the account and everything kept with it. The reply may say what is left to do by hand.
  Future<String?> deleteAccount() async {
    final note = (await _json('DELETE', '/v1/account', {'confirm': 'delete my account'}))['note'];
    return note is String && note.isNotEmpty ? note : null;
  }

  Future<void> removeDevice(int id) async => _json('DELETE', '/v1/devices/$id');

  Future<Map<String, dynamic>> me() => _json('GET', '/v1/me');

  Future<SyncPull> pull(int since) async {
    final json = await _json('GET', '/v1/sync?since=$since');
    final items = (json['items'] as List).cast<Map<String, dynamic>>().map(SyncItem.fromJson).toList();
    final more = json['more'] == true, epoch = json['epoch'], used = json['used_bytes'], limit = json['limit_bytes'];
    if (!more) onSent?.call(Sent.syncs, 1);
    return SyncPull((json['rev'] as num).toInt(), more, items, epoch: epoch is num ? epoch.toInt() : null, usedBytes: used is num ? used.toInt() : null, limitBytes: limit is num ? limit.toInt() : null);
  }

  /// Returns each item's status: ok, stale, quota, too_large or invalid. With an [epoch] that is over,
  /// the server stores nothing and answers with an error that [ApiError.isDeletedElsewhere].
  Future<Map<String, String>> push(List<SyncItem> items, {int? epoch}) async {
    // Scanned pages are large, and a train's connection is slow.
    final json = await _json('POST', '/v1/sync', {'epoch': ?epoch, 'items': items.map((i) => i.toJson()).toList()}, null, _answerTimeout);
    return {
      for (final r in (json['results'] as List).cast<Map<String, dynamic>>()) '${r['kind']}/${r['id']}': '${r['status']}',
    };
  }

  /// Tells the owner about an answer the student reports. [report] comes from rules/ask_report.dart.
  /// A server that cannot take reports yet answers 404.
  Future<void> report(Map<String, String> report) async {
    await _json('POST', '/v1/reports', report);
    onSent?.call(Sent.reports, 1);
  }

  /// One whole answer (used for reading exam screenshots). [kind] says what the request is for,
  /// one of a few fixed words ("timetable", "quiz"), so the owner can see what costs money.
  /// [system] is a piece of text, or a list of text blocks when a long one should be kept ready
  /// on the server for the next question (`cache_control`), which costs a tenth.
  Future<String> ask({required Object system, required List<Map<String, Object>> content, int maxTokens = 1500, String kind = 'other'}) async {
    final Map<String, dynamic> json;
    try {
      json = await _json('POST', '/v1/messages', {
        'max_tokens': maxTokens,
        'thinking': _noThinking,
        'system': system,
        'messages': [
          {'role': 'user', 'content': content},
        ],
      }, kind, _answerTimeout).timeout(_answerTimeout);
    } catch (e) {
      if (e is ApiError || e is TimeoutException) _countQuestion([content]);
      rethrow;
    }
    _countQuestion([content]);
    final blocks = (json['content'] as List? ?? const []).cast<Map<String, dynamic>>();
    return blocks.where((b) => b['type'] == 'text').map((b) => b['text'] as String).join();
  }

  /// The answer as it is written, piece by piece. Cancel the subscription to stop it (the
  /// server sees the connection close and stops the AI). The last of [turns] is the question.
  /// [onEnd] hears why the AI stopped: "max_tokens" means the answer had no more room.
  Stream<String> stream({required Object system, required List<Turn> turns, int maxTokens = 1500, String kind = 'other', void Function(String? reason)? onEnd}) async* {
    final request = http.Request('POST', Uri.parse('$baseUrl/v1/messages'))
      ..headers.addAll({..._headers, 'x-thambi-kind': kind})
      ..body = jsonEncode({
        'max_tokens': maxTokens,
        'thinking': _noThinking,
        'stream': true,
        'system': system,
        'messages': [for (final turn in turns) turn.toJson()],
      });
    final client = http.Client();
    try {
      final http.StreamedResponse response;
      try {
        response = await client.send(request).timeout(_answerTimeout);
      } on TimeoutException {
        _countQuestion([for (final turn in turns) turn.content]);
        rethrow;
      }
      _countQuestion([for (final turn in turns) turn.content]);
      _readAllowance(response.headers);
      if (response.statusCode >= 400) {
        final text = await response.stream.bytesToString();
        Object? decoded;
        try {
          decoded = jsonDecode(text);
        } catch (_) {}
        throw _errorFrom(response.statusCode, decoded);
      }
      final reader = SseTextReader();
      await for (final chunk in response.stream.transform(utf8.decoder)) {
        for (final piece in reader.add(chunk)) {
          yield piece;
        }
      }
      onEnd?.call(reader.stopReason);
    } finally {
      client.close();
    }
  }
}
