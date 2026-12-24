// Answers: their language, their length in marks, and asking out loud.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/app_controller.dart';
import '../../core/phone_parts.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/answer_format.dart';
import '../../rules/answer_language.dart';
import '../ask/ask_choices.dart';
import '../today/today_ask.dart' show hearingProvider;

class AnswersSection extends ConsumerWidget {
  const AnswersSection({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final settings = ref.watch(settingsProvider), hearing = ref.watch(hearingProvider).value;
    final small = context.text.bodyMedium;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      const SectionLabel('Answers'),
      Group(children: [
        ListTile(
          leading: const Icon(Icons.translate),
          title: const Text('Language'),
          subtitle: Text(AnswerLanguage.fromSaved(settings.answerLanguage).title, style: small),
          onTap: () => showAnswerChoices(context),
        ),
        ListTile(
          leading: const Icon(Icons.short_text),
          title: const Text('Length'),
          subtitle: Text(AnswerFormat.fromSaved(settings.answerFormat).title, style: small),
          onTap: () => showAnswerChoices(context),
        ),
        if (hearing != null) ...[
          ListTile(
            leading: const Icon(Icons.mic_none),
            title: const Text('Asking out loud'),
            subtitle: Text(
              switch (hearing) {
                Hearing.onPhone => 'This phone turns speech into text by itself. No sound leaves it.',
                Hearing.throughService => 'This phone turns speech into text through its own speech service. Your voice goes to that service, not to Thambi.',
                Hearing.none => 'This phone cannot turn speech into text.',
              },
              style: small,
            ),
          ),
          if (hearing == Hearing.throughService)
            SwitchListTile(
              title: const Text('Use the speech service'),
              value: settings.speechServiceAllowed,
              onChanged: (on) => settings.speechServiceAllowed = on,
            ),
          if (hearing != Hearing.none)
            SwitchListTile(
              title: const Text('Send when I let go'),
              subtitle: Text('Off: the words wait in the field until you press send.', style: small),
              value: settings.sendOnRelease,
              onChanged: (on) => settings.sendOnRelease = on,
            ),
        ],
      ]),
    ]);
  }
}
