// "Report this answer": four plain reasons, a note if the student wants, and exactly what is sent.
import 'package:flutter/material.dart';

import '../../core/api.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/ask_report.dart';

/// True when the report was sent.
Future<bool> showReportSheet(BuildContext context, {required ThambiApi api, required String question, required String answer, bool hasSharedText = false}) async =>
    await showModalBottomSheet<bool>(
      context: context,
      useSafeArea: true,
      isScrollControlled: true,
      builder: (_) => _ReportSheet(api: api, question: question, answer: answer, hasSharedText: hasSharedText),
    ) ??
    false;

class _ReportSheet extends StatefulWidget {
  const _ReportSheet({required this.api, required this.question, required this.answer, required this.hasSharedText});
  final ThambiApi api;
  final String question;
  final String answer;
  final bool hasSharedText;

  @override
  State<_ReportSheet> createState() => _ReportSheetState();
}

class _ReportSheetState extends State<_ReportSheet> {
  final _note = TextEditingController();
  ReportReason? _reason;
  bool _isSending = false;
  String? _problem;

  @override
  void dispose() {
    _note.dispose();
    super.dispose();
  }

  Future<void> _send(ReportReason reason) async {
    setState(() {
      _isSending = true;
      _problem = null;
    });
    String? problem;
    try {
      await widget.api.report(reportBody(reason: reason, note: _note.text, question: widget.question, answer: widget.answer));
    } on ApiError catch (e) {
      problem = e.status == 404 ? 'Reporting is not available yet. Nothing was sent.' : e.message;
    } catch (_) {
      problem = 'No connection to Thambi Cloud. Nothing was sent.';
    }
    if (!mounted) return;
    if (problem == null) {
      Navigator.of(context).pop(true);
      return;
    }
    setState(() {
      _isSending = false;
      _problem = problem;
    });
  }

  @override
  Widget build(BuildContext context) {
    final c = context.colors, reason = _reason, problem = _problem;
    return SingleChildScrollView(
      // Above the keyboard, which covers a sheet otherwise.
      padding: EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl + MediaQuery.viewInsetsOf(context).bottom),
      child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Report this answer', style: context.text.titleLarge),
        const SizedBox(height: Space.xs),
        Text('What is the matter with it?', style: context.text.bodyMedium),
        const SizedBox(height: Space.md),
        Group(children: [
          for (final choice in ReportReason.values)
            ListTile(
              title: Text(choice.title),
              selected: choice == reason,
              selectedColor: c.accentText,
              trailing: choice == reason ? Icon(Icons.check, color: c.accentText) : null,
              onTap: _isSending ? null : () => setState(() => _reason = choice),
            ),
        ]),
        const SizedBox(height: Space.md),
        TextField(
          controller: _note,
          enabled: !_isSending,
          minLines: 2,
          maxLines: 5,
          maxLength: maxReportNote,
          textCapitalization: TextCapitalization.sentences,
          decoration: const InputDecoration(hintText: 'A short note, if you like', counterText: ''),
        ),
        const SizedBox(height: Space.md),
        Text(widget.hasSharedText ? '$reportExplained The text from the other app is not sent, unless the answer repeats it.' : reportExplained, style: context.text.bodyMedium),
        if (problem != null)
          Padding(
            padding: const EdgeInsets.only(top: Space.md),
            child: Semantics(liveRegion: true, child: Text(problem, style: TextStyle(color: c.danger))),
          ),
        const SizedBox(height: Space.lg),
        FilledButton(onPressed: reason == null || _isSending ? null : () => _send(reason), child: Text(_isSending ? 'Sending…' : 'Send report')),
      ]),
    );
  }
}
