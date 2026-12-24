// "Delete synced data" and "Delete my account": what goes, what stays, and a clear end either way.
// The server deletes first. When it cannot be reached, nothing is deleted anywhere.
import 'dart:async';

import 'package:flutter/material.dart';

import '../../core/app_controller.dart';
import '../../design/tokens.dart';
import 'privacy_switches.dart';

/// What has to be typed before the account is deleted.
const deleteWord = 'delete';

Future<void> askToDeleteSynced(BuildContext context, AppController app) async {
  final messenger = ScaffoldMessenger.of(context);
  final done = await showDialog<bool>(
    context: context,
    barrierDismissible: false,
    builder: (_) => _DeleteDialog(
      title: 'Delete synced data?',
      goes: 'Your exams, notes, cards, plan, reading places, study minutes and scanned pages that wait for your computer are deleted from Thambi Cloud and from this phone, and from your other phones when they next sync.',
      stays: 'What is saved on your computer stays there. Your account and your choices in Settings stay.',
      button: 'Delete',
      work: app.deleteSynced,
    ),
  );
  if (done == true) messenger.showSnackBar(const SnackBar(content: Text('Your synced data is deleted.')));
}

Future<void> askToDeleteAccount(BuildContext context, AppController app) async {
  final messenger = ScaffoldMessenger.of(context);
  String? note;
  final done = await showDialog<bool>(
    context: context,
    barrierDismissible: false,
    builder: (_) => _DeleteDialog(
      title: 'Delete your account?',
      goes: 'Your account is deleted with everything Thambi Cloud keeps for it: synced exams, notes, cards and plan, exam reminders, answers you reported, and online friends with their waiting messages. Every phone and computer is signed out, and this phone\'s copy is deleted.',
      stays: 'What is saved on your computer stays there. Nobody can bring the account back.',
      button: 'Delete my account',
      word: deleteWord,
      work: () async => note = await app.deleteAccount(),
    ),
  );
  if (done != true) return;
  final left = note;
  if (left != null && context.mounted) {
    await showDialog<void>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Your account is deleted'),
        content: Text(left),
        scrollable: true,
        actions: [TextButton(onPressed: () => Navigator.pop(context), child: const Text('OK'))],
      ),
    );
  }
  await app.signOut(serverToo: false);
  messenger.showSnackBar(const SnackBar(content: Text('Your account is deleted.')));
}

class _DeleteDialog extends StatefulWidget {
  const _DeleteDialog({required this.title, required this.goes, required this.stays, required this.button, required this.work, this.word});
  final String title;
  final String goes;
  final String stays;
  final String button;
  final Future<void> Function() work;

  /// Has to be typed first.
  final String? word;

  @override
  State<_DeleteDialog> createState() => _DeleteDialogState();
}

class _DeleteDialogState extends State<_DeleteDialog> {
  final _typed = TextEditingController();
  bool _busy = false;
  String? _problem;

  @override
  void dispose() {
    _typed.dispose();
    super.dispose();
  }

  bool get _mayDelete => !_busy && (widget.word == null || _typed.text.trim().toLowerCase() == widget.word);

  Future<void> _delete() async {
    setState(() {
      _busy = true;
      _problem = null;
    });
    try {
      await widget.work();
      if (mounted) Navigator.pop(context, true);
    } on TimeoutException {
      _failed('Thambi Cloud did not answer in time. Check your connection and try again. This phone still has everything.');
    } catch (e) {
      _failed(whyNot(e, nothing: 'Nothing was deleted.'));
    }
  }

  void _failed(String problem) {
    if (!mounted) return;
    setState(() {
      _busy = false;
      _problem = problem;
    });
  }

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final word = widget.word, problem = _problem;
    return PopScope(
      canPop: !_busy,
      child: AlertDialog(
        title: Text(widget.title),
        scrollable: true,
        content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text(widget.goes),
          const SizedBox(height: Space.md),
          Text(widget.stays),
          if (word != null) ...[
            const SizedBox(height: Space.lg),
            TextField(
              controller: _typed,
              enabled: !_busy,
              autocorrect: false,
              decoration: InputDecoration(labelText: 'Type $word to go on'),
              onChanged: (_) => setState(() {}),
            ),
          ],
          if (problem != null) ...[
            const SizedBox(height: Space.md),
            Semantics(liveRegion: true, child: Text(problem, style: TextStyle(color: c.danger))),
          ],
        ]),
        actions: [
          TextButton(onPressed: _busy ? null : () => Navigator.pop(context, false), child: const Text('Cancel')),
          TextButton(
            onPressed: _mayDelete ? _delete : null,
            style: TextButton.styleFrom(foregroundColor: c.danger),
            child: Text(_busy ? 'Deleting…' : widget.button),
          ),
        ],
      ),
    );
  }
}
