// Notifications through Firebase Cloud Messaging. The server decides when an exam reminder is
// due and sends it; a data-only {"t":"sync"} message means "something changed, sync now".
//
// Firebase is optional at build time: without android/app/google-services.json, initializing
// fails, [available] stays false, and the app works without notifications.
import 'dart:async';

import 'package:firebase_core/firebase_core.dart';
import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_local_notifications/flutter_local_notifications.dart';
import 'package:flutter_timezone/flutter_timezone.dart';

// getToken / onTokenRefresh give the registration token the server's FCM HTTP v1 sender expects
// (message.token). The newer register()/onRegistered gives an installation id for a different
// send path; switch both sides together when the server moves to it.
// ignore_for_file: deprecated_member_use

import 'api.dart';

const _channel = AndroidNotificationChannel('exams', 'Exam reminders', description: 'Reminders as your exams get close.', importance: Importance.high);

/// Runs in its own isolate when a message arrives while the app is closed. Notification
/// messages are shown by Android itself; sync nudges wait until the app is opened.
@pragma('vm:entry-point')
Future<void> firebaseBackgroundHandler(RemoteMessage message) async {}

class PushService {
  PushService({required this.onSyncNudge, required this.onOpenExam});

  final VoidCallback onSyncNudge;
  final void Function(String examId) onOpenExam;
  final _local = FlutterLocalNotificationsPlugin();
  final _subscriptions = <StreamSubscription>[];
  bool available = false;
  ThambiApi? _api;

  Future<void> init() async {
    try {
      await Firebase.initializeApp();
      available = true;
    } catch (_) {
      debugPrint('Firebase is not set up in this build: notifications are off.');
      return;
    }
    FirebaseMessaging.onBackgroundMessage(firebaseBackgroundHandler);
    await _local.initialize(
      settings: const InitializationSettings(android: AndroidInitializationSettings('@drawable/ic_notification')),
      onDidReceiveNotificationResponse: (response) {
        final payload = response.payload;
        if (payload != null && payload.startsWith('exam:')) onOpenExam(payload.substring(5));
      },
    );
    await _local.resolvePlatformSpecificImplementation<AndroidFlutterLocalNotificationsPlugin>()?.createNotificationChannel(_channel);

    _subscriptions.add(FirebaseMessaging.onMessage.listen(_foreground));
    _subscriptions.add(FirebaseMessaging.onMessageOpenedApp.listen(_opened));
    final initial = await FirebaseMessaging.instance.getInitialMessage();
    if (initial != null) _opened(initial);
    _subscriptions.add(FirebaseMessaging.instance.onTokenRefresh.listen((token) => _report(token)));
  }

  /// Signed in: tell the server where to send this phone's notifications.
  Future<void> attach(ThambiApi api) async {
    _api = api;
    if (!available) {
      await _reportTimeZoneOnly();
      return;
    }
    // Only registers if permission was already given; asking happens after the first exam save.
    final settings = await FirebaseMessaging.instance.getNotificationSettings();
    if (settings.authorizationStatus == AuthorizationStatus.authorized) {
      await _report(await FirebaseMessaging.instance.getToken());
    } else {
      await _reportTimeZoneOnly();
    }
  }

  void detach() => _api = null;

  Future<bool> get isAllowed async {
    if (!available) return false;
    final settings = await FirebaseMessaging.instance.getNotificationSettings();
    return settings.authorizationStatus == AuthorizationStatus.authorized;
  }

  /// Asks Android 13+ for permission (once; afterwards it only opens if allowed) and registers.
  Future<bool> askPermission() async {
    if (!available) return false;
    final settings = await FirebaseMessaging.instance.requestPermission();
    final allowed = settings.authorizationStatus == AuthorizationStatus.authorized;
    if (allowed) await _report(await FirebaseMessaging.instance.getToken());
    return allowed;
  }

  Future<void> _report(String? fcmToken) async {
    final api = _api;
    if (api == null || fcmToken == null) return;
    try {
      await api.updateDevice(fcmToken: fcmToken, timeZone: await _timeZone());
    } catch (e) {
      debugPrint('Could not register for notifications: $e');
    }
  }

  Future<void> _reportTimeZoneOnly() async {
    try {
      await _api?.updateDevice(timeZone: await _timeZone());
    } catch (_) {}
  }

  Future<String?> _timeZone() async {
    try {
      return (await FlutterTimezone.getLocalTimezone()).identifier;
    } catch (_) {
      return null;
    }
  }

  void _foreground(RemoteMessage message) {
    if (message.data['t'] == 'sync') {
      onSyncNudge();
      return;
    }
    final notification = message.notification;
    if (notification == null) return;
    // In the foreground Android does not show it by itself.
    _local.show(
      id: message.hashCode & 0x7fffffff,
      title: notification.title,
      body: notification.body,
      notificationDetails: NotificationDetails(
        android: AndroidNotificationDetails(_channel.id, _channel.name, channelDescription: _channel.description, importance: Importance.high, priority: Priority.high, icon: '@drawable/ic_notification'),
      ),
      payload: message.data['exam'] is String ? 'exam:${message.data['exam']}' : null,
    );
  }

  void _opened(RemoteMessage message) {
    final exam = message.data['exam'];
    if (exam is String) onOpenExam(exam);
  }

  void dispose() {
    for (final s in _subscriptions) {
      s.cancel();
    }
  }
}
