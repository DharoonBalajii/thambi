// Asked once, before anything is sent: the short version of the privacy policy, and a yes. Asked
// again when the policy's version goes up. There is no other way past this page.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart' hide Block;

import '../../core/app_controller.dart';
import '../../design/tokens.dart';
import '../../rules/markdown_blocks.dart';
import '../../rules/policy.dart';
import '../notes/notes_screen.dart' show BlockView;
import 'policy_screen.dart';

const _points = [
  (Icons.phone_android_outlined, 'Thambi works from its own copy on this phone. It has no analytics and no advertising.'),
  (Icons.chat_bubble_outline, 'When you ask something, your question and the parts of your notes it needs go through Thambi Cloud to the AI service. The server keeps only counts and cost, unless you choose to report an answer.'),
  (Icons.photo_camera_outlined, 'A picture you ask about goes the same way. Its place, its time and the phone\'s model are taken out first.'),
  (Icons.sync, 'Your exams, notes, cards and plan are also kept in Thambi Cloud, so your computer and this phone show the same. You can turn this off.'),
  (Icons.notifications_none, 'Exam reminders pass through Google\'s notification service. They say only that an exam is close, unless you choose to show the subject.'),
  (Icons.mic_none, 'When you ask out loud, this phone turns your speech into text. If it needs its own speech service for that, Thambi asks you first.'),
  (Icons.build_outlined, 'When Thambi fails, it can send a report of where in its own code that was, never what you wrote or asked. You can turn this off.'),
  (Icons.error_outline, 'Answers come from an AI model and can be wrong. Check what matters, and follow your college\'s rules on your own work.'),
];

class ConsentScreen extends ConsumerStatefulWidget {
  const ConsentScreen({super.key});
  @override
  ConsumerState<ConsentScreen> createState() => _ConsentScreenState();
}

class _ConsentScreenState extends ConsumerState<ConsentScreen> {
  /// What is new, in the policy's own words. Stays empty when it does not say, or cannot be read.
  List<Block> _changes = const [];

  /// Agreed to an older version before. Read once: pressing "I agree" must not change the page
  /// while it goes away.
  late final bool _isUpdate;

  @override
  void initState() {
    super.initState();
    _isUpdate = ref.read(settingsProvider).agreedPolicy > 0;
    if (_isUpdate) _readChanges();
  }

  Future<void> _readChanges() async {
    try {
      final changes = whatChanged(await loadPolicy());
      if (mounted) setState(() => _changes = changes);
    } catch (_) {
      // The page is complete without it, and the whole policy is one tap away.
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    // On a phone that is already signed in, something may have been sent under the older policy.
    final nothingSent = !_isUpdate && !ref.watch(appProvider).signedIn;
    return Scaffold(
      body: SafeArea(
        child: CustomScrollView(slivers: [
          SliverFillRemaining(
            hasScrollBody: false,
            child: Padding(
              padding: const EdgeInsets.all(Space.xl),
              child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                const SizedBox(height: Space.lg),
                Text(_isUpdate ? 'The privacy policy changed' : 'Before you start', style: context.text.headlineMedium),
                const SizedBox(height: Space.sm),
                Text(nothingSent ? 'Nothing has been sent yet.' : 'Nothing is sent until you agree.', style: context.text.bodyMedium),
                if (_changes.isNotEmpty) ...[
                  const SizedBox(height: Space.xl),
                  Text('What is new', style: context.text.titleMedium),
                  const SizedBox(height: Space.sm),
                  for (final block in _changes) BlockView(block),
                ],
                const SizedBox(height: Space.xl),
                for (final (icon, text) in _points)
                  Padding(
                    padding: const EdgeInsets.only(bottom: Space.lg),
                    child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                      Icon(icon, size: 20, color: c.cool),
                      const SizedBox(width: Space.md),
                      Expanded(child: Text(text, style: context.text.bodyMedium)),
                    ]),
                  ),
                const Spacer(),
                TextButton(onPressed: () => context.push('/policy'), child: const Text('Read the privacy policy')),
                const SizedBox(height: Space.sm),
                FilledButton(onPressed: () => ref.read(settingsProvider).agreedPolicy = currentPolicyVersion, child: const Text('I agree')),
              ]),
            ),
          ),
        ]),
      ),
    );
  }
}
