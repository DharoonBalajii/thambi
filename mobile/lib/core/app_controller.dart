// Holds the app's services and who is signed in. Screens read it through Riverpod.
import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/legacy.dart';

import 'api.dart';
import 'local_store.dart';
import 'loopback_signin.dart';
import 'push.dart';
import 'session.dart';
import 'sync_engine.dart';

class AppController extends ChangeNotifier {
  AppController({required this.store, required this.vault, this.server = defaultServer});

  final LocalStore store;
  final SessionVault vault;
  final String server;
  late final PushService push = PushService(onSyncNudge: () => sync?.run(), onOpenExam: (id) => openExamRequests.add(id));
  final openExamRequests = StreamController<String>.broadcast();

  Session? session;
  ThambiApi? api;
  SyncEngine? sync;
  bool ready = false;

  bool get signedIn => session != null;

  Future<void> start() async {
    await push.init();
    final saved = await vault.load();
    if (saved != null) _useSession(saved);
    ready = true;
    notifyListeners();
  }

  void _useSession(Session s) {
    session = s;
    api = ThambiApi(baseUrl: s.server.isEmpty ? server : s.server, token: s.token);
    sync?.dispose();
    sync = SyncEngine(store, api!)..addListener(_onSync);
    store.addListener(_onLocalEdit);
    unawaited(sync!.run());
    unawaited(push.attach(api!));
  }

  void _onSync() {
    // After this notification ends: signing out disposes the sync engine, which must not happen
    // while it is still notifying its listeners.
    if (sync?.state == SyncState.signedOut) scheduleMicrotask(() => unawaited(signOut(serverToo: false)));
  }

  int _lastDirtyCheck = 0;
  void _onLocalEdit() {
    // Local edits mark rows dirty; send them shortly. Remote changes don't, so this stays quiet.
    final now = DateTime.now().millisecondsSinceEpoch;
    if (now - _lastDirtyCheck < 200) return;
    _lastDirtyCheck = now;
    if (store.dirtyItems(limit: 1).isNotEmpty) sync?.soon();
  }

  /// Pairs with the code shown on the Mac (scanned or typed).
  Future<void> pair(String code, String deviceName) async {
    final result = await ThambiApi(baseUrl: server).pair(code, deviceName);
    final s = Session(token: result.token, name: result.name, deviceId: result.deviceId, server: server);
    await vault.save(s);
    _useSession(s);
    notifyListeners();
  }

  /// Signs in with a Thambi account through the browser. Returns the Clerk session token when the
  /// server needs an invite code first (call [finishAccountSignIn] with it), otherwise null.
  /// Null with no session also means the student gave up or the time ran out: see [signedIn].
  Future<AccountSignIn> signInWithAccount(String deviceName, {Future<void>? cancel}) async {
    final listener = await LoopbackSignin.start(server);
    try {
      if (!await listener.openBrowser(server)) return const AccountSignIn.noBrowser();
      final clerkSession = await listener.waitForSession(cancel: cancel);
      if (clerkSession == null) return const AccountSignIn.gaveUp();
      try {
        await finishAccountSignIn(clerkSession, deviceName);
        return const AccountSignIn.done();
      } on ApiError catch (e) {
        if (e.type == 'invite_required') return AccountSignIn.needsInvite(clerkSession);
        rethrow;
      }
    } finally {
      await listener.close();
    }
  }

  Future<void> finishAccountSignIn(String clerkSession, String deviceName, {String? invite}) async {
    final result = await ThambiApi(baseUrl: server).accountToken(clerkSession, deviceName, invite: invite);
    final s = Session(token: result.token, name: result.name, deviceId: result.deviceId, server: server);
    await vault.save(s);
    _useSession(s);
    notifyListeners();
  }

  /// Removes this phone from the account (unless the server already did) and forgets everything on it.
  Future<void> signOut({bool serverToo = true}) async {
    final s = session;
    if (s == null) return;
    if (serverToo) {
      try {
        await api?.removeDevice(s.deviceId);
      } catch (_) {}
    }
    store.removeListener(_onLocalEdit);
    sync?.removeListener(_onSync);
    sync?.dispose();
    sync = null;
    push.detach();
    api = null;
    session = null;
    await vault.clear();
    store.wipe();
    notifyListeners();
  }
}

enum AccountSignInOutcome { done, needsInvite, gaveUp, noBrowser }

class AccountSignIn {
  const AccountSignIn.done() : outcome = AccountSignInOutcome.done, clerkSession = null;
  const AccountSignIn.needsInvite(String this.clerkSession) : outcome = AccountSignInOutcome.needsInvite;
  const AccountSignIn.gaveUp() : outcome = AccountSignInOutcome.gaveUp, clerkSession = null;
  const AccountSignIn.noBrowser() : outcome = AccountSignInOutcome.noBrowser, clerkSession = null;
  final AccountSignInOutcome outcome;
  final String? clerkSession;
}

/// Set in main() with the real controller.
final appProvider = ChangeNotifierProvider<AppController>((ref) => throw UnimplementedError('override in main'));

/// Rebuilds readers whenever the local copy changes.
/// Set in main() with the same store as the controller's (never rebuilt, so never disposed early).
final storeProvider = ChangeNotifierProvider<LocalStore>((ref) => throw UnimplementedError('override in main'));
