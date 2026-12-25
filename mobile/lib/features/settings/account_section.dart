// Who is signed in, sync, exam reminders, and signing this phone out.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';

import '../../core/app_controller.dart';
import '../../core/sync_engine.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../privacy/privacy_switches.dart';

class AccountSection extends ConsumerWidget {
  const AccountSection({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final app = ref.watch(appProvider);
    final c = context.colors;
    final sync = app.sync;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      const SectionLabel('Account'),
      Group(children: [
        ListTile(leading: const Icon(Icons.person_outline), title: Text(app.session?.name ?? ''), subtitle: const Text('Thambi Cloud')),
        SyncSwitch(detail: app.settings.syncOn ? 'Exams, notes, cards and plan.' : 'Not syncing. Thambi works from its copy on this phone.'),
        if (sync != null)
          ListenableBuilder(
            listenable: sync,
            builder: (context, _) => ListTile(
              leading: Icon(sync.state == SyncState.offline ? Icons.cloud_off_outlined : Icons.cloud_done_outlined, color: sync.state == SyncState.offline ? c.textTertiary : c.cool),
              title: Text(switch (sync.state) {
                SyncState.syncing => 'Syncing…',
                SyncState.offline => 'Offline',
                _ => sync.lastSynced == null ? 'Not synced yet' : 'Synced at ${DateFormat('HH:mm').format(sync.lastSynced!)}',
              }),
              subtitle: sync.lastError == null ? null : Text(sync.lastError!),
              trailing: TextButton(onPressed: sync.state == SyncState.syncing ? null : sync.run, child: const Text('Sync now')),
            ),
          ),
        const RemindersSwitch(detail: '7 days, 3 days and the day before, and the morning of.'),
      ]),
    ]);
  }
}

class SignOutButton extends ConsumerWidget {
  const SignOutButton({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final c = context.colors;
    return OutlinedButton(
      style: OutlinedButton.styleFrom(foregroundColor: c.danger),
      onPressed: () async {
        final app = ref.read(appProvider);
        final ok = await showDialog<bool>(
          context: context,
          builder: (context) => AlertDialog(
            scrollable: true,
            title: const Text('Sign out of this phone?'),
            content: const Text('This phone is removed from your account and its copy of your exams, notes and cards is deleted. What was synced stays on your computer and in Thambi Cloud.'),
            actions: [
              TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Cancel')),
              TextButton(onPressed: () => Navigator.pop(context, true), style: TextButton.styleFrom(foregroundColor: c.danger), child: const Text('Sign out')),
            ],
          ),
        );
        if (ok == true) await app.signOut();
      },
      child: const Text('Sign out of this phone'),
    );
  }
}
