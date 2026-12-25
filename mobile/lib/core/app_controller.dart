// Holds the app's services and who is signed in. Screens read it through Riverpod.
import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/legacy.dart';

import '../rules/policy.dart';
import 'api.dart';
import 'app_lock.dart';
import 'local_store.dart';
import 'loopback_signin.dart';
import 'notices.dart';
import 'phone_parts.dart';
import 'phone_settings.dart';
import 'push.dart';
import 'sent_counter.dart';
import 'session.dart';
import 'study_focus.dart';
import 'study_reminder.dart';
import 'study_store.dart';
import 'sync_engine.dart';

class AppController extends ChangeNotifier {
  AppController({required this.store, required this.vault, this.server = defaultServer});

  final LocalStore store;
  final SessionVault vault;
  final String server;
  late final Notices notices = Notices(onOpen: (location) => openNext.value = location);
  late final PushService push = PushService(onSyncNudge: () => sync?.run(), notices: notices, wanted: () => settings.examReminders);

  /// Where a tapped notification wants to go. It waits here until the app can be used, so a tap
  /// that also starts the app is not lost.
  final openNext = ValueNotifier<String?>(null);

  /// What another app shared into Thambi, waiting for the Ask page.
  final shared = ValueNotifier<SharedItem?>(null);
  late final PhoneSettings settings = PhoneSettings(store);

  /// What left this phone today, as numbers.
  late final SentCounter sent = SentCounter(store);

  /// Flashcards, plans and study days in the phone's own copy, and the focus timer.
  late final StudyStore study = StudyStore(store);
  late final StudyFocus focus = StudyFocus(study, notices);

  /// Whatever waits for the app to be usable (a tapped reminder, a share) also waits for this.
  late final AppLock lock = AppLock(settings)..addListener(notifyListeners);

  Session? session;
  ThambiApi? api;
  SyncEngine? sync;
  bool ready = false;

  bool get signedIn => session != null;

  /// Nothing is sent, and no other service is started, before the student agreed to the current
  /// privacy policy.
  bool get hasAgreed => settings.agreedPolicy >= currentPolicyVersion;

  /// Signed in, agreed, past the first pages and not locked: the app can be used.
  bool get inUse => ready && signedIn && hasAgreed && !lock.locked;

  Future<void> start() async {
    settings.addListener(_onSettings);
    unawaited(notices.start());
    try {
      final saved = await vault.load();
      if (saved != null) _useSession(saved);
    } catch (e) {
      // Android can lose the key to its safe storage. Signing in again helps, an empty page does not.
      debugPrint('The sign-in could not be read: ${e.runtimeType}');
    }
    ready = true;
    notifyListeners();
  }

  void _useSession(Session s) {
    _disconnect();
    session = s;
    api = ThambiApi(baseUrl: s.server.isEmpty ? server : s.server, token: s.token, onSent: sent.add);
    _connect();
  }

  void _onSettings() {
    if (hasAgreed && settings.syncOn) {
      _connect();
    } else {
      _disconnect();
    }
    notifyListeners();
  }

  /// Starts syncing and notifications, if the student is signed in, agreed, and has sync on.
  void _connect() {
    final api = this.api;
    if (api == null || sync != null || _syncHeld || !hasAgreed || !settings.syncOn) return;
    sync = SyncEngine(store, api)..addListener(_onSync);
    store.addListener(_onLocalEdit);
    unawaited(sync!.run());
    unawaited(push.init().then((_) => push.attach(api)));
  }

  void _disconnect() {
    store.removeListener(_onLocalEdit);
    sync?.removeListener(_onSync);
    sync?.dispose();
    sync = null;
    push.detach();
  }

  void _onSync() {
    // After this notification ends: signing out disposes the sync engine, which must not happen
    // while it is still notifying its listeners.
    if (sync?.state == SyncState.signedOut) scheduleMicrotask(() => unawaited(signOut(serverToo: false)));
  }

  void _onLocalEdit() {
    // Local edits mark rows dirty; send them shortly. Remote changes don't, so this stays quiet.
    // Looked at every time: an edit right after another change must not wait for the next one.
    if (store.dirtyItems(limit: 1).isNotEmpty) sync?.soon();
  }

  /// Pairs with the code shown on the computer (scanned or typed).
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

  // ---- reminders

  /// Exam reminders on this phone. Off: Thambi Cloud first forgets where to send them; when it
  /// does not answer, this throws and the switch stays as it was. On: Android may ask first.
  /// Returns whether reminders will come.
  Future<bool> turnReminders({required bool on}) async {
    final api = this.api;
    if (!on) {
      await api?.forgetNotifications();
      settings.examReminders = false;
      unawaited(push.forget());
      return false;
    }
    settings.examReminders = true;
    return api != null && await push.turnOn(api);
  }

  /// Whether a reminder on the lock screen names the subject. Thambi Cloud writes the reminders,
  /// so it is told first; when it does not answer, this throws and the switch stays as it was.
  Future<void> showSubjectInReminders(bool on) async {
    await api?.updateDevice(reminderText: on ? 'full' : 'private');
    settings.subjectInReminders = on;
  }

  // ---- deleting

  /// While something is being deleted: a sync in the middle would bring it back.
  bool _syncHeld = false;

  Future<void> _holdSync() async {
    _syncHeld = true;
    final running = sync?.finished;
    _disconnect();
    notifyListeners();
    await running;
  }

  void _releaseSync() {
    _syncHeld = false;
    _connect();
    notifyListeners();
  }

  /// What studying planned on this phone goes with the data it was about: the daily reminders, a
  /// running focus session and its notification.
  void _forgetStudy() {
    focus.forget();
    unawaited(notices.reschedule(studyNotices, const []));
  }

  /// Deletes what was synced from Thambi Cloud, and only when that worked also from this phone.
  Future<void> deleteSynced() async {
    final api = this.api;
    if (api == null) return;
    await _holdSync();
    try {
      await api.deleteSynced();
      store.forgetSynced();
      _forgetStudy();
      unawaited(PhoneWidget.clear());
    } finally {
      _releaseSync();
    }
  }

  /// Deletes the account in Thambi Cloud. Returns what the server says is left to do by hand, if
  /// anything. The caller shows it and then calls [signOut]: until then nothing syncs.
  Future<String?> deleteAccount() async {
    final api = this.api;
    if (api == null) return null;
    await _holdSync();
    try {
      final left = await api.deleteAccount();
      _forgetStudy();
      return left;
    } catch (_) {
      _releaseSync();
      rethrow;
    }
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
    _disconnect();
    api = null;
    session = null;
    _syncHeld = false;
    shared.value = null;
    await vault.clear();
    // The welcome pages are about the app, not about the student who was signed in.
    final welcomed = settings.welcomeDone;
    _forgetStudy();
    store.wipe();
    settings.cleared(welcomeDone: welcomed);
    unawaited(PhoneWidget.clear());
    unawaited(PhoneShare.instance.clear());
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

/// The student's choices on this phone.
final settingsProvider = ChangeNotifierProvider<PhoneSettings>((ref) => ref.read(appProvider).settings);

/// Rebuilds readers whenever the local copy changes.
/// Set in main() with the same store as the controller's (never rebuilt, so never disposed early).
final storeProvider = ChangeNotifierProvider<LocalStore>((ref) => throw UnimplementedError('override in main'));
