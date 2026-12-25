// Exam rows, the sheet for fixing or editing one exam, and the offer of reminders after saving.
import 'package:flutter/material.dart';
import 'package:intl/intl.dart';

import '../../core/app_controller.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/exam.dart';

class ExamRow extends StatelessWidget {
  const ExamRow({super.key, required this.exam, required this.today, this.onTap, this.showFlags = false});
  final Exam exam;
  final DateTime today;
  final VoidCallback? onTap;
  final bool showFlags;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final date = exam.day;
    final days = exam.date == null ? null : daysUntil(exam.date!, today);
    final flagged = showFlags && exam.flags.isNotEmpty;
    final countdown = days == null || showFlags
        ? null
        : Text(relativeDays(days), style: TextStyle(fontSize: 13, color: days <= 3 && days >= 0 ? c.accentText : c.textTertiary, fontWeight: days <= 3 ? FontWeight.w600 : FontWeight.w400));
    // Beside large text it would leave no room for the subject: then it goes under it.
    final isLarge = MediaQuery.textScalerOf(context).scale(16) > 21;
    return InkWell(
      onTap: onTap,
      child: Container(
        color: flagged ? c.accentSubtle : null,
        padding: const EdgeInsets.symmetric(horizontal: Space.lg, vertical: Space.md),
        child: Row(children: [
          ConstrainedBox(
            constraints: const BoxConstraints(minWidth: 44),
            child: date == null
                ? Icon(Icons.event_busy_outlined, color: c.accentText)
                : Column(children: [
                    Text('${date.day}', style: TextStyle(fontFamily: monoFamily, fontSize: 20, fontWeight: FontWeight.w600, color: c.textPrimary, height: 1.1)),
                    Text(DateFormat('MMM').format(date), style: TextStyle(fontSize: 12, color: c.textTertiary)),
                  ]),
          ),
          const SizedBox(width: Space.md),
          Expanded(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(exam.subject, maxLines: 1, overflow: TextOverflow.ellipsis, style: context.text.titleMedium?.copyWith(fontSize: 15)),
              const SizedBox(height: 2),
              Text(
                [if (date != null) DateFormat('EEEE').format(date), if (exam.start != null) exam.end == null ? exam.start! : '${exam.start}–${exam.end}', ?exam.venue].join(' · '),
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: context.text.bodyMedium,
              ),
              if (isLarge && countdown != null) countdown,
              if (flagged)
                Padding(
                  padding: const EdgeInsets.only(top: Space.xs),
                  child: Row(children: [
                    Icon(Icons.info_outline, size: 14, color: c.accentText),
                    const SizedBox(width: Space.xs),
                    Flexible(child: Text(exam.flags.map(flagText).join(' '), style: TextStyle(fontSize: 13, color: c.accentText))),
                  ]),
                ),
            ]),
          ),
          if (!isLarge && countdown != null) countdown,
          if (showFlags) Icon(Icons.edit_outlined, size: 18, color: c.textTertiary),
        ]),
      ),
    );
  }
}

/// After exams were saved: offers reminders, unless they are on, were switched off on purpose, or
/// cannot work in this build.
Future<void> offerReminders(BuildContext context, AppController app) async {
  if (!app.push.available || !app.settings.examReminders) return;
  final allowed = await app.push.isAllowed;
  if (allowed || !context.mounted) return;
  final yes = await showDialog<bool>(
    context: context,
    builder: (context) => AlertDialog(
      scrollable: true,
      title: const Text('Get reminders?'),
      content: const Text('Thambi can remind you 7 days, 3 days and the day before each exam, and on the morning of it.'),
      actions: [
        TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Not now')),
        FilledButton(onPressed: () => Navigator.pop(context, true), style: FilledButton.styleFrom(minimumSize: const Size(0, 48)), child: const Text('Turn on')),
      ],
    ),
  );
  if (yes != true) return;
  try {
    await app.turnReminders(on: true);
  } catch (_) {
    // The exams are saved all the same, and the switch in Settings shows how it is.
  }
}

const _reminderLabels = {'d7': '7 days before', 'd3': '3 days before', 'd1': 'Day before', 'day': 'Morning of', 'h1': '1 hour before'};

/// Result of the edit sheet: the edited exam, or null with [deleted] true.
class ExamEditResult {
  const ExamEditResult(this.exam, {this.deleted = false});
  final Exam? exam;
  final bool deleted;
}

Future<ExamEditResult?> showExamEditor(BuildContext context, Exam exam, {bool isNew = false, bool showReminders = true}) {
  return showModalBottomSheet<ExamEditResult>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    builder: (_) => _ExamEditor(exam: exam, isNew: isNew, showReminders: showReminders),
  );
}

class _ExamEditor extends StatefulWidget {
  const _ExamEditor({required this.exam, required this.isNew, required this.showReminders});
  final Exam exam;
  final bool isNew;
  final bool showReminders;
  @override
  State<_ExamEditor> createState() => _ExamEditorState();
}

class _ExamEditorState extends State<_ExamEditor> {
  late final _subject = TextEditingController(text: widget.exam.subject);
  late final _venue = TextEditingController(text: widget.exam.venue ?? '');
  late String? _date = widget.exam.date;
  late String? _start = widget.exam.start;
  late String? _end = widget.exam.end;
  late final Set<String> _reminders = {...(widget.exam.reminders ?? defaultReminders)};

  @override
  void dispose() {
    _subject.dispose();
    _venue.dispose();
    super.dispose();
  }

  bool get _valid => cleanText(_subject.text, 80).isNotEmpty && _date != null;

  Future<void> _pickDate() async {
    final now = DateTime.now(), first = DateTime(now.year - 1), last = DateTime(now.year + 3);
    final date = _date == null ? now : DateTime.parse(_date!);
    final picked = await showDatePicker(
      context: context,
      // A misread year can be far outside what the calendar offers.
      initialDate: date.isBefore(first) ? first : (date.isAfter(last) ? last : date),
      firstDate: first,
      lastDate: last,
    );
    if (picked != null && mounted) setState(() => _date = dateKey(picked));
  }

  Future<void> _pickTime(bool start) async {
    final current = start ? _start : _end;
    final initial = current == null ? const TimeOfDay(hour: 10, minute: 0) : TimeOfDay(hour: int.parse(current.substring(0, 2)), minute: int.parse(current.substring(3)));
    final picked = await showTimePicker(context: context, initialTime: initial);
    if (picked == null || !mounted) return;
    final text = '${picked.hour.toString().padLeft(2, '0')}:${picked.minute.toString().padLeft(2, '0')}';
    setState(() {
      if (start) {
        _start = text;
        if (_end != null && _end!.compareTo(text) <= 0) _end = null;
      } else {
        _end = (_start != null && text.compareTo(_start!) > 0) ? text : _end;
      }
    });
  }

  void _save() {
    final edited = Exam(
      id: widget.exam.id,
      subject: cleanText(_subject.text, 80),
      date: _date,
      code: widget.exam.code,
      start: _start,
      end: _start == null ? null : _end,
      venue: cleanText(_venue.text, 60).isEmpty ? null : cleanText(_venue.text, 60),
      topics: widget.exam.topics,
      others: widget.exam.others,
      reminders: _reminders.length == defaultReminders.length && _reminders.containsAll(defaultReminders) ? null : reminderKinds.where(_reminders.contains).toList(),
      // The student has looked at it: other flags are settled.
      flags: {if (_date != null && daysUntil(_date!, DateTime.now()) < 0) ExamFlag.pastDate},
    );
    Navigator.of(context).pop(ExamEditResult(edited));
  }

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Padding(
      padding: EdgeInsets.only(bottom: MediaQuery.of(context).viewInsets.bottom),
      child: SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl),
        child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          Text(widget.isNew ? 'Add an exam' : 'Edit exam', style: context.text.titleLarge),
          const SizedBox(height: Space.lg),
          TextField(controller: _subject, decoration: const InputDecoration(labelText: 'Subject'), textCapitalization: TextCapitalization.words, onChanged: (_) => setState(() {})),
          const SizedBox(height: Space.md),
          Group(children: [
            _PickerRow(icon: Icons.event_outlined, label: 'Date', value: _date == null ? 'Choose a date' : longDate(_date!), missing: _date == null, onTap: _pickDate),
            _PickerRow(icon: Icons.schedule_outlined, label: 'Starts', value: _start ?? 'Not set', onTap: () => _pickTime(true), onClear: _start == null ? null : () => setState(() => _start = _end = null)),
            if (_start != null) _PickerRow(icon: Icons.schedule_outlined, label: 'Ends', value: _end ?? 'Not set', onTap: () => _pickTime(false), onClear: _end == null ? null : () => setState(() => _end = null)),
          ]),
          const SizedBox(height: Space.md),
          TextField(controller: _venue, decoration: const InputDecoration(labelText: 'Room or venue (optional)')),
          if (widget.showReminders) ...[
            const SectionLabel('Remind me'),
            Wrap(spacing: Space.sm, runSpacing: Space.sm, children: [
              for (final kind in reminderKinds)
                if (kind != 'h1' || _start != null)
                  FilterChip(
                    label: Text(_reminderLabels[kind]!),
                    selected: _reminders.contains(kind),
                    selectedColor: c.accentSubtle,
                    checkmarkColor: c.accentText,
                    onSelected: (on) => setState(() => on ? _reminders.add(kind) : _reminders.remove(kind)),
                  ),
            ]),
          ],
          const SizedBox(height: Space.xl),
          FilledButton(onPressed: _valid ? _save : null, child: Text(widget.isNew ? 'Add exam' : 'Done')),
          if (!widget.isNew)
            TextButton(
              onPressed: () => Navigator.of(context).pop(const ExamEditResult(null, deleted: true)),
              style: TextButton.styleFrom(foregroundColor: c.danger),
              child: const Text('Remove this exam'),
            ),
        ]),
      ),
    );
  }
}

class _PickerRow extends StatelessWidget {
  const _PickerRow({required this.icon, required this.label, required this.value, required this.onTap, this.onClear, this.missing = false});
  final IconData icon;
  final String label;
  final String value;
  final VoidCallback onTap;
  final VoidCallback? onClear;
  final bool missing;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return ListTile(
      onTap: onTap,
      leading: Icon(icon, color: c.textSecondary),
      title: Text(label),
      // Under the label, not beside it: a long day in large letters would push the label away.
      subtitle: Text(value, style: TextStyle(color: missing ? c.accentText : c.textSecondary, fontWeight: missing ? FontWeight.w600 : FontWeight.w400)),
      trailing: onClear == null ? null : IconButton(icon: const Icon(Icons.close, size: 18), onPressed: onClear, tooltip: 'Clear'),
    );
  }
}
