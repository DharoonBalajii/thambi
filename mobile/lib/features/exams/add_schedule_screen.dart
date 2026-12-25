// Add an exam schedule: pick 1 to 3 screenshots, Thambi reads them in one AI call, then a sheet
// checks every row with the student before anything is saved. Wrong rows are fixed right there.
import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:image_picker/image_picker.dart';
import 'package:uuid/uuid.dart';

import '../../core/api.dart';
import '../../core/app_controller.dart';
import '../../core/pictures.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/exam.dart';
import 'exam_widgets.dart';

const maxScreenshots = 3;

/// Longest side and size of one screenshot: small letters stay readable, and three of them fit in
/// one request (3 MB with everything around them).
const _shotSide = 1600;
const _shotBytes = 700 * 1024;
const _uuid = Uuid();

class AddScheduleScreen extends ConsumerStatefulWidget {
  const AddScheduleScreen({super.key});
  @override
  ConsumerState<AddScheduleScreen> createState() => _AddScheduleScreenState();
}

class _AddScheduleScreenState extends ConsumerState<AddScheduleScreen> {
  final _shots = <Uint8List>[];
  bool _reading = false;
  bool _preparing = false;
  String? _error;

  Future<void> _pick() async {
    final left = maxScreenshots - _shots.length;
    if (left <= 0) return;
    final ready = <Uint8List>[];
    String? problem;
    try {
      final picked = await ImagePicker().pickMultiImage(limit: left);
      if (picked.isEmpty || !mounted) return;
      setState(() {
        _preparing = true;
        _error = null;
      });
      // All of them are read before the picker's copies are deleted.
      final chosen = [for (final one in picked.take(left)) await one.readAsBytes()];
      unawaited(Pictures.forgetPicked());
      for (final bytes in chosen) {
        final picture = await Pictures.prepare(bytes, longestSide: _shotSide, maxBytes: _shotBytes);
        if (picture != null) ready.add(picture.jpeg);
      }
      if (ready.length < chosen.length) problem = chosen.length == 1 ? 'That picture could not be read. Try a screenshot of it.' : 'Some pictures could not be read. Try screenshots of them.';
    } catch (_) {
      problem = 'The pictures could not be opened. Try again.';
    }
    if (!mounted) return;
    setState(() {
      _preparing = false;
      _shots.addAll(ready);
      _error = problem;
    });
  }

  Future<void> _read({String? hint}) async {
    final api = ref.read(appProvider).api;
    if (api == null || _shots.isEmpty) return;
    setState(() {
      _reading = true;
      _error = null;
    });
    List<Exam> exams;
    try {
      final now = DateTime.now();
      final reply = await api.ask(
        kind: 'timetable',
        system: 'You are Thambi, reading a student\'s exam schedule. Reply with JSON only.',
        content: [
          for (var i = 0; i < _shots.length; i++) ...[
            {'type': 'text', 'text': 'Screenshot ${i + 1} of ${_shots.length}:'},
            {'type': 'image', 'source': {'type': 'base64', 'media_type': 'image/jpeg', 'data': base64Encode(_shots[i])}},
          ],
          {'type': 'text', 'text': examReadPrompt(now, hint: hint)},
        ],
      );
      exams = examsFromReply(reply, today: now, newId: () => _uuid.v4());
    } on ApiError catch (e) {
      if (!mounted) return;
      setState(() {
        _reading = false;
        _error = e.message;
      });
      return;
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _reading = false;
        _error = 'Could not reach Thambi Cloud. Check your connection and try again.';
      });
      return;
    }
    if (!mounted) return;
    setState(() => _reading = false);
    final outcome = await showModalBottomSheet<_SheetOutcome>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      isDismissible: false,
      enableDrag: false,
      builder: (_) => VerifySheet(found: exams),
    );
    if (!mounted || outcome == null) return;
    if (outcome.readAgainHint != null) {
      await _read(hint: outcome.readAgainHint!.isEmpty ? null : outcome.readAgainHint);
    } else if (outcome.saved != null) {
      await _save(outcome.saved!);
    }
  }

  Future<void> _save(List<Exam> exams) async {
    final app = ref.read(appProvider);
    final store = app.store;
    // An exam already saved (same subject and day) is updated, not added twice.
    final existing = store.exams();
    for (final exam in exams) {
      // What the timetable does not show, such as the syllabus and the reminders, is kept.
      store.putExam(existing.where((e) => isSameExam(e, exam)).firstOrNull?.updatedFrom(exam) ?? exam);
    }
    HapticFeedback.lightImpact();
    if (!mounted) return;
    await showDialog<void>(context: context, builder: (_) => _SavedDialog(count: exams.length));
    if (!mounted) return;
    await offerReminders(context, app);
    if (mounted) context.go('/exams');
  }

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Scaffold(
      appBar: AppBar(title: const Text('Add exam schedule')),
      body: SafeArea(
        child: Padding(
          padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl),
          child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            // Scrolls when the phone is held sideways or the text is large. The button stays in reach.
            Expanded(
              child: SingleChildScrollView(
                child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                  Text('Add 1 to 3 screenshots of your exam timetable. If it is long, take a few that overlap a little.', style: context.text.bodyMedium),
                  const SizedBox(height: Space.xl),
                  SizedBox(
                    height: 220,
                    child: ReorderableListView(
                      scrollDirection: Axis.horizontal,
                      buildDefaultDragHandles: !_reading,
                      onReorderItem: (from, to) => setState(() => _shots.insert(to, _shots.removeAt(from))),
                      footer: _shots.length < maxScreenshots
                          ? _AddTile(onTap: _reading || _preparing ? null : _pick, first: _shots.isEmpty)
                          : null,
                      children: [
                        for (var i = 0; i < _shots.length; i++)
                          Padding(
                            key: ObjectKey(_shots[i]),
                            padding: const EdgeInsets.only(right: Space.md),
                            child: Stack(children: [
                              ClipRRect(
                                borderRadius: BorderRadius.circular(Radii.md),
                                child: Image.memory(_shots[i], width: 130, height: 220, fit: BoxFit.cover, cacheWidth: 390),
                              ),
                              Positioned(
                                left: Space.sm,
                                top: Space.sm,
                                child: Container(
                                  padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
                                  decoration: BoxDecoration(color: Colors.black54, borderRadius: BorderRadius.circular(Radii.sm)),
                                  child: Text('${i + 1}', style: const TextStyle(fontFamily: monoFamily, color: Colors.white, fontSize: 12)),
                                ),
                              ),
                              if (!_reading)
                                Positioned(
                                  right: 0,
                                  top: 0,
                                  child: IconButton.filledTonal(
                                    icon: const Icon(Icons.close, size: 16),
                                    tooltip: 'Remove',
                                    onPressed: () => setState(() => _shots.removeAt(i)),
                                  ),
                                ),
                            ]),
                          ),
                      ],
                    ),
                  ),
                  const SizedBox(height: Space.md),
                  Text('${_shots.length} of $maxScreenshots · hold and drag to reorder', style: context.text.labelMedium),
                  if (_error != null)
                    Padding(padding: const EdgeInsets.only(top: Space.lg), child: Text(_error!, style: TextStyle(color: c.danger))),
                ]),
              ),
            ),
            if (_reading || _preparing)
              Padding(
                padding: const EdgeInsets.symmetric(vertical: Space.lg),
                child: Row(mainAxisAlignment: MainAxisAlignment.center, children: [
                  SizedBox(width: 16, height: 16, child: CircularProgressIndicator(strokeWidth: 2, color: c.cool)),
                  const SizedBox(width: Space.md),
                  Flexible(child: Text(_preparing ? 'Making the pictures smaller…' : 'Reading ${_shots.length == 1 ? 'your screenshot' : 'your ${_shots.length} screenshots'}…', style: context.text.bodyMedium)),
                ]),
              ),
            FilledButton(onPressed: _shots.isEmpty || _reading || _preparing ? null : () => _read(), child: const Text('Read schedule')),
          ]),
        ),
      ),
    );
  }
}

class _AddTile extends StatelessWidget {
  const _AddTile({required this.onTap, required this.first});
  final VoidCallback? onTap;
  final bool first;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(Radii.md),
      child: Container(
        width: first ? 200 : 130,
        height: 220,
        decoration: BoxDecoration(color: c.surface1, borderRadius: BorderRadius.circular(Radii.md), border: Border.all(color: c.border)),
        child: Column(mainAxisAlignment: MainAxisAlignment.center, children: [
          Icon(Icons.add_photo_alternate_outlined, color: c.textSecondary, size: 28),
          const SizedBox(height: Space.sm),
          Text(first ? 'Choose screenshots' : 'Add another', style: context.text.bodyMedium),
        ]),
      ),
    );
  }
}

class _SheetOutcome {
  const _SheetOutcome.saved(List<Exam> this.saved) : readAgainHint = null;
  const _SheetOutcome.readAgain(String this.readAgainHint) : saved = null;
  final List<Exam>? saved;
  final String? readAgainHint;
}

/// "I found 6 exams. Is this right?" Flagged rows first and highlighted. Tap a row to fix it,
/// swipe it away to drop it, add one that was missed, then save or read again.
class VerifySheet extends StatefulWidget {
  const VerifySheet({super.key, required this.found});
  final List<Exam> found;
  @override
  State<VerifySheet> createState() => _VerifySheetState();
}

class _VerifySheetState extends State<VerifySheet> {
  late final List<Exam> _exams = [...widget.found];

  Future<void> _edit(int index) async {
    final result = await showExamEditor(context, _exams[index], showReminders: false);
    if (result == null || !mounted) return;
    setState(() {
      if (result.deleted) {
        _exams.removeAt(index);
      } else if (result.exam != null) {
        _exams[index] = result.exam!;
      }
    });
  }

  Future<void> _addMissed() async {
    final result = await showExamEditor(context, Exam(id: _uuid.v4(), subject: '', date: null), isNew: true, showReminders: false);
    final exam = result?.exam;
    if (exam != null && mounted) setState(() => _exams.add(exam));
  }

  Future<void> _readAgain() async {
    final hint = await showDialog<String>(context: context, builder: (_) => const _HintDialog());
    if (hint != null && mounted) Navigator.of(context).pop(_SheetOutcome.readAgain(hint.trim()));
  }

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final now = DateTime.now();
    final needDate = _exams.where((e) => e.date == null).length;
    final flagged = _exams.where((e) => e.flags.isNotEmpty).length;
    final title = _exams.isEmpty
        ? 'I could not find any exams'
        : 'I found ${_exams.length} ${_exams.length == 1 ? 'exam' : 'exams'}. Is this right?';
    return DraggableScrollableSheet(
      expand: false,
      initialChildSize: 0.9,
      maxChildSize: 0.95,
      // Lower than this the buttons would not fit with large text.
      minChildSize: 0.75,
      builder: (context, scroll) => Column(children: [
        Expanded(
          child: ListView(
            controller: scroll,
            padding: const EdgeInsets.symmetric(horizontal: Space.xl),
            children: [
              Text(title, style: context.text.titleLarge),
              const SizedBox(height: Space.xs),
              Text(
                _exams.isEmpty
                    ? 'Try clearer screenshots, or add the exams yourself.'
                    : flagged == 0
                        ? 'Tap any exam to fix it. Swipe one away to leave it out.'
                        : '$flagged ${flagged == 1 ? 'needs' : 'need'} a look first. Tap to fix, swipe to leave out.',
                style: context.text.bodyMedium,
              ),
              const SizedBox(height: Space.md),
              if (_exams.isNotEmpty)
                Group(children: [
                  for (var i = 0; i < _exams.length; i++)
                    Reveal(
                      key: ValueKey(_exams[i].id),
                      index: i,
                      child: Dismissible(
                        key: ValueKey('d-${_exams[i].id}'),
                        direction: DismissDirection.endToStart,
                        background: Container(
                          color: c.dangerSubtle,
                          alignment: Alignment.centerRight,
                          padding: const EdgeInsets.only(right: Space.xl),
                          child: Text('Leave out', style: TextStyle(color: c.danger, fontWeight: FontWeight.w600)),
                        ),
                        onDismissed: (_) {
                          HapticFeedback.selectionClick();
                          setState(() => _exams.removeAt(i));
                        },
                        child: ExamRow(exam: _exams[i], today: now, showFlags: true, onTap: () => _edit(i)),
                      ),
                    ),
                ]),
              const SizedBox(height: Space.sm),
              TextButton.icon(onPressed: _addMissed, icon: const Icon(Icons.add), label: const Text('Add a missed exam')),
            ],
          ),
        ),
        SafeArea(
          top: false,
          child: Padding(
            padding: const EdgeInsets.fromLTRB(Space.xl, Space.sm, Space.xl, Space.md),
            child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
              if (needDate > 0)
                Padding(
                  padding: const EdgeInsets.only(bottom: Space.sm),
                  child: Text('Add a date to $needDate ${needDate == 1 ? 'exam' : 'exams'} to save.', textAlign: TextAlign.center, style: TextStyle(color: c.accentText, fontSize: 13)),
                ),
              FilledButton(
                onPressed: canSaveAll(_exams) ? () => Navigator.of(context).pop(_SheetOutcome.saved(_exams)) : null,
                child: Text(_exams.isEmpty ? 'Save' : 'Looks right, save ${_exams.length}'),
              ),
              Row(children: [
                Expanded(child: TextButton(onPressed: () => Navigator.of(context).pop(), child: const Text('Cancel'))),
                Expanded(child: TextButton(onPressed: _readAgain, child: const Text('Read again'))),
              ]),
            ]),
          ),
        ),
      ]),
    );
  }
}

/// What the student wants to say before Thambi reads the pictures again. Answers the words.
class _HintDialog extends StatefulWidget {
  const _HintDialog();
  @override
  State<_HintDialog> createState() => _HintDialogState();
}

class _HintDialogState extends State<_HintDialog> {
  final _hint = TextEditingController();

  @override
  void dispose() {
    _hint.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
        scrollable: true,
        title: const Text('Read again'),
        content: TextField(controller: _hint, autofocus: true, maxLength: 200, decoration: const InputDecoration(hintText: 'Anything to know? For example, the year is 2027.')),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context), child: const Text('Cancel')),
          FilledButton(onPressed: () => Navigator.pop(context, _hint.text), style: FilledButton.styleFrom(minimumSize: const Size(0, 48)), child: const Text('Read again')),
        ],
      );
}

class _SavedDialog extends StatefulWidget {
  const _SavedDialog({required this.count});
  final int count;

  @override
  State<_SavedDialog> createState() => _SavedDialogState();
}

class _SavedDialogState extends State<_SavedDialog> {
  // Closes itself once; started here, not in build, so a redraw doesn't start another.
  late final Timer _close = Timer(const Duration(milliseconds: 1100), () {
    // Not when a tap beside it is closing it already: that would close the page under it.
    if (mounted && (ModalRoute.of(context)?.isCurrent ?? false)) Navigator.of(context).pop();
  });

  @override
  void initState() {
    super.initState();
    _close;
  }

  @override
  void dispose() {
    _close.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final count = widget.count;
    return Dialog(
      child: Padding(
        padding: const EdgeInsets.all(Space.xxl),
        child: Column(mainAxisSize: MainAxisSize.min, children: [
          const SuccessTick(),
          const SizedBox(height: Space.lg),
          Text('$count ${count == 1 ? 'exam' : 'exams'} saved', style: context.text.titleMedium),
        ]),
      ),
    );
  }
}
