// Keeps the phone's copy and Thambi Cloud in step: send local edits, then fetch what changed
// since the last number seen. Runs on open, on a Firebase "sync" nudge, after edits (debounced)
// and on pull-to-refresh. Only one run at a time; a request during a run queues one more.
import 'dart:async';

import 'package:flutter/foundation.dart';

import 'api.dart';
import 'local_store.dart';

enum SyncState { idle, syncing, offline, signedOut }

class SyncEngine extends ChangeNotifier {
  SyncEngine(this._store, this._api);

  final LocalStore _store;
  final ThambiApi _api;
  SyncState state = SyncState.idle;
  String? lastError;
  DateTime? lastSynced;
  Future<void>? _running;
  bool _again = false;
  Timer? _debounce;

  /// Sync soon (after edits), so a burst of changes goes up as one request.
  void soon() {
    _debounce?.cancel();
    _debounce = Timer(const Duration(seconds: 2), run);
  }

  Future<void> run() {
    if (_running != null) {
      _again = true;
      return _running!;
    }
    _running = _loop().whenComplete(() => _running = null);
    return _running!;
  }

  Future<void> _loop() async {
    do {
      _again = false;
      await _once();
    } while (_again && state != SyncState.signedOut);
  }

  Future<void> _once() async {
    _set(SyncState.syncing);
    try {
      // Up: in batches of 50.
      for (var round = 0; round < 20; round++) {
        final dirty = _store.dirtyItems();
        if (dirty.isEmpty) break;
        final results = await _api.push(dirty);
        // ok, stale (the server has a newer copy: the pull below brings it), or refused for good.
        _store.markPushed(dirty.where((i) => results.containsKey('${i.kind}/${i.id}')).toList());
        final quota = results.values.contains('quota');
        if (quota) lastError = 'Your Thambi Cloud space is full. Delete some documents.';
        if (dirty.length < 50) break;
      }
      // Down.
      var since = _store.syncedRev;
      for (var round = 0; round < 50; round++) {
        final page = await _api.pull(since);
        _store.applyRemote(page.items);
        since = page.rev;
        _store.syncedRev = since;
        if (!page.more) break;
      }
      lastSynced = DateTime.now();
      if (lastError?.startsWith('Your Thambi Cloud space') != true) lastError = null;
      _set(SyncState.idle);
    } on ApiError catch (e) {
      lastError = e.message;
      _set(e.isSignedOut ? SyncState.signedOut : SyncState.offline);
    } catch (_) {
      lastError = 'No connection. Your changes are saved on this phone.';
      _set(SyncState.offline);
    }
  }

  void _set(SyncState next) {
    state = next;
    notifyListeners();
  }

  @override
  void dispose() {
    _debounce?.cancel();
    super.dispose();
  }
}
