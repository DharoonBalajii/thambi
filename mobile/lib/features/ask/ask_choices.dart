// The language and the length of an answer: a quiet line above the question field, and the sheet it
// opens. The settings show the same sheet. Words in the question itself ("for 5 marks") win.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/app_controller.dart';
import '../../core/phone_settings.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/answer_format.dart';
import '../../rules/answer_language.dart';

/// "Tamil, 5 marks"
String answerChoiceText(PhoneSettings settings) {
  final format = AnswerFormat.fromSaved(settings.answerFormat);
  return '${AnswerLanguage.fromSaved(settings.answerLanguage).shortTitle}, ${format == AnswerFormat.normal ? 'normal length' : format.shortTitle}';
}

Future<void> showAnswerChoices(BuildContext context) => showModalBottomSheet<void>(
      context: context,
      useSafeArea: true,
      isScrollControlled: true,
      // The page stays visible above it: that is where a tap closes the sheet.
      constraints: BoxConstraints(maxHeight: MediaQuery.sizeOf(context).height * 0.85),
      builder: (_) => const _AnswerChoices(),
    );

class _AnswerChoices extends ConsumerWidget {
  const _AnswerChoices();

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final settings = ref.watch(settingsProvider);
    final language = AnswerLanguage.fromSaved(settings.answerLanguage), format = AnswerFormat.fromSaved(settings.answerFormat);
    return SingleChildScrollView(
      padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl),
      child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('How Thambi answers', style: context.text.titleLarge),
        const SizedBox(height: Space.xs),
        Text('Words in your question win, such as "for 5 marks".', style: context.text.bodyMedium),
        const SectionLabel('Length'),
        Group(children: [
          for (final choice in AnswerFormat.values)
            _Choice(title: choice.title, text: choice.about, isChosen: choice == format, onTap: () => settings.answerFormat = choice.saved),
        ]),
        const SectionLabel('Language'),
        Group(children: [
          for (final choice in AnswerLanguage.values)
            _Choice(title: choice.title, isChosen: choice == language, onTap: () => settings.answerLanguage = choice.name),
        ]),
      ]),
    );
  }
}

class _Choice extends StatelessWidget {
  const _Choice({required this.title, this.text, required this.isChosen, required this.onTap});
  final String title;
  final String? text;
  final bool isChosen;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = context.colors, text = this.text;
    return ListTile(
      title: Text(title),
      subtitle: text == null ? null : Text(text, style: context.text.bodyMedium),
      selected: isChosen,
      selectedColor: c.accentText,
      trailing: isChosen ? Icon(Icons.check, color: c.accentText) : null,
      onTap: onTap,
    );
  }
}
