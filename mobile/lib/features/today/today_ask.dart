// The quick ways to ask on the Today page: type, photograph or talk. With nothing in the app yet,
// a sample to try Thambi with.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/phone_parts.dart';
import '../../design/tokens.dart';
import '../ask/ask_conversation.dart';
import '../welcome/sample.dart';

/// How this phone hears. It does not change while the app is open.
final hearingProvider = FutureProvider<Hearing>((ref) => PhoneVoice.instance.hearing());

class TodayAsk extends ConsumerWidget {
  const TodayAsk({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final c = context.colors;
    final hearing = ref.watch(hearingProvider).value;
    void ask(AskStart start) {
      ref.read(askConversationsProvider).start.value = start;
      context.go('/ask');
    }

    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      const SampleOffer(),
      const SizedBox(height: Space.lg),
      Material(
        color: c.surface1,
        borderRadius: BorderRadius.circular(Radii.lg),
        clipBehavior: Clip.antiAlias,
        child: Row(children: [
          Expanded(
            child: InkWell(
              onTap: () => ask(AskStart.write),
              child: Container(
                constraints: const BoxConstraints(minHeight: 56),
                alignment: Alignment.centerLeft,
                padding: const EdgeInsets.symmetric(horizontal: Space.lg, vertical: Space.md),
                child: Text('Ask Thambi', style: context.text.bodyLarge?.copyWith(color: c.textSecondary)),
              ),
            ),
          ),
          IconButton(icon: const Icon(Icons.photo_camera_outlined), color: c.textSecondary, tooltip: 'Ask with a picture', onPressed: () => ask(AskStart.camera)),
          if (hearing != null && hearing != Hearing.none)
            IconButton(icon: const Icon(Icons.mic_none), color: c.textSecondary, tooltip: 'Ask out loud', onPressed: () => ask(AskStart.microphone)),
          const SizedBox(width: Space.xs),
        ]),
      ),
    ]);
  }
}
