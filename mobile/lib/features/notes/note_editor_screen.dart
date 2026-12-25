// Writing a new note, or changing the one with [id]: a title, the text, and three buttons for a
// heading, a list and bold. What is written is kept as a draft every few seconds and when the app
// goes to the background, so nothing is lost when Android closes it.
import 'dart:async';
import 'dart:math' show max;

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:uuid/uuid.dart';

import '../../core/app_controller.dart';
import '../../core/local_store.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/note_draft.dart';
import '../../rules/note_edit.dart';

class NoteEditorScreen extends ConsumerStatefulWidget {
  const NoteEditorScreen({super.key, this.id});
  final String? id;
  @override
  ConsumerState<NoteEditorScreen> createState() => _NoteEditorScreenState();
}

enum _Leaving { discard, stay, save }

class _NoteEditorScreenState extends ConsumerState<NoteEditorScreen> {
  static const _keepEvery = Duration(seconds: 3);

  // Read when the page opens: they are still needed when it goes away, and then `ref` is not there.
  late final AppController _app;
  late final LocalStore _store;
  late final String _draftKey = NoteDraft.keyFor(widget.id);
  late final AppLifecycleListener _lifecycle;

  final _title = TextEditingController();
  final _text = TextEditingController();
  final _textFocus = FocusNode();

  /// The note as it was opened, before anything was written. Null when there is no such note.
  NoteDraft? _opened;

  /// Which note, and which version of it, the text on the screen belongs to.
  NoteDraft? _draft;

  /// The text on the screen comes from a draft of another time.
  bool _isRestored = false;
  bool _hasChanges = false;
  bool _isTooLong = false;
  String? _size;
  int _limit = maxNoteBytes;
  Timer? _keep;

  @override
  void initState() {
    super.initState();
    _app = ref.read(appProvider);
    _store = ref.read(storeProvider);
    _lifecycle = AppLifecycleListener(onHide: _keepDraft);
    final id = widget.id;
    final note = id == null ? null : _store.document(id)?.markdown;
    if (id == null) {
      _opened = NoteDraft(id: const Uuid().v4(), title: '', text: '');
    } else if (note != null) {
      final (title, text) = splitNote(note);
      _opened = NoteDraft(id: id, title: title, text: text, openedAs: markOf(note));
      // A long note from the computer can still be changed, only not made longer.
      _limit = max(maxNoteBytes, noteBytes(title, text));
    }
    final kept = NoteDraft.fromJson(_store.meta(_draftKey));
    final isKept = kept != null && (id == null ? kept.isNew : kept.id == id);
    _draft = isKept ? kept : _opened;
    _title.text = _draft?.title ?? '';
    _text.text = _draft?.text ?? '';
    _check();
    _isRestored = isKept && _hasChanges;
    _title.addListener(_onEdit);
    _text.addListener(_onEdit);
  }

  @override
  void dispose() {
    // Another page can take this one's place without asking, for example after a tapped reminder.
    if (_keep != null) _keepDraft();
    _lifecycle.dispose();
    _title.dispose();
    _text.dispose();
    _textFocus.dispose();
    super.dispose();
  }

  // ---------------------------------------------------------------- the draft

  /// Works out what the page shows about the text. True when that changed.
  bool _check() {
    final opened = _opened, title = _title.text, text = _text.text;
    final isEmptyNew = widget.id == null && title.trim().isEmpty && text.trim().isEmpty;
    final hasChanges = !isEmptyNew && (opened == null || title != opened.title || text != opened.text);
    final bytes = noteBytes(title, text), size = sizeNote(bytes, limit: _limit), isTooLong = bytes > _limit;
    if (hasChanges == _hasChanges && size == _size && isTooLong == _isTooLong) return false;
    _hasChanges = hasChanges;
    _size = size;
    _isTooLong = isTooLong;
    return true;
  }

  /// Also called when only the cursor moved.
  void _onEdit() {
    if (_check()) setState(() {});
    if (_hasChanges || _store.meta(_draftKey) != null) _keep ??= Timer(_keepEvery, _keepDraft);
  }

  void _keepDraft() {
    _keep?.cancel();
    _keep = null;
    final draft = _draft;
    // After signing out nothing of this student may be written any more.
    if (draft == null || !_app.signedIn) return;
    if (_hasChanges) {
      _store.setMeta(_draftKey, NoteDraft(id: draft.id, title: _title.text, text: _text.text, openedAs: draft.openedAs).toJson());
    } else {
      _store.removeMeta(_draftKey);
    }
  }

  void _forgetDraft() {
    _keep?.cancel();
    _keep = null;
    _store.removeMeta(_draftKey);
  }

  /// Back to the note as it is saved, or to an empty page.
  void _startOver() {
    final opened = _opened;
    if (opened == null) return;
    _draft = opened;
    _title.text = opened.title;
    _text.text = opened.text;
    _forgetDraft();
    setState(() => _isRestored = false);
  }

  // ---------------------------------------------------------------- leaving

  void _leave() => context.canPop() ? context.pop() : context.go('/notes');

  void _done() {
    final draft = _draft;
    if (draft == null || _isTooLong) return;
    final messenger = ScaffoldMessenger.of(context);
    final plan = planDone(NoteDraft(id: draft.id, title: _title.text, text: _text.text, openedAs: draft.openedAs), _store.document(draft.id)?.markdown);
    switch (plan.kind) {
      case DoneKind.empty:
        if (widget.id != null) messenger.showSnackBar(const SnackBar(content: Text('An empty note is not saved. The note is as it was.')));
      case DoneKind.same:
        break;
      case DoneKind.saved:
        _store.put('document', draft.id, plan.markdown);
      case DoneKind.beside:
        _store.put('document', const Uuid().v4(), plan.markdown);
        messenger.showSnackBar(const SnackBar(content: Text('This note was changed on another device. Yours is saved beside it.')));
    }
    _forgetDraft();
    if (plan.kind == DoneKind.saved || plan.kind == DoneKind.beside) HapticFeedback.lightImpact();
    if (widget.id == null && plan.kind == DoneKind.saved) {
      context.pushReplacement('/notes/${draft.id}');
    } else {
      _leave();
    }
  }

  Future<void> _askToLeave() async {
    final choice = await showDialog<_Leaving>(
      context: context,
      builder: (context) => AlertDialog(
        title: Text(widget.id == null ? 'Save this note?' : 'Save your changes?'),
        content: _isTooLong ? Text(_size ?? '') : null,
        actions: [
          TextButton(onPressed: () => Navigator.pop(context, _Leaving.discard), style: TextButton.styleFrom(foregroundColor: context.colors.danger), child: const Text('Discard')),
          TextButton(onPressed: () => Navigator.pop(context, _Leaving.stay), child: const Text('Keep writing')),
          if (!_isTooLong) TextButton(onPressed: () => Navigator.pop(context, _Leaving.save), child: const Text('Save')),
        ],
      ),
    );
    if (!mounted) return;
    switch (choice) {
      case _Leaving.save:
        _done();
      case _Leaving.discard:
        _forgetDraft();
        _leave();
      case _Leaving.stay || null:
        break;
    }
  }

  // ---------------------------------------------------------------- the page

  void _apply(Edited Function(String text, int start, int end) change) {
    final now = _text.value;
    final edited = change(now.text, now.selection.start, now.selection.end);
    _text.value = TextEditingValue(text: edited.text, selection: TextSelection(baseOffset: edited.start, extentOffset: edited.end));
    _textFocus.requestFocus();
  }

  @override
  Widget build(BuildContext context) {
    if (_draft == null) {
      return Scaffold(appBar: AppBar(), body: const Center(child: EmptyState(icon: Icons.description_outlined, title: 'Note not found', body: 'It may have been deleted on another device.')));
    }
    final c = context.colors, size = _size;
    const plain = InputDecoration(filled: false, border: InputBorder.none, focusedBorder: InputBorder.none, contentPadding: EdgeInsets.symmetric(horizontal: Space.xl, vertical: Space.sm));
    return PopScope<Object?>(
      canPop: !_hasChanges,
      onPopInvokedWithResult: (didPop, _) {
        if (!didPop) _askToLeave();
      },
      child: Scaffold(
        appBar: AppBar(
          title: Text(widget.id == null ? 'New note' : 'Edit note'),
          actions: [TextButton(onPressed: _isTooLong ? null : _done, child: const Text('Done'))],
        ),
        body: SafeArea(
          top: false,
          child: _Room(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            if (_isRestored)
              Padding(
                padding: const EdgeInsets.symmetric(horizontal: Space.xl),
                child: Row(children: [
                  Expanded(child: Text('This is what you wrote last time and did not save.', style: context.text.bodyMedium)),
                  if (_opened != null) TextButton(onPressed: _startOver, child: const Text('Start over')),
                ]),
              ),
            TextField(
              controller: _title,
              autofocus: widget.id == null && !_isRestored,
              textCapitalization: TextCapitalization.sentences,
              textInputAction: TextInputAction.next,
              onSubmitted: (_) => _textFocus.requestFocus(),
              style: context.text.titleLarge,
              decoration: plain.copyWith(hintText: 'Title'),
            ),
            Expanded(
              child: TextField(
                controller: _text,
                focusNode: _textFocus,
                expands: true,
                maxLines: null,
                textAlignVertical: TextAlignVertical.top,
                keyboardType: TextInputType.multiline,
                textCapitalization: TextCapitalization.sentences,
                style: context.text.bodyLarge,
                decoration: plain.copyWith(hintText: 'Write your note'),
              ),
            ),
            if (size != null)
              Padding(
                padding: const EdgeInsets.symmetric(horizontal: Space.xl, vertical: Space.xs),
                child: Semantics(liveRegion: true, child: Text(size, style: context.text.bodyMedium?.copyWith(color: _isTooLong ? c.danger : null))),
              ),
            Divider(color: c.border),
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: Space.md),
              child: Row(children: [
                IconButton(icon: const Icon(Icons.title), tooltip: 'Heading', onPressed: () => _apply(toggleHeading)),
                IconButton(icon: const Icon(Icons.format_list_bulleted), tooltip: 'List', onPressed: () => _apply(toggleList)),
                IconButton(icon: const Icon(Icons.format_bold), tooltip: 'Bold', onPressed: () => _apply(toggleBold)),
              ]),
            ),
          ])),
        ),
      ),
    );
  }
}

/// All the room there is. Between the keyboard and the top of a phone held sideways that can be too
/// little for the title, a line of text and the buttons: then the page scrolls.
class _Room extends StatelessWidget {
  const _Room({required this.child});
  final Widget child;

  @override
  Widget build(BuildContext context) => LayoutBuilder(
        builder: (context, box) => SingleChildScrollView(
          child: SizedBox(height: max(box.maxHeight, MediaQuery.textScalerOf(context).scale(14) * 18), child: child),
        ),
      );
}
