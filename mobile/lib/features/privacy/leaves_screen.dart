// What leaves this phone: what is sent, to whom, and when, with the switches to stop it. Under it
// today's numbers, and what never leaves.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/app_controller.dart';
import '../../core/phone_parts.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/sent_counts.dart';
import 'privacy_switches.dart';

class LeavesScreen extends ConsumerStatefulWidget {
  const LeavesScreen({super.key});
  @override
  ConsumerState<LeavesScreen> createState() => _LeavesScreenState();
}

class _LeavesScreenState extends ConsumerState<LeavesScreen> {
  /// How this phone turns speech into text. Null until Android has said.
  Hearing? _hearing;

  @override
  void initState() {
    super.initState();
    PhoneVoice.instance.hearing().then((hearing) {
      if (mounted) setState(() => _hearing = hearing);
    });
  }

  @override
  Widget build(BuildContext context) {
    final app = ref.watch(appProvider), settings = ref.watch(settingsProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('What leaves this phone')),
      // A Column, not a lazy list: the page is short, and every row is there for a screen reader.
      body: SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xxl),
        child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          const SectionLabel('What is sent, to whom, and when'),
          Group(children: [
            const _Row(
              icon: Icons.chat_bubble_outline,
              title: 'Questions and pictures',
              text: 'Only when you ask for something: your question, the parts of your notes it needs, and pictures you add. They go to Thambi Cloud, which passes them to the AI service and keeps only counts and cost, unless you report an answer.',
            ),
            const _Row(
              icon: Icons.flag_outlined,
              title: 'Report this answer',
              text: 'Only when you press "Send report": the reason, your note, the question, the answer and the version of the app. No picture. '
                  'The owner of Thambi reads it without seeing your name. It is kept for up to 90 days, and deleted with your account.',
            ),
            SyncSwitch(
              detail: settings.syncOn
                  ? 'Your exams, notes, cards, plan and study minutes go to Thambi Cloud shortly after a change, so your computer shows the same. Pages you scan wait there until your computer takes them, for up to 14 days.'
                  : 'Off. Thambi works from its copy on this phone. What was synced before stays in Thambi Cloud until you delete it in Settings.',
            ),
            RemindersSwitch(
              detail: 'Thambi Cloud sends them through Google\'s notification service, which sees '
                  '${settings.subjectInReminders ? 'the subject and the day' : 'only that an exam is close'}.'
                  '${settings.syncOn ? '' : ' With sync off, they come only for exams that were synced before.'}',
            ),
            ..._speech(settings.speechServiceAllowed, (on) => settings.speechServiceAllowed = on),
            const CrashReportsSwitch(detail: 'When Thambi fails: the kind of error, where in Thambi\'s code it was, and the versions of Thambi and Android. They go to Sentry the next time Thambi opens.'),
            const _Row(
              icon: Icons.person_outline,
              title: 'Signing in',
              text: 'With an account, your browser shows a page of Clerk, our sign-in service, which keeps your email address. Thambi Cloud keeps a username, and this phone\'s name and time zone so reminders come at the right hour.',
            ),
          ]),
          const SectionLabel('Today'),
          ListenableBuilder(
            listenable: app.sent,
            builder: (context, _) => Group(children: [
              for (final (label, what) in const [
                ('Questions', Sent.questions),
                ('Pictures', Sent.pictures),
                ('Reported answers', Sent.reports),
                ('Syncs', Sent.syncs),
                ('Crash reports', Sent.crashReports),
              ])
                _Count(label, app.sent.today(what)),
            ]),
          ),
          const SectionLabel('What never leaves'),
          const Group(children: [
            _Row(icon: Icons.location_off_outlined, title: 'Where and when a picture was taken', text: 'The place, the time and the phone\'s model are taken out before a picture is sent.'),
            _Row(icon: Icons.forum_outlined, title: 'Your conversations', text: 'They are not kept anywhere but on this phone, except an answer you report. A question takes the last few messages along, so that Thambi knows what you mean.'),
            _Row(icon: Icons.timer_outlined, title: 'The focus timer', text: 'It runs on this phone. Only the minutes of a day sync.'),
          ]),
        ]),
      ),
    );
  }

  List<Widget> _speech(bool allowed, ValueChanged<bool> allow) => switch (_hearing) {
        Hearing.onPhone => const [_Row(icon: Icons.mic_none, title: 'Asking out loud', text: 'This phone turns your speech into text by itself. No sound leaves it.')],
        Hearing.throughService => [
            SwitchListTile(
              secondary: const Icon(Icons.mic_none),
              title: const Text('Asking out loud'),
              subtitle: Text(allowed ? 'While you speak, the sound goes to this phone\'s own speech service, not to Thambi.' : 'Off. No sound leaves this phone.'),
              value: allowed,
              onChanged: allow,
            ),
          ],
        Hearing.none || null => const [],
      };
}

class _Row extends StatelessWidget {
  const _Row({required this.icon, required this.title, required this.text});
  final IconData icon;
  final String title;
  final String text;

  @override
  Widget build(BuildContext context) => ListTile(leading: Icon(icon), title: Text(title), subtitle: Text(text));
}

class _Count extends StatelessWidget {
  const _Count(this.label, this.count);
  final String label;
  final int count;

  @override
  Widget build(BuildContext context) => MergeSemantics(
        child: ListTile(title: Text(label), trailing: Text('$count', style: context.text.bodyLarge?.copyWith(fontFamily: monoFamily))),
      );
}
