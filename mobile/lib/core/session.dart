// Who this phone is signed in as. The device token lives only in Android's Keystore-backed
// secure storage, never in the SQLite file or logs.
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

class Session {
  const Session({required this.token, required this.name, required this.deviceId, required this.server});
  final String token;
  final String name;
  final int deviceId;
  final String server;
}

class SessionVault {
  SessionVault([FlutterSecureStorage? storage]) : _storage = storage ?? const FlutterSecureStorage();
  final FlutterSecureStorage _storage;

  Future<Session?> load() async {
    final values = await _storage.readAll();
    final token = values['token'];
    if (token == null || !token.startsWith('thb_')) return null;
    return Session(
      token: token,
      name: values['name'] ?? '',
      deviceId: int.tryParse(values['device_id'] ?? '') ?? 0,
      server: values['server'] ?? '',
    );
  }

  Future<void> save(Session session) async {
    await _storage.write(key: 'token', value: session.token);
    await _storage.write(key: 'name', value: session.name);
    await _storage.write(key: 'device_id', value: '${session.deviceId}');
    await _storage.write(key: 'server', value: session.server);
  }

  Future<void> clear() => _storage.deleteAll();
}
