// Privacy: what leaves this phone, the app lock, reminder words, crash reports, the policy, and deleting.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/app_controller.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../privacy/delete_dialogs.dart';
import '../privacy/privacy_switches.dart';

class PrivacySection extends ConsumerWidget {
  const PrivacySection({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final danger = TextStyle(color: context.colors.danger);
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      const SectionLabel('Privacy'),
      Group(children: [
        ListTile(
          leading: const Icon(Icons.outbox_outlined),
          title: const Text('What leaves this phone'),
          subtitle: const Text('What is sent, to whom, and how to stop it.'),
          trailing: const Icon(Icons.chevron_right),
          onTap: () => context.push('/leaves'),
        ),
        const AppLockSwitch(),
        const SubjectSwitch(),
        const CrashReportsSwitch(detail: 'Where in its own code Thambi failed. Never what you wrote or asked.'),
        ListTile(leading: const Icon(Icons.policy_outlined), title: const Text('Privacy policy'), trailing: const Icon(Icons.chevron_right), onTap: () => context.push('/policy')),
        ListTile(
          leading: const Icon(Icons.cloud_off_outlined),
          title: Text('Delete synced data', style: danger),
          subtitle: const Text('Your account stays.'),
          onTap: () => askToDeleteSynced(context, ref.read(appProvider)),
        ),
        ListTile(
          leading: const Icon(Icons.person_off_outlined),
          title: Text('Delete my account', style: danger),
          subtitle: const Text('And everything kept with it.'),
          onTap: () => askToDeleteAccount(context, ref.read(appProvider)),
        ),
      ]),
    ]);
  }
}
