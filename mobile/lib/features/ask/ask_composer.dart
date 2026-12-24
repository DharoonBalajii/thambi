// The bottom of the Ask page: what goes with the question, the field that grows to five lines, the
// camera, the microphone, and send or stop.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:image_picker/image_picker.dart' show ImageSource;

import '../../core/phone_settings.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/ask_allowance.dart';
import '../../rules/ask_prompt.dart' show maxQuestionCharacters;
import 'ask_choices.dart';
import 'ask_conversation.dart';
import 'ask_microphone.dart';
import 'ask_shared.dart' show AttachedPictures;

class AskComposer extends StatelessWidget {
  const AskComposer({
    super.key,
    required this.talk,
    required this.microphone,
    required this.focus,
    required this.settings,
    required this.hint,
    required this.isPicking,
    required this.onPicture,
    required this.onListen,
    this.notice,
    this.onGallery,
  });
  final AskConversation talk;
  final AskMicrophone microphone;
  final FocusNode focus;
  final PhoneSettings settings;
  final String hint;

  /// A picture is on its way from the camera or the gallery.
  final bool isPicking;
  final VoidCallback onPicture;
  final VoidCallback onListen;

  /// Why a picture or the microphone did not work.
  final String? notice;

  /// Offers the gallery next to [notice], when the camera is not allowed.
  final VoidCallback? onGallery;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.fromLTRB(Space.md, Space.xs, Space.md, Space.sm),
        child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          // Scrolls by itself when large letters and the keyboard leave little room.
          Flexible(child: SingleChildScrollView(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: _above(context)))),
          Flexible(child: _row(context)),
        ]),
      );

  List<Widget> _above(BuildContext context) {
    final c = context.colors, small = context.text.bodyMedium;
    final notice = this.notice ?? microphone.problem, onGallery = this.onGallery, problem = talk.problem;
    final left = talk.questionsLeft;
    final listening = switch (microphone.state) {
      MicrophoneState.off => null,
      MicrophoneState.opening => 'Opening the microphone…',
      MicrophoneState.listening => 'Listening. Let go or tap the button to stop.',
      MicrophoneState.closing => 'Writing down the last words…',
    };
    Widget line(Widget child) => Padding(padding: const EdgeInsets.fromLTRB(Space.sm, 0, Space.sm, Space.sm), child: child);
    return [
      if (problem != null)
        line(Semantics(
          liveRegion: true,
          child: Wrap(crossAxisAlignment: WrapCrossAlignment.center, spacing: Space.sm, children: [
            Text(problem, style: small?.copyWith(color: c.danger)),
            if (talk.canSend) TextButton(onPressed: talk.send, child: const Text('Try again')),
          ]),
        )),
      if (notice != null)
        line(Semantics(
          liveRegion: true,
          child: Wrap(crossAxisAlignment: WrapCrossAlignment.center, spacing: Space.sm, children: [
            Text(notice, style: small),
            if (onGallery != null) TextButton(onPressed: onGallery, child: const Text('Open the gallery')),
          ]),
        )),
      if (listening != null) line(Semantics(liveRegion: true, child: Text(listening, style: small?.copyWith(color: c.accentText)))),
      if (isPicking) line(Text('Getting the picture ready…', style: small)),
      if (talk.pictures.isNotEmpty) line(AttachedPictures(pictures: talk.pictures, onChanged: talk.setPictures)),
      if (talk.shared.isNotEmpty)
        line(Row(children: [
          Icon(Icons.notes, size: 20, color: c.textSecondary),
          const SizedBox(width: Space.sm),
          Expanded(child: Text(talk.shared.replaceAll(RegExp(r'\s+'), ' '), maxLines: 1, overflow: TextOverflow.ellipsis, style: small)),
          IconButton(icon: const Icon(Icons.close), tooltip: 'Remove the text', onPressed: () => talk.setShared('')),
        ])),
      Wrap(alignment: WrapAlignment.spaceBetween, crossAxisAlignment: WrapCrossAlignment.center, children: [
        Tooltip(
          message: 'Change the language and length',
          child: TextButton.icon(
            style: TextButton.styleFrom(minimumSize: const Size(48, 48), foregroundColor: c.textSecondary, textStyle: small, padding: const EdgeInsets.symmetric(horizontal: Space.sm)),
            onPressed: () => showAnswerChoices(context),
            icon: const Icon(Icons.tune, size: 18),
            label: Text(answerChoiceText(settings)),
          ),
        ),
        if (left != null)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: Space.sm, vertical: Space.xs),
            child: Text(questionsLeftText(left, now: DateTime.now()), style: small?.copyWith(color: left <= fewQuestions ? c.accentText : c.textTertiary)),
          ),
      ]),
    ];
  }

  Widget _row(BuildContext context) {
    final isListening = microphone.isOn;
    return Row(crossAxisAlignment: CrossAxisAlignment.end, children: [
      IconButton(
        icon: const Icon(Icons.photo_camera_outlined),
        tooltip: 'Add a picture',
        onPressed: isListening || isPicking ? null : onPicture,
      ),
      Expanded(
        child: TextField(
          controller: talk.field,
          focusNode: focus,
          readOnly: isListening,
          minLines: 1,
          maxLines: 5,
          maxLength: maxQuestionCharacters,
          keyboardType: TextInputType.multiline,
          textCapitalization: TextCapitalization.sentences,
          decoration: InputDecoration(hintText: hint, counterText: ''),
        ),
      ),
      if (microphone.canHear) MicrophoneButton(microphone: microphone, onStart: onListen),
      if (talk.isAnswering)
        IconButton.filled(icon: const Icon(Icons.stop_rounded), tooltip: 'Stop', onPressed: talk.stop)
      else
        IconButton.filled(
          icon: const Icon(Icons.arrow_upward),
          tooltip: 'Send',
          onPressed: talk.canSend && !isListening && !isPicking
              ? () {
                  HapticFeedback.selectionClick();
                  focus.unfocus();
                  talk.send();
                }
              : null,
        ),
    ]);
  }
}

/// Camera or gallery. [explain]: the first time, what happens to the picture.
Future<ImageSource?> askWhichPicture(BuildContext context, {required bool explain}) => showModalBottomSheet<ImageSource>(
      context: context,
      useSafeArea: true,
      isScrollControlled: true,
      builder: (context) => SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl),
        child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          if (explain)
            Padding(
              padding: const EdgeInsets.only(bottom: Space.lg),
              child: Text('The picture is made smaller, its place is removed, and it is sent to Thambi Cloud to be answered. It is not kept.', style: context.text.bodyMedium),
            ),
          Group(children: [
            ListTile(leading: const Icon(Icons.photo_camera_outlined), title: const Text('Camera'), onTap: () => Navigator.of(context).pop(ImageSource.camera)),
            ListTile(leading: const Icon(Icons.photo_library_outlined), title: const Text('Gallery'), onTap: () => Navigator.of(context).pop(ImageSource.gallery)),
          ]),
        ]),
      ),
    );
