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

  /// The student's space in Thambi Cloud, as the server last said. Null until it has.
  int? usedBytes;
  int? limitBytes;

  /// What the server does not take. "quota" is no space left; the other two do not fit at all.
  static const _refusals = {'quota', 'too_large', 'invalid'};

  /// Some changes were refused because the student's space is full. They wait on the phone and are
  /// sent again when something was deleted, an hour later, and when the app is opened the next time.
  bool _isFull = false;
  DateTime? _refusedAt;

  /// Said until Thambi is opened the next time, so nobody wonders where their notes went.
  bool _deletedElsewhere = false;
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

  /// When the run that is going on now is over. A stopped engine ends its run at the next answer.
  Future<void> get finished => _running ?? Future.value();

  Future<void> _loop() async {
    do {
      _again = false;
      await _once();
    } while (_again && !_disposed && state != SyncState.signedOut);
  }

  Future<void> _once() async {
    _set(SyncState.syncing);
    try {
      final refusedAt = _refusedAt;
      if (refusedAt == null || DateTime.now().difference(refusedAt) >= const Duration(hours: 1)) _sendRefusedAgain();
      // Up: in batches limited by number and size (scanned pages are large).
      for (var round = 0; round < 60; round++) {
        final dirty = _store.dirtyItems();
        if (dirty.isEmpty) break;
        final Map<String, String> results;
        try {
          results = await _api.push(dirty, epoch: _store.syncedEpoch);
        } on ApiError catch (e) {
          if (!e.isDeletedElsewhere) rethrow;
          if (_disposed) return;
          _startOver();
          // Without the old number, what was never sent may go up now.
          continue;
        }
        String? statusOf(SyncItem i) => results['${i.kind}/${i.id}'];
        if (_disposed) return;
        // ok, or stale (the server has a newer copy: the pull below brings it).
        _store.markPushed(dirty.where((i) => statusOf(i) != null && !_refusals.contains(statusOf(i))).toList());
        final refused = dirty.where((i) => _refusals.contains(statusOf(i))).toList();
        _store.markRefused(refused);
        if (refused.isNotEmpty) _refusedAt = DateTime.now();
        if (results.values.contains('quota')) _isFull = true;
        // A deletion that went up made room.
        if (dirty.any((i) => i.deleted && statusOf(i) == 'ok')) _sendRefusedAgain();
        // Nothing was looked at: asking again at once would not help.
        if (!dirty.any((i) => statusOf(i) != null)) break;
      }
      // Down.
      var since = _store.syncedRev;
      for (var round = 0; round < 50; round++) {
        final page = await _api.pull(since);
        // The student signed out meanwhile: this answer must not land in the store that was just emptied.
        if (_disposed) return;
        final epoch = page.epoch, known = _store.syncedEpoch;
        if (epoch != null && epoch != known) {
          if (known != null) {
            _startOver();
            since = 0;
          }
          _store.syncedEpoch = epoch;
          // This answer was only what is new since the old copy: ask for everything.
          if (known != null) continue;
        }
        // Another device deleted something, or the computer took a scanned page: there is room again.
        if (_store.applyRemote(page.items) && _sendRefusedAgain()) _again = true;
        since = page.rev;
        _store.syncedRev = since;
        usedBytes = page.usedBytes ?? usedBytes;
        limitBytes = page.limitBytes ?? limitBytes;
        if (!page.more) break;
      }
      lastSynced = DateTime.now();
      lastError = _isFull
          ? 'Your Thambi Cloud space is full. Delete some documents.'
          : _deletedElsewhere
              ? 'Your synced data was deleted from another device, so it is gone from this phone too.'
              : null;
      _set(SyncState.idle);
    } on ApiError catch (e) {
      lastError = e.message;
      _set(e.isSignedOut ? SyncState.signedOut : SyncState.offline);
    } catch (_) {
      lastError = 'No connection. Your changes are saved on this phone.';
      _set(SyncState.offline);
    }
  }

  void _startOver() {
    _store.forgetSyncedElsewhere();
    _deletedElsewhere = true;
  }

  bool _sendRefusedAgain() {
    _isFull = false;
    return _store.sendRefusedAgain();
  }

  bool _disposed = false;

  void _set(SyncState next) {
    // Signing out or switching sync off can end the engine in the middle of a run.
    if (_disposed) return;
    state = next;
    notifyListeners();
  }

  @override
  void dispose() {
    _disposed = true;
    _debounce?.cancel();
    super.dispose();
  }
}
