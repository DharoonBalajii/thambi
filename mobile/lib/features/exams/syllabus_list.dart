// The syllabus of one exam: short lines the student ticks off, typed one by one or pasted as many.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/app_controller.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/exam.dart';

class SyllabusList extends ConsumerStatefulWidget {
  const SyllabusList({super.key, required this.examId, required this.topics});
  final String examId;
  final List<ExamTopic> topics;
  @override
  ConsumerState<SyllabusList> createState() => _SyllabusListState();
}

class _SyllabusListState extends ConsumerState<SyllabusList> {
  final _field = TextEditingController();
  String? _note;

  @override
  void dispose() {
    _field.dispose();
    super.dispose();
  }

  /// Always changes the exam as it is now: a sync may have brought another version meanwhile.
  void _change(List<ExamTopic> Function(List<ExamTopic> topics) edit) {
    final store = ref.read(storeProvider), exam = store.exam(widget.examId);
    if (exam != null) store.putExam(exam.copyWith(topics: edit(exam.topics)));
  }

  void _add() {
    final added = topicsFromText(_field.text);
    if (added.isEmpty) return;
    var left = 0;
    _change((topics) {
      final (all, over) = addTopics(topics, added);
      left = over;
      return all;
    });
    _field.clear();
    setState(() => _note = left == 0 ? null : 'An exam can have $maxTopics topics. $left ${left == 1 ? 'was' : 'were'} left out.');
  }

  /// The list with [by] in place of [topic], or without it. Unchanged when [topic] is gone.
  List<ExamTopic> _replace(List<ExamTopic> topics, ExamTopic topic, ExamTopic? by) {
    final at = topics.indexOf(topic);
    if (at < 0) return topics;
    return [...topics.take(at), ?by, ...topics.skip(at + 1)];
  }

  @override
  Widget build(BuildContext context) {
    final c = context.colors, topics = widget.topics, note = _note;
    final done = topics.where((topic) => topic.done).length;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      SectionLabel(
        'Syllabus',
        trailing: topics.isEmpty ? null : Text('$done of ${topics.length} done', style: context.text.labelMedium?.copyWith(fontFamily: monoFamily)),
      ),
      if (topics.isNotEmpty) ...[
        Group(children: [
          for (final topic in topics)
            // Two controls side by side, so a screen reader finds both.
            Row(children: [
              Expanded(
                child: CheckboxListTile(
                  controlAffinity: ListTileControlAffinity.leading,
                  title: Text(topic.text, style: topic.done ? TextStyle(color: c.textTertiary) : null),
                  value: topic.done,
                  onChanged: (on) => _change((all) => _replace(all, topic, ExamTopic(topic.text, done: on == true))),
                ),
              ),
              IconButton(icon: const Icon(Icons.close, size: 18), tooltip: 'Remove ${topic.text}', onPressed: () => _change((all) => _replace(all, topic, null))),
            ]),
        ]),
        const SizedBox(height: Space.md),
      ],
      TextField(
        controller: _field,
        minLines: 1,
        maxLines: 6,
        textCapitalization: TextCapitalization.sentences,
        decoration: InputDecoration(
          hintText: 'Add a topic, or paste a list',
          suffixIcon: IconButton(icon: const Icon(Icons.add), tooltip: 'Add to the syllabus', onPressed: _add),
        ),
      ),
      if (note != null) Padding(padding: const EdgeInsets.only(top: Space.sm), child: Text(note, style: context.text.bodyMedium)),
    ]);
  }
}
