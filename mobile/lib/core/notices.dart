// Notifications this phone makes by itself: a reminder that arrives while Thambi is open, and
// reminders planned ahead on the phone. One plugin, started once. Nothing here uses the network.
import 'package:flutter/foundation.dart';
import 'package:flutter_local_notifications/flutter_local_notifications.dart';
import 'package:timezone/timezone.dart' as tz;

/// A notification planned for later.
class PlannedNotice {
  const PlannedNotice({required this.id, required this.at, required this.title, required this.body, required this.location});
  final int id;
  final DateTime at;
  final String title;
  final String body;

  /// What a tap opens, as an address inside the app ("/practice").
  final String location;
}

class Notices {
  Notices({required this.onOpen});

  /// A notification was tapped. The address was checked: only pages inside the app get here.
  final void Function(String location) onOpen;

  static const _exams = AndroidNotificationChannel('exams', 'Exam reminders', description: 'Reminders as your exams get close.', importance: Importance.high);
  static const _study = AndroidNotificationChannel('study', 'Study reminder', description: 'Once a day, when flashcards are due, and at the end of a focus session.', importance: Importance.defaultImportance);

  final _plugin = FlutterLocalNotificationsPlugin();
  Future<bool>? _starting;

  /// False where notifications cannot work (tests, another system).
  Future<bool> start() => _starting ??= _start();

  Future<bool> _start() async {
    try {
      await _plugin.initialize(
        settings: const InitializationSettings(android: AndroidInitializationSettings('@drawable/ic_notification')),
        onDidReceiveNotificationResponse: (response) => open(response.payload),
      );
      await _android?.createNotificationChannel(_exams);
      await _android?.createNotificationChannel(_study);
      // Thambi was closed and a tap on one of these opened it.
      final launch = await _plugin.getNotificationAppLaunchDetails();
      if (launch != null && launch.didNotificationLaunchApp) open(launch.notificationResponse?.payload);
      return true;
    } catch (_) {
      debugPrint('Notifications made on this phone are not available.');
      return false;
    }
  }

  AndroidFlutterLocalNotificationsPlugin? get _android => _plugin.resolvePlatformSpecificImplementation<AndroidFlutterLocalNotificationsPlugin>();

  static final _known = RegExp(r'^/(practice|focus|exams/[A-Za-z0-9._-]{1,80})$');

  void open(String? location) {
    if (location != null && _known.hasMatch(location)) onOpen(location);
  }

  /// Asks Android 13 and later for permission. Afterwards Android only asks again if it wants to.
  Future<bool> askPermission() async {
    if (!await start()) return false;
    try {
      return await _android?.requestNotificationsPermission() ?? false;
    } catch (_) {
      return false;
    }
  }

  Future<bool> get isAllowed async {
    if (!await start()) return false;
    try {
      return await _android?.areNotificationsEnabled() ?? false;
    } catch (_) {
      return false;
    }
  }

  /// Shows an exam reminder now (Android does not show one by itself while the app is open).
  Future<void> showExam({required int id, String? title, String? body, String? examId}) async {
    if (!await start()) return;
    await _plugin.show(id: id, title: title, body: body, notificationDetails: _details(_exams, Priority.high), payload: examId == null ? null : '/exams/$examId');
  }

  /// Cancels the notifications numbered [ids], then plans [planned]. Times are moments, not times
  /// of day, so they stay right without a time zone database. They may come a few minutes late:
  /// Android groups them to save battery.
  Future<void> reschedule(Iterable<int> ids, List<PlannedNotice> planned) async {
    if (!await start()) return;
    try {
      for (final id in ids) {
        await _plugin.cancel(id: id);
      }
      for (final notice in planned) {
        await _plugin.zonedSchedule(
          id: notice.id,
          title: notice.title,
          body: notice.body,
          scheduledDate: tz.TZDateTime.from(notice.at, tz.UTC),
          notificationDetails: _details(_study, Priority.defaultPriority),
          androidScheduleMode: AndroidScheduleMode.inexactAllowWhileIdle,
          payload: notice.location,
        );
      }
    } catch (e) {
      debugPrint('Could not plan the study reminder: ${e.runtimeType}');
    }
  }

  static NotificationDetails _details(AndroidNotificationChannel channel, Priority priority) => NotificationDetails(
        android: AndroidNotificationDetails(channel.id, channel.name, channelDescription: channel.description, importance: channel.importance, priority: priority, icon: '@drawable/ic_notification'),
      );
}
