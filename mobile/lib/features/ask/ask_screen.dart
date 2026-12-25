// Ask: a question to Thambi, typed, spoken or with a picture. With [noteId] the answer comes from
// that note only. What another app shared into Thambi is shown here first.
import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart' hide Block;
import 'package:image_picker/image_picker.dart' show ImageSource;
import 'package:uuid/uuid.dart';

import '../../core/app_controller.dart';
import '../../core/phone_parts.dart';
import '../../core/picture_picker.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/answer_text.dart';
import '../../rules/markdown_blocks.dart';
import '../notes/listen_bar.dart';
import '../scan/scan_intake.dart';
import 'ask_answer.dart';
import 'ask_composer.dart';
import 'ask_conversation.dart';
import 'ask_marks.dart';
import 'ask_microphone.dart';
import 'ask_shared.dart';
import 'report_sheet.dart';

class AskScreen extends ConsumerStatefulWidget {
  const AskScreen({super.key, this.noteId});
  final String? noteId;

  @override
  ConsumerState<AskScreen> createState() => _AskScreenState();
}

class _AskScreenState extends ConsumerState<AskScreen> {
  late final AppController _app;
  late final AskConversations _all;
  late final AskConversation _talk;
  late final AskMicrophone _microphone;
  late final PicturePicker _picker;
  late final AnswerActions _actions = AnswerActions(
    copy: _copy,
    listen: _readAloud,
    save: _save,
    openNote: _openNote,
    report: _report,
    askAgain: _talk.askAgain,
    showMarks: _talk.showMarks,
    openPhoto: (entry, picture) => openPhoto(context, talk: _talk, entry: entry, picture: picture),
  );
  final _scroll = ScrollController();
  final _focus = FocusNode();

  /// The answer being read aloud, and its blocks.
  AskEntry? _spoken;
  List<Block> _spokenBlocks = const [];

  /// The page goes along with the answer until the student scrolls away from its end.
  bool _follows = true;
  int _entries = 0;
  bool _isPicking = false;
  bool _isVisible = false;
  String? _notice;
  bool _cameraRefused = false;

  @override
  void initState() {
    super.initState();
    _app = ref.read(appProvider);
    _all = ref.read(askConversationsProvider);
    _talk = _all.of(widget.noteId);
    _entries = _talk.entries.length;
    _picker = PicturePicker(_app.store, purpose: widget.noteId == null ? 'ask' : 'askNote', maxBytes: questionPictureBytes);
    _microphone = AskMicrophone(field: _talk.field, onHeard: _heard);
    _talk.addListener(_onTalk);
    if (widget.noteId == null) {
      _all.start.addListener(_begin);
      _app.shared.addListener(_explainShared);
    }
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      if (widget.noteId == null) {
        _begin();
        _explainShared();
      }
      unawaited(_findLost());
    });
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    // Another tab, or a page on top of this one: nobody listens and nobody talks here any more.
    final isVisible = TickerMode.valuesOf(context).enabled;
    if (isVisible == _isVisible) return;
    _isVisible = isVisible;
    if (isVisible) {
      if (_talk.questionsLeft == null) unawaited(_learnAllowance());
      return;
    }
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      _microphone.cancel();
      if (_spoken != null) setState(() => _spoken = null);
    });
  }

  @override
  void dispose() {
    _talk.removeListener(_onTalk);
    if (widget.noteId == null) {
      _all.start.removeListener(_begin);
      _app.shared.removeListener(_explainShared);
    }
    _microphone.dispose();
    _scroll.dispose();
    _focus.dispose();
    super.dispose();
  }

  /// Costs no question. Without an answer the page just does not say how many are left.
  Future<void> _learnAllowance() async {
    try {
      await _app.api?.refreshAllowance();
    } catch (_) {}
  }

  // ---- coming here from Today or from another app

  void _begin() {
    if (_all.start.value == null) return;
    // The tab may still be on its way to the screen.
    WidgetsBinding.instance.addPostFrameCallback((_) {
      final start = _all.start.value;
      if (!mounted || start == null) return;
      _all.start.value = null;
      switch (start) {
        case AskStart.write:
          _focus.requestFocus();
        case AskStart.camera:
          unawaited(_app.settings.pictureExplained ? _pick(ImageSource.camera) : _choosePicture());
        case AskStart.microphone:
          unawaited(_listen());
      }
    });
    WidgetsBinding.instance.ensureVisualUpdate();
  }

  /// "Explain with Thambi" in another app: the text goes with a ready question. The student sends it.
  void _explainShared() {
    final item = _app.shared.value;
    if (item is! SharedText || !item.explain) return;
    _askAboutText(item.text, question: 'Explain this');
  }

  void _askAboutText(String text, {String question = ''}) {
    _talk.setShared(text);
    if (_talk.field.text.trim().isEmpty) _talk.field.value = TextEditingValue(text: question, selection: TextSelection.collapsed(offset: question.length));
    _forgetShared();
    _focus.requestFocus();
  }

  void _askAboutPictures(List<Uint8List> pictures, String? problem) {
    _talk.setPictures(pictures);
    _forgetShared();
    setState(() {
      _notice = problem;
      _cameraRefused = false;
    });
    _focus.requestFocus();
  }

  void _saveShared(String text) {
    final id = const Uuid().v4();
    _app.store.put('document', id, text);
    _forgetShared();
    context.push('/notes/$id');
  }

  void _scanShared(SharedItem item) {
    ref.read(scanIntakeProvider).put(item);
    // The files stay until the scan page has read them.
    _app.shared.value = null;
    context.push('/scan');
  }

  void _forgetShared() {
    _app.shared.value = null;
    unawaited(PhoneShare.instance.clear());
  }

  // ---- pictures

  Future<void> _choosePicture() async {
    _focus.unfocus();
    final source = await askWhichPicture(context, explain: !_app.settings.pictureExplained);
    if (source != null && mounted) await _pick(source);
  }

  Future<void> _pick(ImageSource source) async {
    if (_isPicking) return;
    setState(() {
      _isPicking = true;
      _notice = null;
      _cameraRefused = false;
    });
    _use(await _picker.pick(source));
  }

  /// A picture taken just before Android closed the app.
  Future<void> _findLost() async {
    final lost = await _picker.lost();
    if (lost != null) _use(lost);
  }

  void _use(PickedPictures picked) {
    if (!mounted) return;
    if (picked.pictures.isNotEmpty) _talk.setPictures(picked.pictures);
    setState(() {
      _isPicking = false;
      _notice = picked.problem;
      _cameraRefused = picked.cameraRefused;
    });
  }

  // ---- asking out loud

  Future<void> _listen() async {
    await _microphone.loaded;
    if (!mounted) return;
    setState(() {
      _notice = _microphone.canHear ? null : 'This phone cannot turn speech into text. Type the question instead.';
      _cameraRefused = false;
      _spoken = null;
    });
    if (_microphone.canHear) {
      await startListening(context, _microphone, _app.settings);
    } else {
      _focus.requestFocus();
    }
  }

  void _heard({required bool held}) {
    _talk.wasSpoken = true;
    if (held && _app.settings.sendOnRelease) _talk.send();
  }

  // ---- following the answer

  void _onTalk() {
    if (_talk.entries.length > _entries) _follows = true;
    _entries = _talk.entries.length;
    if (_spoken != null && !_talk.entries.contains(_spoken)) setState(() => _spoken = null);
    if (_follows && _entries > 0) _toEnd();
  }

  /// Twice: the length of the list is an estimate until its last answer has been drawn.
  void _toEnd({bool again = true}) {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted || !_follows || !_scroll.hasClients) return;
      final position = _scroll.position;
      if (position.pixels < position.maxScrollExtent) _scroll.jumpTo(position.maxScrollExtent);
      if (again) _toEnd(again: false);
    });
  }

  bool _onScroll(ScrollNotification notification) {
    // Not the tables and code inside an answer, which scroll sideways.
    if (notification.depth != 0) return false;
    if (notification is ScrollStartNotification && notification.dragDetails != null) _follows = false;
    if (notification is ScrollEndNotification) _follows = notification.metrics.extentAfter < 40;
    return false;
  }

  // ---- with an answer

  void _say(String text) => ScaffoldMessenger.of(context)
    ..hideCurrentSnackBar()
    ..showSnackBar(SnackBar(content: Text(text)));

  void _copy(AskEntry entry) {
    unawaited(Clipboard.setData(ClipboardData(text: plainAnswer(entry.plainWords))));
    _say('Answer copied');
  }

  void _readAloud(AskEntry entry) {
    _microphone.cancel();
    setState(() {
      _spoken = entry;
      _spokenBlocks = parseBlocks(entry.plainWords);
    });
  }

  void _save(AskEntry entry) {
    final id = const Uuid().v4();
    _app.store.put('document', id, noteFromAnswer(entry.question, entry.plainWords));
    _talk.savedAs(entry, id);
    HapticFeedback.lightImpact();
    _say('Saved in your notes');
  }

  void _openNote(AskEntry entry) => context.push('/notes/${entry.noteId}');

  Future<void> _report(AskEntry entry) async {
    final api = _app.api;
    if (api == null) return;
    final sent = await showReportSheet(context, api: api, question: entry.question, answer: entry.plainWords, hasSharedText: entry.shared.isNotEmpty);
    if (!sent) return;
    _talk.reported(entry);
    if (mounted) _say('Report sent. Thank you.');
  }

  void _startOver() {
    setState(() {
      _spoken = null;
      _notice = null;
      _cameraRefused = false;
    });
    _microphone.forgetProblem();
    _talk.startOver();
  }

  // ---- the page

  @override
  Widget build(BuildContext context) {
    final settings = ref.watch(settingsProvider), store = ref.watch(storeProvider);
    final noteId = widget.noteId;
    final note = noteId == null ? null : store.document(noteId);
    if (noteId != null && note == null) {
      return Scaffold(appBar: AppBar(), body: const Center(child: EmptyState(icon: Icons.description_outlined, title: 'Note not found', body: 'It may have been deleted on another device.')));
    }
    return ListenableBuilder(
      listenable: Listenable.merge([_talk, _talk.field, _microphone, _app.shared, _app.api?.allowance]),
      builder: (context, _) {
        final shared = noteId == null ? _app.shared.value : null;
        return Scaffold(
          appBar: AppBar(
            title: Text(note?.title ?? 'Ask', maxLines: 1, overflow: TextOverflow.ellipsis),
            actions: [if (_talk.entries.isNotEmpty) TextButton(onPressed: _startOver, child: const Text('New'))],
          ),
          body: SafeArea(
            child: shared != null
                ? SharedPanel(
                    key: ObjectKey(shared),
                    item: shared,
                    onAskText: _askAboutText,
                    onAskPictures: _askAboutPictures,
                    onSaveNote: _saveShared,
                    onScan: () => _scanShared(shared),
                    onDismiss: _forgetShared,
                  )
                : LayoutBuilder(
                    builder: (context, box) => Column(children: [
                      Expanded(child: _talk.entries.isEmpty ? _empty(context, isNote: noteId != null) : _conversation(store.document)),
                      if (_spoken != null) ListenBar(key: ObjectKey(_spoken), blocks: _spokenBlocks, from: 0, onBlock: (_) {}, onClose: () => setState(() => _spoken = null)),
                      ConstrainedBox(
                        constraints: BoxConstraints(maxHeight: box.maxHeight * 0.75),
                        child: AskComposer(
                          talk: _talk,
                          microphone: _microphone,
                          focus: _focus,
                          settings: settings,
                          hint: noteId == null ? 'Ask a question' : 'Ask about this note',
                          isPicking: _isPicking,
                          onPicture: _choosePicture,
                          onListen: _listen,
                          notice: _notice,
                          onGallery: _cameraRefused ? () => _pick(ImageSource.gallery) : null,
                        ),
                      ),
                    ]),
                  ),
          ),
        );
      },
    );
  }

  Widget _conversation(Object? Function(String id) noteWith) {
    final entries = _talk.entries;
    return NotificationListener<ScrollNotification>(
      onNotification: _onScroll,
      child: ListView.builder(
        controller: _scroll,
        padding: const EdgeInsets.fromLTRB(Space.xl, Space.md, Space.xl, Space.sm),
        itemCount: entries.length,
        itemBuilder: (_, i) {
          final entry = entries[i], savedAs = entry.noteId;
          return AskEntryView(key: ObjectKey(entry), entry: entry, isLast: i == entries.length - 1 && !_talk.isAnswering, isSaved: savedAs != null && noteWith(savedAs) != null, actions: _actions);
        },
      ),
    );
  }

  static const _examples = ['Explain deadlock with an example, for 5 marks', 'What is the difference between mitosis and meiosis?', 'How do I find the current in a series circuit?'];
  static const _noteExamples = ['Sum up this note in five points', 'What could an exam ask from this?', 'Explain the hardest part in simple words'];

  Widget _empty(BuildContext context, {required bool isNote}) => ListView(padding: const EdgeInsets.fromLTRB(Space.xl, Space.lg, Space.xl, Space.lg), children: [
        Text(isNote ? 'Ask about this note' : 'Ask Thambi', style: context.text.titleLarge),
        const SizedBox(height: Space.xs),
        Text(isNote ? 'The answers come from this note only.' : 'Type a question, say it, or photograph it.', style: context.text.bodyMedium),
        const SectionLabel('For example'),
        Group(children: [
          for (final example in isNote ? _noteExamples : _examples)
            ListTile(
              title: Text(example),
              onTap: () {
                _talk.field.value = TextEditingValue(text: example, selection: TextSelection.collapsed(offset: example.length));
                _focus.requestFocus();
              },
            ),
        ]),
        const SizedBox(height: Space.lg),
        Text('Questions and answers stay on this page until you press New or close the app. Save an answer you need as a note. Thambi can be wrong, so check what matters.', style: context.text.bodyMedium),
      ]);
}
