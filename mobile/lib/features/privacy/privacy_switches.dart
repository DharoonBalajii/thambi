// The switches that decide what leaves this phone. The same ones are on "What leaves this phone"
// and in Settings, so they are written once. Where Thambi Cloud has to know, it is told first, and
// the switch only moves when it answered.
import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/app_controller.dart';
import '../../core/app_lock.dart';
import '../../core/crash_reports.dart';
import '../../core/phone_parts.dart';

/// Why something did not happen, for the student.
String whyNot(Object error, {required String nothing}) => switch (error) {
      ApiError(:final message) => message,
      TimeoutException() => 'Thambi Cloud did not answer. Try again.',
      _ => 'No connection. $nothing',
    };

class SyncSwitch extends ConsumerWidget {
  const SyncSwitch({super.key, required this.detail});
  final String detail;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final settings = ref.watch(settingsProvider);
    return SwitchListTile(
      secondary: const Icon(Icons.sync),
      title: const Text('Sync with your computer'),
      subtitle: Text(detail),
      value: settings.syncOn,
      onChanged: (on) => settings.syncOn = on,
    );
  }
}

class RemindersSwitch extends ConsumerStatefulWidget {
  const RemindersSwitch({super.key, required this.detail});
  final String detail;
  @override
  ConsumerState<RemindersSwitch> createState() => _RemindersSwitchState();
}

class _RemindersSwitchState extends ConsumerState<RemindersSwitch> {
  /// Whether Android lets Thambi show notifications.
  bool _allowed = false;
  bool _busy = false;
  late final AppLifecycleListener _life;

  @override
  void initState() {
    super.initState();
    // The student may just have changed it in Android's settings.
    _life = AppLifecycleListener(onResume: _look);
    _look();
  }

  @override
  void dispose() {
    _life.dispose();
    super.dispose();
  }

  Future<void> _look() async {
    var allowed = false;
    try {
      allowed = await ref.read(appProvider).push.isAllowed;
    } catch (_) {
      // Then the switch shows "off", and turning it on tries again.
    }
    if (mounted) setState(() => _allowed = allowed);
  }

  Future<void> _turn(bool on) async {
    final app = ref.read(appProvider), messenger = ScaffoldMessenger.of(context);
    setState(() => _busy = true);
    SnackBar? say;
    try {
      final comes = await app.turnReminders(on: on);
      if (on && !comes) {
        // Without `persist: false` a message with a button stays until it is pressed.
        say = const SnackBar(persist: false, content: Text('Android does not let Thambi show notifications.'), action: SnackBarAction(label: 'Open settings', onPressed: PhoneApp.openSettings));
      }
    } catch (e) {
      say = SnackBar(content: Text(whyNot(e, nothing: on ? 'Reminders start when Thambi opens with a connection.' : 'Reminders stay on.')));
    }
    if (say != null) messenger.showSnackBar(say);
    await _look();
    if (mounted) setState(() => _busy = false);
  }

  @override
  Widget build(BuildContext context) {
    final app = ref.watch(appProvider);
    if (!app.push.available) {
      return const ListTile(leading: Icon(Icons.notifications_none), title: Text('Exam reminders'), subtitle: Text('Not available in this build.'));
    }
    return SwitchListTile(
      secondary: const Icon(Icons.notifications_none),
      title: const Text('Exam reminders'),
      subtitle: Text(widget.detail),
      value: app.settings.examReminders && _allowed,
      onChanged: _busy ? null : _turn,
    );
  }
}

/// Off: "An exam is close". On: the reminder names the subject, also on the lock screen.
class SubjectSwitch extends ConsumerStatefulWidget {
  const SubjectSwitch({super.key});
  @override
  ConsumerState<SubjectSwitch> createState() => _SubjectSwitchState();
}

class _SubjectSwitchState extends ConsumerState<SubjectSwitch> {
  bool _busy = false;

  Future<void> _turn(bool on) async {
    final app = ref.read(appProvider), messenger = ScaffoldMessenger.of(context);
    setState(() => _busy = true);
    try {
      await app.showSubjectInReminders(on);
    } catch (e) {
      messenger.showSnackBar(SnackBar(content: Text(whyNot(e, nothing: 'Reminders stay as they were.'))));
    }
    if (mounted) setState(() => _busy = false);
  }

  @override
  Widget build(BuildContext context) {
    final on = ref.watch(settingsProvider).subjectInReminders;
    return SwitchListTile(
      secondary: const Icon(Icons.short_text),
      title: const Text('Show the subject in reminders'),
      subtitle: Text(on ? 'Anyone who sees your lock screen can read it.' : 'A reminder says only that an exam is close.'),
      value: on,
      onChanged: _busy ? null : _turn,
    );
  }
}

class CrashReportsSwitch extends ConsumerWidget {
  const CrashReportsSwitch({super.key, required this.detail});
  final String detail;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final settings = ref.watch(settingsProvider);
    if (!CrashReports.isSetUp) {
      return const ListTile(leading: Icon(Icons.build_outlined), title: Text('Crash reports'), subtitle: Text('Not set up in this build. Nothing is sent.'));
    }
    return SwitchListTile(
      secondary: const Icon(Icons.build_outlined),
      title: const Text('Send crash reports'),
      subtitle: Text(detail),
      value: settings.crashReports,
      onChanged: (on) => settings.crashReports = on,
    );
  }
}

class AppLockSwitch extends ConsumerWidget {
  const AppLockSwitch({super.key});

  Future<void> _turn(BuildContext context, AppLock lock, bool on) async {
    final messenger = ScaffoldMessenger.of(context);
    final change = on ? await lock.turnOn() : await lock.turnOff();
    if (change == LockChange.noScreenLock) {
      messenger.showSnackBar(const SnackBar(content: Text('This phone has no screen lock. Set a PIN, pattern or fingerprint in Android\'s settings first.')));
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final settings = ref.watch(settingsProvider), lock = ref.read(appProvider).lock;
    return SwitchListTile(
      secondary: const Icon(Icons.lock_outline),
      title: const Text('App lock'),
      subtitle: const Text('Asks for this phone\'s fingerprint, face or PIN when Thambi opens, and after a minute away.'),
      value: settings.appLock,
      onChanged: (on) => _turn(context, lock, on),
    );
  }
}
