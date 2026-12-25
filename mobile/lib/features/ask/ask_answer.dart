// One question and its answer on the Ask page, and what the student can do with the answer.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../../design/tokens.dart';
import '../../rules/ask_history.dart' show shortened;
import '../../rules/markdown_blocks.dart';
import '../notes/notes_screen.dart' show BlockView;
import 'ask_conversation.dart';
import 'ask_marks.dart';

/// What the buttons under an answer do.
class AnswerActions {
  const AnswerActions({
    required this.copy,
    required this.listen,
    required this.save,
    required this.openNote,
    required this.report,
    required this.askAgain,
    required this.showMarks,
    required this.openPhoto,
  });
  final ValueChanged<AskEntry> copy, listen, save, openNote, report, askAgain;
  final void Function(AskEntry entry, {required bool shown}) showMarks;
  final void Function(AskEntry entry, int picture) openPhoto;
}

class AskEntryView extends StatefulWidget {
  const AskEntryView({super.key, required this.entry, required this.isLast, required this.isSaved, required this.actions});
  final AskEntry entry;
  final bool isLast;

  /// The note it was saved as is still there.
  final bool isSaved;
  final AnswerActions actions;

  @override
  State<AskEntryView> createState() => _AskEntryViewState();
}

class _AskEntryViewState extends State<AskEntryView> {
  String _parsed = '';
  List<Block> _blocks = const [];

  @override
  Widget build(BuildContext context) {
    final entry = widget.entry, c = context.colors;
    if (_parsed != entry.answer) {
      _parsed = entry.answer;
      _blocks = parseBlocks(entry.answer);
    }
    final isWriting = entry.state == AnswerState.writing;
    return Padding(
      padding: const EdgeInsets.only(bottom: Space.xl),
      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        SelectionArea(
          child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            _Question(entry),
            const SizedBox(height: Space.lg),
            for (final block in _blocks) BlockView(block),
          ]),
        ),
        // Under the words, where the page is while they are written, and where a photo that arrives
        // with its first mark pushes nothing away that is being read.
        for (var i = 0; i < entry.seen.length; i++)
          if (entry.marksOn(i).isNotEmpty) MarkedPhoto(key: ValueKey(i), entry: entry, picture: i, actions: widget.actions),
        if (isWriting)
          Semantics(
            liveRegion: true,
            child: Text(_blocks.isEmpty ? 'Thinking…' : 'Writing…', style: context.text.bodyMedium?.copyWith(color: c.cool)),
          )
        else ...[
          if (entry.problem != null)
            Padding(
              padding: const EdgeInsets.only(top: Space.xs),
              child: Semantics(liveRegion: true, child: Text(entry.problem!, style: context.text.bodyMedium)),
            ),
          _actions(entry),
        ],
      ]),
    );
  }

  Widget _actions(AskEntry entry) {
    final actions = widget.actions, c = context.colors;
    return Wrap(crossAxisAlignment: WrapCrossAlignment.center, children: [
      IconButton(icon: const Icon(Icons.copy_outlined), color: c.textSecondary, tooltip: 'Copy', onPressed: () => actions.copy(entry)),
      IconButton(icon: const Icon(Icons.volume_up_outlined), color: c.textSecondary, tooltip: 'Listen', onPressed: () => actions.listen(entry)),
      if (widget.isSaved)
        TextButton(onPressed: () => actions.openNote(entry), child: const Text('Open the note'))
      else
        IconButton(icon: const Icon(Icons.note_add_outlined), color: c.textSecondary, tooltip: 'Save as a note', onPressed: () => actions.save(entry)),
      PopupMenuButton<ValueChanged<AskEntry>>(
        icon: Icon(Icons.more_vert, color: c.textSecondary),
        tooltip: 'More',
        onSelected: (action) => action(entry),
        itemBuilder: (_) => [
          if (widget.isLast) PopupMenuItem(value: actions.askAgain, child: const Text('Ask again')),
          PopupMenuItem(value: actions.report, enabled: !entry.isReported, child: Text(entry.isReported ? 'Reported' : 'Report this answer')),
        ],
      ),
      if (widget.isLast && entry.state == AnswerState.failed) TextButton(onPressed: () => actions.askAgain(entry), child: const Text('Try again')),
    ]);
  }
}

/// The student's words, in the student's colour.
class _Question extends StatelessWidget {
  const _Question(this.entry);
  final AskEntry entry;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Align(
      alignment: Alignment.centerRight,
      child: Container(
        margin: const EdgeInsets.only(left: Space.xxl),
        padding: const EdgeInsets.symmetric(horizontal: Space.lg, vertical: Space.md),
        decoration: BoxDecoration(color: c.accentSubtle, borderRadius: BorderRadius.circular(Radii.lg)),
        child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
          if (entry.pictures.isNotEmpty)
            Padding(
              padding: const EdgeInsets.only(bottom: Space.sm),
              child: Wrap(spacing: Space.sm, runSpacing: Space.sm, children: [for (final picture in entry.pictures) AskThumb(picture)]),
            ),
          if (entry.shared.isNotEmpty)
            Padding(
              padding: const EdgeInsets.only(bottom: Space.xs),
              child: Text(shortened(entry.shared.replaceAll(RegExp(r'\s+'), ' '), 160), maxLines: 3, overflow: TextOverflow.ellipsis, style: context.text.bodyMedium),
            ),
          Text(entry.question, style: context.text.bodyLarge),
        ]),
      ),
    );
  }
}

/// A picture of a question, small.
class AskThumb extends StatelessWidget {
  const AskThumb(this.jpeg, {super.key, this.size = 72, this.label = 'Picture in the question'});
  final Uint8List jpeg;
  final double size;
  final String label;

  @override
  Widget build(BuildContext context) => ClipRRect(
        borderRadius: BorderRadius.circular(Radii.sm),
        child: Image.memory(
          jpeg,
          width: size,
          height: size,
          cacheWidth: (size * MediaQuery.devicePixelRatioOf(context)).round(),
          fit: BoxFit.cover,
          gaplessPlayback: true,
          semanticLabel: label,
          errorBuilder: (context, _, _) => SizedBox(width: size, height: size, child: ColoredBox(color: context.colors.surface3, child: const Icon(Icons.image_outlined))),
        ),
      );
}
