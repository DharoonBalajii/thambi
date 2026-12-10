// Talks to Thambi Cloud. Every call carries the phone's own device token; nothing else about the
// student is sent. The AI calls use the same Anthropic-style /v1/messages the Mac uses.
import 'dart:async';
import 'dart:convert';

import 'package:http/http.dart' as http;

import '../rules/writer.dart';

const defaultServer = 'https://api.dhelix.site';

class ApiError implements Exception {
  ApiError(this.status, this.type, this.message);
  final int status;
  final String type;
  final String message;
  bool get isSignedOut => status == 401;
  @override
  String toString() => message;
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
  const SyncPull(this.rev, this.more, this.items);
  final int rev;
  final bool more;
  final List<SyncItem> items;
}

class ThambiApi {
  ThambiApi({this.baseUrl = defaultServer, this.token, http.Client? client}) : _client = client ?? http.Client();

  final String baseUrl;
  final String? token;
  final http.Client _client;
  static const _timeout = Duration(seconds: 30);

  Map<String, String> get _headers => {
        'content-type': 'application/json',
        if (token != null) 'authorization': 'Bearer $token',
      };

  Future<Map<String, dynamic>> _json(String method, String path, [Object? body]) async {
    final request = http.Request(method, Uri.parse('$baseUrl$path'))..headers.addAll(_headers);
    if (body != null) request.body = jsonEncode(body);
    final response = await http.Response.fromStream(await _client.send(request).timeout(_timeout));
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

  /// Swaps the code shown on the Mac for this phone's own token.
  Future<PairResult> pair(String code, String deviceName) async {
    final json = await _json('POST', '/v1/devices/pair', {'code': code, 'name': deviceName, 'platform': 'android'});
    return PairResult(json['token'] as String, json['name'] as String, (json['device_id'] as num).toInt());
  }

  /// Trades a short-lived Clerk session token (from the browser sign-in) for this phone's own
  /// device token. The Mac keeps its token: a phone gets a new device row, never a rotation.
  Future<PairResult> accountToken(String clerkSession, String deviceName, {String? invite}) async {
    final request = http.Request('POST', Uri.parse('$baseUrl/v1/account/token'))
      ..headers['content-type'] = 'application/json'
      ..headers['authorization'] = 'Bearer $clerkSession'
      ..body = jsonEncode({
        'device': {'name': deviceName, 'platform': 'android'},
        if (invite != null && invite.trim().isNotEmpty) 'invite': invite.trim(),
      });
    final response = await http.Response.fromStream(await _client.send(request).timeout(_timeout));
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

  Future<void> updateDevice({String? fcmToken, String? timeZone}) async {
    await _json('PUT', '/v1/devices/me', {'fcm_token': ?fcmToken, 'time_zone': ?timeZone});
  }

  Future<void> removeDevice(int id) async => _json('DELETE', '/v1/devices/$id');

  Future<Map<String, dynamic>> me() => _json('GET', '/v1/me');

  Future<SyncPull> pull(int since) async {
    final json = await _json('GET', '/v1/sync?since=$since');
    final items = (json['items'] as List).cast<Map<String, dynamic>>().map(SyncItem.fromJson).toList();
    return SyncPull((json['rev'] as num).toInt(), json['more'] == true, items);
  }

  /// Returns each item's status: ok, stale, quota, too_large or invalid.
  Future<Map<String, String>> push(List<SyncItem> items) async {
    final json = await _json('POST', '/v1/sync', {'items': items.map((i) => i.toJson()).toList()});
    return {
      for (final r in (json['results'] as List).cast<Map<String, dynamic>>()) '${r['kind']}/${r['id']}': '${r['status']}',
    };
  }

  /// One whole answer (used for reading exam screenshots).
  Future<String> ask({required String system, required List<Map<String, Object>> content, int maxTokens = 1500}) async {
    final json = await _json('POST', '/v1/messages', {
      'max_tokens': maxTokens,
      'system': system,
      'messages': [
        {'role': 'user', 'content': content},
      ],
    }).timeout(const Duration(seconds: 90));
    final blocks = (json['content'] as List? ?? const []).cast<Map<String, dynamic>>();
    return blocks.where((b) => b['type'] == 'text').map((b) => b['text'] as String).join();
  }

  /// The answer as it is written, piece by piece. Cancel the subscription to stop it (the
  /// server sees the connection close and stops the AI).
  Stream<String> stream({required String system, required String prompt, int maxTokens = 1500}) async* {
    final request = http.Request('POST', Uri.parse('$baseUrl/v1/messages'))
      ..headers.addAll(_headers)
      ..body = jsonEncode({
        'max_tokens': maxTokens,
        'stream': true,
        'system': system,
        'messages': [
          {'role': 'user', 'content': prompt},
        ],
      });
    final client = http.Client();
    try {
      final response = await client.send(request).timeout(_timeout);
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
    } finally {
      client.close();
    }
  }
}
