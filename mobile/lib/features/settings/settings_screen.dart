// Account, notifications, sync status and signing this phone out.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';

import '../../core/app_controller.dart';
import '../../core/sync_engine.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';

class SettingsScreen extends ConsumerStatefulWidget {
  const SettingsScreen({super.key});
  @override
  ConsumerState<SettingsScreen> createState() => _SettingsScreenState();
}

class _SettingsScreenState extends ConsumerState<SettingsScreen> {
  bool? _notifications;

  @override
  void initState() {
    super.initState();
    ref.read(appProvider).push.isAllowed.then((v) {
      if (mounted) setState(() => _notifications = v);
    });
  }

  @override
  Widget build(BuildContext context) {
    final app = ref.watch(appProvider);
    final c = context.colors;
    final sync = app.sync;
    return Scaffold(
      appBar: AppBar(title: const Text('Settings')),
      body: ListView(padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl), children: [
        const SectionLabel('Account'),
        Group(children: [
          ListTile(leading: const Icon(Icons.person_outline), title: Text(app.session?.name ?? ''), subtitle: const Text('Thambi Cloud')),
        ]),
        const SectionLabel('Notifications'),
        Group(children: [
          ListTile(
            leading: const Icon(Icons.notifications_none),
            title: const Text('Exam reminders'),
            subtitle: Text(!app.push.available
                ? 'Not available in this build.'
                : _notifications == true
                    ? 'On. 7 days, 3 days and the day before, and the morning of.'
                    : 'Off'),
            trailing: app.push.available && _notifications == false
                ? TextButton(
                    onPressed: () async {
                      final ok = await app.push.askPermission();
                      if (mounted) setState(() => _notifications = ok);
                      if (!ok && context.mounted) {
                        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Turn on notifications for Thambi in Android settings.')));
                      }
                    },
                    child: const Text('Turn on'),
                  )
                : null,
          ),
        ]),
        const SectionLabel('Sync'),
        if (sync != null)
          ListenableBuilder(
            listenable: sync,
            builder: (context, _) => Group(children: [
              ListTile(
                leading: Icon(sync.state == SyncState.offline ? Icons.cloud_off_outlined : Icons.cloud_done_outlined, color: sync.state == SyncState.offline ? c.textTertiary : c.cool),
                title: Text(switch (sync.state) {
                  SyncState.syncing => 'Syncing…',
                  SyncState.offline => 'Offline',
                  _ => sync.lastSynced == null ? 'Not synced yet' : 'Synced at ${DateFormat('HH:mm').format(sync.lastSynced!)}',
                }),
                subtitle: sync.lastError == null ? null : Text(sync.lastError!),
                trailing: TextButton(onPressed: sync.state == SyncState.syncing ? null : sync.run, child: const Text('Sync now')),
              ),
            ]),
          ),
        const SizedBox(height: Space.xxl),
        OutlinedButton(
          style: OutlinedButton.styleFrom(foregroundColor: c.danger),
          onPressed: () async {
            final ok = await showDialog<bool>(
              context: context,
              builder: (context) => AlertDialog(
                title: const Text('Sign out of this phone?'),
                content: const Text('This phone is removed from your account and its copy of your exams and notes is deleted. They stay on your Mac and in Thambi Cloud.'),
                actions: [
                  TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Cancel')),
                  TextButton(onPressed: () => Navigator.pop(context, true), style: TextButton.styleFrom(foregroundColor: c.danger), child: const Text('Sign out')),
                ],
              ),
            );
            if (ok == true) await app.signOut();
          },
          child: const Text('Sign out of this phone'),
        ),
      ]),
    );
  }
}
