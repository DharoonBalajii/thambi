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
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/exam.dart';
import 'exam_widgets.dart';

const maxScreenshots = 3;
const _uuid = Uuid();

class AddScheduleScreen extends ConsumerStatefulWidget {
  const AddScheduleScreen({super.key});
  @override
  ConsumerState<AddScheduleScreen> createState() => _AddScheduleScreenState();
}

class _AddScheduleScreenState extends ConsumerState<AddScheduleScreen> {
  final _shots = <Uint8List>[];
  bool _reading = false;
  String? _error;

  Future<void> _pick() async {
    final left = maxScreenshots - _shots.length;
    if (left <= 0) return;
    // Shrunk on the phone: 1600 px is plenty to read text and keeps 3 under the 3 MB request cap.
    final picked = await ImagePicker().pickMultiImage(maxWidth: 1600, maxHeight: 1600, imageQuality: 80, limit: left);
    if (picked.isEmpty) return;
    final bytes = await Future.wait(picked.take(left).map((f) => f.readAsBytes()));
    setState(() {
      _shots.addAll(bytes);
      _error = null;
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
        system: 'You are Thambi, reading a student\'s exam schedule. Reply with JSON only.',
        content: [
          for (var i = 0; i < _shots.length; i++) ...[
            {'type': 'text', 'text': 'Screenshot ${i + 1} of ${_shots.length}:'},
            {'type': 'image', 'source': {'type': 'base64', 'media_type': _mediaType(_shots[i]), 'data': base64Encode(_shots[i])}},
          ],
          {'type': 'text', 'text': examReadPrompt(now, hint: hint)},
        ],
      );
      exams = examsFromReply(reply, today: now, newId: () => _uuid.v4());
    } on ApiError catch (e) {
      setState(() {
        _reading = false;
        _error = e.message;
      });
      return;
    } catch (_) {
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
    String key(Exam e) => '${e.subject.toLowerCase().replaceAll(RegExp(r'[^a-z0-9]'), '')}|${e.date}';
    final byKey = {for (final e in existing) key(e): e.id};
    for (final exam in exams) {
      final id = byKey[key(exam)] ?? exam.id;
      store.putExam(Exam(id: id, subject: exam.subject, date: exam.date, code: exam.code, start: exam.start, end: exam.end, venue: exam.venue, reminders: exam.reminders));
    }
    HapticFeedback.lightImpact();
    if (!mounted) return;
    await showDialog<void>(context: context, builder: (_) => _SavedDialog(count: exams.length));
    if (!mounted) return;
    final allowed = await app.push.isAllowed;
    if (!mounted) return;
    if (!allowed && app.push.available) {
      final ask = await showDialog<bool>(
        context: context,
        builder: (context) => AlertDialog(
          title: const Text('Get reminders?'),
          content: const Text('Thambi can remind you 7 days, 3 days and the day before each exam, and on the morning of it.'),
          actions: [
            TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Not now')),
            FilledButton(onPressed: () => Navigator.pop(context, true), style: FilledButton.styleFrom(minimumSize: const Size(0, 44)), child: const Text('Turn on')),
          ],
        ),
      );
      if (ask == true) await app.push.askPermission();
    }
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
            Text('Add 1 to 3 screenshots of your exam timetable. If it is long, take a few that overlap a little.', style: context.text.bodyMedium),
            const SizedBox(height: Space.xl),
            SizedBox(
              height: 220,
              child: ReorderableListView(
                scrollDirection: Axis.horizontal,
                buildDefaultDragHandles: !_reading,
                onReorderItem: (from, to) => setState(() => _shots.insert(to, _shots.removeAt(from))),
                footer: _shots.length < maxScreenshots
                    ? _AddTile(onTap: _reading ? null : _pick, first: _shots.isEmpty)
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
                            right: 4,
                            top: 4,
                            child: IconButton.filledTonal(
                              visualDensity: VisualDensity.compact,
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
            const Spacer(),
            if (_reading)
              Padding(
                padding: const EdgeInsets.only(bottom: Space.lg),
                child: Row(mainAxisAlignment: MainAxisAlignment.center, children: [
                  SizedBox(width: 16, height: 16, child: CircularProgressIndicator(strokeWidth: 2, color: c.cool)),
                  const SizedBox(width: Space.md),
                  Text('Reading ${_shots.length == 1 ? 'your screenshot' : 'your ${_shots.length} screenshots'}…', style: context.text.bodyMedium),
                ]),
              ),
            FilledButton(onPressed: _shots.isEmpty || _reading ? null : () => _read(), child: const Text('Read schedule')),
          ]),
        ),
      ),
    );
  }
}

String _mediaType(Uint8List bytes) {
  if (bytes.length > 3 && bytes[0] == 0x89 && bytes[1] == 0x50) return 'image/png';
  if (bytes.length > 3 && bytes[0] == 0x52 && bytes[1] == 0x49) return 'image/webp';
  return 'image/jpeg';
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
    if (result == null) return;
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
    if (result?.exam != null) setState(() => _exams.add(result!.exam!));
  }

  Future<void> _readAgain() async {
    final hint = TextEditingController();
    final go = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Read again'),
        content: TextField(controller: hint, autofocus: true, maxLength: 200, decoration: const InputDecoration(hintText: 'Anything to know? e.g. the year is 2027 (optional)')),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Cancel')),
          FilledButton(onPressed: () => Navigator.pop(context, true), style: FilledButton.styleFrom(minimumSize: const Size(0, 44)), child: const Text('Read again')),
        ],
      ),
    );
    final text = hint.text;
    hint.dispose();
    if (go == true && mounted) Navigator.of(context).pop(_SheetOutcome.readAgain(text.trim()));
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
      minChildSize: 0.5,
      builder: (context, scroll) => Column(children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.md),
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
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
          ]),
        ),
        Expanded(
          child: ListView(
            controller: scroll,
            padding: const EdgeInsets.symmetric(horizontal: Space.xl),
            children: [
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

class _SavedDialog extends StatefulWidget {
  const _SavedDialog({required this.count});
  final int count;

  @override
  State<_SavedDialog> createState() => _SavedDialogState();
}

class _SavedDialogState extends State<_SavedDialog> {
  // Closes itself once; started here, not in build, so a redraw doesn't start another.
  late final Timer _close = Timer(const Duration(milliseconds: 1100), () {
    if (mounted) Navigator.of(context).maybePop();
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
