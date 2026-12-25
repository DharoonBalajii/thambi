// "Write for me": the student gives a topic; Thambi plans an outline, then writes it section by
// section, word by word as the answer streams in. Stop any time and keep what is written.
import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:uuid/uuid.dart';

import '../../core/api.dart';
import '../../core/app_controller.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/exam.dart';
import '../../rules/markdown_blocks.dart';
import '../../rules/writer.dart';
import '../notes/notes_screen.dart';

enum _Phase { compose, planning, writing, done }

class WriterScreen extends ConsumerStatefulWidget {
  const WriterScreen({super.key});
  @override
  ConsumerState<WriterScreen> createState() => _WriterScreenState();
}

class _WriterScreenState extends ConsumerState<WriterScreen> {
  final _topic = TextEditingController();
  final _scroll = ScrollController();
  DocLength _length = DocLength.medium;
  String? _subject;
  _Phase _phase = _Phase.compose;
  Outline? _outline;
  int _section = 0;
  String _shown = '';          // text on screen
  String _pending = '';        // arrived, not yet shown (released a few words at a time)
  bool _streamDone = false;
  bool _stopped = false;
  String? _error;
  StreamSubscription<String>? _subscription;
  Timer? _pacer;

  /// Counts the presses of Write and Stop. A plan that arrives after another press is not used.
  int _run = 0;

  @override
  void dispose() {
    // A connection that breaks after this is of no interest to anyone.
    _subscription?.cancel().ignore();
    _pacer?.cancel();
    _topic.dispose();
    _scroll.dispose();
    super.dispose();
  }

  Future<void> _start() async {
    final api = ref.read(appProvider).api;
    final topic = cleanText(_topic.text, 300);
    if (api == null || topic.isEmpty) return;
    FocusScope.of(context).unfocus();
    final run = ++_run;
    setState(() {
      _phase = _Phase.planning;
      _outline = null;
      _error = null;
      _shown = '';
      _pending = '';
      _stopped = false;
      _section = 0;
    });
    final Outline outline;
    try {
      final reply = await api.ask(system: writerSystem, content: [{'type': 'text', 'text': outlinePrompt(topic, _length, subject: _subject)}], maxTokens: 300, kind: 'writer');
      outline = parseOutline(reply, topic, max: _length.sections);
    } on ApiError catch (e) {
      if (run == _run) _fail(e.message);
      return;
    } catch (_) {
      if (run == _run) _fail('Could not reach Thambi Cloud. Check your connection.');
      return;
    }
    if (!mounted || run != _run) return;
    _outline = outline;
    _shown = '# ${outline.title}\n\n';
    setState(() => _phase = _Phase.writing);
    _startPacer();
    _writeSection(api);
  }

  void _writeSection(ThambiApi api) {
    final outline = _outline!;
    _streamDone = false;
    final prompt = sectionPrompt(outline, _section, _length, previousTail: tailOf(_shown + _pending));
    if (!(_shown + _pending).endsWith('\n\n')) _pending += '\n\n';
    _subscription = api.stream(system: writerSystem, turns: [Turn.student(prompt)], maxTokens: _length.maxTokens, kind: 'writer').listen(
      (piece) => _pending += piece,
      onError: (Object e) => _fail(e is ApiError ? e.message : (e is StreamError ? e.message : 'The answer stopped. What was written is kept.')),
      onDone: () {
        _streamDone = true;
        if (_stopped || !mounted) return;
        if (_section + 1 < outline.sections.length) {
          _section += 1;
          _writeSection(api);
        }
      },
      cancelOnError: true,
    );
  }

  /// Releases arrived text a few words at a time, so it reads as being written. With "Remove
  /// animations" on, everything shows at once.
  void _startPacer() {
    _pacer?.cancel();
    _pacer = Timer.periodic(const Duration(milliseconds: 40), (_) {
      if (!mounted) return;
      if (_pending.isNotEmpty) {
        final reduce = context.reduceMotion;
        final (words, rest) = splitWords(_pending);
        // Catch up faster when far behind, so it never lags the AI by more than a moment.
        final take = reduce ? words.length : (words.length > 40 ? 6 : (words.length > 12 ? 3 : 1));
        final allDone = _streamDone && _section + 1 >= (_outline?.sections.length ?? 0);
        if (words.isEmpty && allDone) {
          _shown += _pending;
          _pending = '';
        } else {
          _shown += words.take(take).join();
          _pending = words.skip(take).join() + rest;
        }
        setState(() {});
        _follow();
      } else if (_streamDone && (_stopped || _section + 1 >= (_outline?.sections.length ?? 0)) && _phase == _Phase.writing) {
        _pacer?.cancel();
        HapticFeedback.lightImpact();
        setState(() => _phase = _Phase.done);
      }
    });
  }

  void _follow() {
    if (!_scroll.hasClients) return;
    final position = _scroll.position;
    // Only follow when the student hasn't scrolled up to read.
    if (position.maxScrollExtent - position.pixels < 160) _scroll.jumpTo(position.maxScrollExtent);
  }

  void _stop() {
    _run++;
    _stopped = true;
    _subscription?.cancel().ignore();
    _pacer?.cancel();
    _streamDone = true;
    setState(() {
      _shown += _pending;
      _pending = '';
      _phase = _phase == _Phase.planning ? _Phase.compose : _Phase.done;
    });
  }

  void _fail(String message) {
    if (!mounted) return;
    _subscription?.cancel().ignore();
    _pacer?.cancel();
    _streamDone = true;
    _stopped = true;
    setState(() {
      _error = message;
      _shown += _pending;
      _pending = '';
      _phase = _shown.trim().isEmpty || _outline == null ? _Phase.compose : _Phase.done;
    });
  }

  void _save() {
    final markdown = _shown.trim();
    if (markdown.isEmpty) return;
    final id = const Uuid().v4();
    ref.read(storeProvider).put('document', id, markdown);
    HapticFeedback.lightImpact();
    context.pushReplacement('/notes/$id');
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: Text(_phase == _Phase.compose ? 'Write for me' : (_outline?.title ?? 'Planning…'), maxLines: 1, overflow: TextOverflow.ellipsis),
      ),
      body: SafeArea(child: _phase == _Phase.compose ? _compose(context) : _writing(context)),
    );
  }

  Widget _compose(BuildContext context) {
    final c = context.colors;
    final subjects = {for (final e in ref.watch(storeProvider).exams()) if (daysUntil(e.date!, DateTime.now()) >= 0) e.subject}.take(8).toList();
    return ListView(padding: const EdgeInsets.fromLTRB(Space.xl, Space.sm, Space.xl, Space.xl), children: [
      Text('Give Thambi a topic. It plans the notes, then writes them for you.', style: context.text.bodyMedium),
      const SizedBox(height: Space.lg),
      TextField(
        controller: _topic,
        autofocus: true,
        minLines: 2,
        maxLines: 4,
        maxLength: 300,
        textCapitalization: TextCapitalization.sentences,
        decoration: const InputDecoration(hintText: 'e.g. Photosynthesis: light and dark reactions'),
        onChanged: (_) => setState(() {}),
      ),
      const SectionLabel('Length'),
      SegmentedButton<DocLength>(
        segments: [for (final l in DocLength.values) ButtonSegment(value: l, label: Text(l.label))],
        selected: {_length},
        showSelectedIcon: false,
        style: SegmentedButton.styleFrom(selectedBackgroundColor: c.accentSubtle, selectedForegroundColor: c.accentText),
        onSelectionChanged: (s) => setState(() => _length = s.first),
      ),
      Padding(
        padding: const EdgeInsets.only(top: Space.sm, left: Space.xs),
        child: Text('${_length.sections} sections, about ${_length.sections * _length.wordsPerSection} words', style: context.text.labelMedium),
      ),
      if (subjects.isNotEmpty) ...[
        const SectionLabel('For a subject (optional)'),
        Wrap(spacing: Space.sm, runSpacing: Space.sm, children: [
          for (final s in subjects)
            ChoiceChip(
              label: Text(s),
              selected: _subject == s,
              selectedColor: c.accentSubtle,
              onSelected: (on) => setState(() => _subject = on ? s : null),
            ),
        ]),
      ],
      if (_error != null) Padding(padding: const EdgeInsets.only(top: Space.lg), child: Text(_error!, style: TextStyle(color: c.danger))),
      const SizedBox(height: Space.xxl),
      FilledButton.icon(onPressed: cleanText(_topic.text, 300).isEmpty ? null : _start, icon: const Icon(Icons.auto_awesome_outlined), label: const Text('Write')),
    ]);
  }

  Widget _writing(BuildContext context) {
    final c = context.colors;
    final blocks = parseBlocks(_shown);
    final writing = _phase == _Phase.writing || _phase == _Phase.planning;
    final total = _outline?.sections.length ?? 0;
    return Column(children: [
      if (writing)
        LinearProgressIndicator(
          value: _phase == _Phase.planning || total == 0 ? null : (_section + (_streamDone ? 1 : 0.5)) / total,
          minHeight: 2,
          color: c.cool,
          backgroundColor: c.coolSubtle,
        ),
      Expanded(
        child: _phase == _Phase.planning
            ? Center(child: Text('Planning the notes…', style: context.text.bodyMedium?.copyWith(color: c.cool)))
            : ListView(
                controller: _scroll,
                padding: const EdgeInsets.fromLTRB(Space.xl, Space.md, Space.xl, Space.xl),
                children: [
                  for (final b in blocks) BlockView(b),
                  if (writing) Align(alignment: Alignment.centerLeft, child: _Caret(color: c.cool)),
                  if (_error != null) Padding(padding: const EdgeInsets.only(top: Space.md), child: Text(_error!, style: TextStyle(color: c.danger))),
                ],
              ),
      ),
      Padding(
        padding: const EdgeInsets.fromLTRB(Space.xl, Space.sm, Space.xl, Space.md),
        child: writing
            ? OutlinedButton.icon(onPressed: _stop, icon: const Icon(Icons.stop_rounded), label: Text(total == 0 ? 'Stop' : 'Stop · section ${_section + 1} of $total'))
            : Row(children: [
                Expanded(child: OutlinedButton(onPressed: () => setState(() => _phase = _Phase.compose), child: const Text('Discard'))),
                const SizedBox(width: Space.md),
                Expanded(flex: 2, child: FilledButton(onPressed: _shown.trim().isEmpty ? null : _save, child: const Text('Save note'))),
              ]),
      ),
    ]);
  }
}

/// A small bar showing Thambi is still writing. Still (no blinking) with reduce motion.
class _Caret extends StatelessWidget {
  const _Caret({required this.color});
  final Color color;

  @override
  Widget build(BuildContext context) {
    final bar = Container(width: 8, height: 18, decoration: BoxDecoration(color: color, borderRadius: BorderRadius.circular(2)));
    if (context.reduceMotion) return bar;
    return TweenAnimationBuilder<double>(
      tween: Tween(begin: 0.35, end: 1),
      duration: const Duration(milliseconds: 600),
      curve: Curves.easeInOut,
      builder: (_, v, child) => Opacity(opacity: v, child: child),
      child: bar,
    );
  }
}
