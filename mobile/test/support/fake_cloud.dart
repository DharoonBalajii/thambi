// A small in-memory Thambi Cloud for tests: the sync and device routes behave like sync.js and
// devices.js (numbered changes, last writer wins, paging with `more`), with switches to make it
// refuse sign-in, fill up, or drop off the network.
import 'dart:convert';

import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

class FakeCloud {
  final items = <String, Map<String, Object?>>{};
  int rev = 0;
  int pageSize = 100;
  bool signedOut = false;
  bool offline = false;
  bool full = false;
  final requests = <String>[];

  /// What another device (the Mac) writes.
  void writeFromMac(String kind, String id, String? body, {bool deleted = false}) {
    rev++;
    items['$kind/$id'] = {'kind': kind, 'id': id, 'rev': rev, 'updated_at': DateTime.now().toUtc().add(const Duration(seconds: 5)).toIso8601String(), 'deleted': deleted, 'body': body};
  }

  http.Client client() => MockClient((request) async {
        requests.add('${request.method} ${request.url.path}');
        if (offline) throw http.ClientException('no network');
        if (signedOut) return _error(401, 'authentication_error', 'Your sign-in has ended. Sign in again.');
        if (request.headers['authorization'] != 'Bearer thb_phone') return _error(401, 'authentication_error', 'No token.');
        final path = request.url.path;
        if (request.method == 'GET' && path == '/v1/sync') {
          final since = int.parse(request.url.queryParameters['since'] ?? '0');
          final newer = items.values.where((i) => (i['rev'] as int) > since).toList()..sort((a, b) => (a['rev'] as int).compareTo(b['rev'] as int));
          final page = newer.take(pageSize).toList();
          final more = newer.length > pageSize;
          return _json({'rev': more ? page.last['rev'] : rev, 'more': more, 'items': page});
        }
        if (request.method == 'POST' && path == '/v1/sync') {
          final sent = (jsonDecode(request.body)['items'] as List).cast<Map<String, dynamic>>();
          final results = <Map<String, Object?>>[];
          for (final item in sent) {
            final key = '${item['kind']}/${item['id']}';
            final current = items[key];
            if (full && item['deleted'] != true) {
              results.add({'kind': item['kind'], 'id': item['id'], 'status': 'quota'});
            } else if (current != null && (current['updated_at'] as String).compareTo(item['updated_at'] as String) > 0) {
              results.add({'kind': item['kind'], 'id': item['id'], 'status': 'stale'});
            } else {
              rev++;
              items[key] = {'kind': item['kind'], 'id': item['id'], 'rev': rev, 'updated_at': item['updated_at'], 'deleted': item['deleted'] == true, 'body': item['body']};
              results.add({'kind': item['kind'], 'id': item['id'], 'status': 'ok', 'rev': rev});
            }
          }
          return _json({'rev': rev, 'results': results});
        }
        return _error(404, 'not_found_error', 'Not found.');
      });

  static http.Response _json(Object body) => http.Response(jsonEncode(body), 200, headers: {'content-type': 'application/json'});
  static http.Response _error(int status, String type, String message) =>
      http.Response(jsonEncode({'type': 'error', 'error': {'type': type, 'message': message}}), status, headers: {'content-type': 'application/json'});
}
