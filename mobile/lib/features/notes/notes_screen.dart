// Notes: the ones from Thambi on the computer (sent with "Send to my phone") and the ones written here.
// They can be searched. The reader remembers the block you were on, on every device, and exports PDF
// or Word.
import 'dart:io';
import 'dart:isolate';
import 'dart:math' show max;

import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart' show RenderSliver;
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart' hide Block;
import 'package:intl/intl.dart';
import 'package:pdf/widgets.dart' as pw;
import 'package:share_plus/share_plus.dart';

import '../../core/app_controller.dart';
import '../../core/local_store.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/doc_export.dart';
import '../../rules/markdown_blocks.dart';
import '../../rules/note_draft.dart';
import '../../rules/note_search.dart';
import '../welcome/sample.dart';
import 'listen_bar.dart';

class NotesScreen extends ConsumerStatefulWidget {
  const NotesScreen({super.key});
  @override
  ConsumerState<NotesScreen> createState() => _NotesScreenState();
}

class _NotesScreenState extends ConsumerState<NotesScreen> {
  final _search = TextEditingController();
  final _shelf = NoteShelf();

  @override
  void dispose() {
    _search.dispose();
    super.dispose();
  }

  /// After [leave] ends the page is drawn again: a draft may be there now, or gone.
  Future<void> _andBack(Future<void> leave) async {
    await leave;
    if (mounted) setState(() {});
  }

  @override
  Widget build(BuildContext context) {
    final store = ref.watch(storeProvider);
    final c = context.colors;
    final notes = _shelf.update(store.documents().map((d) => (d.id, d.markdown, d.updatedAt)));
    final searching = searchWords(_search.text).isNotEmpty;
    final hits = searching ? searchNotes(notes, _search.text) : const <NoteHit>[];
    final unfinished = NoteDraft.fromJson(store.meta(NoteDraft.newKey));
    return Scaffold(
      appBar: AppBar(title: const Text('Notes')),
      floatingActionButton: FloatingActionButton.extended(
        onPressed: () => _andBack(_showAddSheet(context)),
        backgroundColor: c.accent,
        foregroundColor: c.onAccent,
        icon: const Icon(Icons.add),
        label: const Text('Add'),
      ),
      body: notes.isEmpty && unfinished == null
          ? const Center(
              child: SingleChildScrollView(
                child: EmptyState(
                  icon: Icons.description_outlined,
                  title: 'No notes yet',
                  body: 'Notes from your computer show up here when you turn on Send to my phone there. Or add one here.',
                ),
              ),
            )
          : CustomScrollView(slivers: [
              if (notes.isNotEmpty)
                SliverPadding(
                  padding: const EdgeInsets.fromLTRB(Space.xl, Space.sm, Space.xl, Space.lg),
                  sliver: SliverToBoxAdapter(
                    child: TextField(
                      controller: _search,
                      textInputAction: TextInputAction.search,
                      onChanged: (_) => setState(() {}),
                      decoration: InputDecoration(
                        hintText: 'Search your notes',
                        prefixIcon: const Icon(Icons.search),
                        suffixIcon: _search.text.isEmpty ? null : IconButton(icon: const Icon(Icons.close), tooltip: 'Clear the search', onPressed: () => setState(_search.clear)),
                      ),
                    ),
                  ),
                ),
              if (unfinished != null && !searching)
                SliverPadding(
                  padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.lg),
                  sliver: SliverToBoxAdapter(
                    child: Group(children: [
                      ListTile(
                        leading: Icon(Icons.edit_note, color: c.accentText),
                        title: const Text('A note you did not finish'),
                        subtitle: Text(titleOf(joinNote(unfinished.title, unfinished.text)), maxLines: 1, overflow: TextOverflow.ellipsis),
                        onTap: () => _andBack(context.push('/notes/new')),
                      ),
                    ]),
                  ),
                ),
              if (searching && hits.isEmpty)
                const SliverToBoxAdapter(child: EmptyState(icon: Icons.search_off, title: 'Nothing found', body: 'No note has all of these words.'))
              else
                SliverPadding(
                  padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, 100),
                  sliver: SliverList.builder(
                    itemCount: searching ? hits.length : notes.length,
                    itemBuilder: (context, i) => _NoteRow(
                      note: searching ? hits[i].note : notes[i],
                      hit: searching ? hits[i] : null,
                      isFirst: i == 0,
                      isLast: i == (searching ? hits.length : notes.length) - 1,
                    ),
                  ),
                ),
            ]),
    );
  }
}

/// One note in the list, or one that was found, with the line that has the words. Together the rows
/// look like a [Group], but only those near the screen are built.
class _NoteRow extends StatelessWidget {
  const _NoteRow({required this.note, required this.hit, required this.isFirst, required this.isLast});
  final NoteText note;
  final NoteHit? hit;
  final bool isFirst;
  final bool isLast;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    const round = Radius.circular(Radii.lg);
    final found = hit;
    final block = found?.block;
    return Material(
      color: c.surface1,
      borderRadius: BorderRadius.vertical(top: isFirst ? round : Radius.zero, bottom: isLast ? round : Radius.zero),
      clipBehavior: Clip.antiAlias,
      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        if (!isFirst) Divider(indent: Space.lg, color: c.border),
        ListTile(
          contentPadding: const EdgeInsets.symmetric(horizontal: Space.lg, vertical: Space.xs),
          title: Text.rich(_marked(context, note.title, found?.titleMarks ?? const []), maxLines: 2, overflow: TextOverflow.ellipsis, style: context.text.titleMedium?.copyWith(fontSize: 15)),
          subtitle: found == null || found.line.isEmpty
              ? Text('${_when(note.updatedAt)} · ${note.minutes} min read', style: context.text.bodyMedium)
              : Text.rich(_marked(context, found.line, found.lineMarks), maxLines: 3, overflow: TextOverflow.ellipsis, style: context.text.bodyMedium),
          onTap: () => context.push(block == null ? '/notes/${note.id}' : '/notes/${note.id}?at=$block'),
        ),
      ]),
    );
  }
}

/// [text] with the words that were searched for marked.
TextSpan _marked(BuildContext context, String text, List<Marked> marks) {
  if (marks.isEmpty) return TextSpan(text: text);
  final style = TextStyle(backgroundColor: context.colors.accentSubtle, color: context.colors.textPrimary);
  final parts = <TextSpan>[];
  var at = 0;
  for (final (start, end) in marks) {
    parts
      ..add(TextSpan(text: text.substring(at, start)))
      ..add(TextSpan(text: text.substring(start, end), style: style));
    at = end;
  }
  parts.add(TextSpan(text: text.substring(at)));
  return TextSpan(children: parts);
}

/// The three ways to add something: write it, let Thambi write it, or photograph it.
Future<void> _showAddSheet(BuildContext context) async {
  final location = await showModalBottomSheet<String>(
    context: context,
    useSafeArea: true,
    isScrollControlled: true,
    builder: (context) => SingleChildScrollView(
      padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl),
      child: Group(children: [
        for (final (icon, title, text, page) in const [
          (Icons.edit_outlined, 'Write a note', 'Your own words. It reaches your computer too.', '/notes/new'),
          (Icons.edit_note, 'Write for me', 'Give a topic and Thambi writes the note.', '/write'),
          (Icons.document_scanner_outlined, 'Scan into my library', 'Photograph notes or a whiteboard for your computer.', '/scan'),
        ])
          ListTile(leading: Icon(icon), title: Text(title), subtitle: Text(text), onTap: () => Navigator.of(context).pop(page)),
      ]),
    ),
  );
  if (location != null && context.mounted) await context.push(location);
}

String _when(String iso) {
  final t = DateTime.tryParse(iso)?.toLocal();
  if (t == null) return '';
  final now = DateTime.now();
  if (t.year == now.year && t.month == now.month && t.day == now.day) return DateFormat('HH:mm').format(t);
  return DateFormat(t.year == now.year ? 'd MMM' : 'd MMM y').format(t);
}

/// One note. Only the parts near the screen are built, so a very long one opens as fast as a short
/// one, and it can open at any part.
class ReaderScreen extends ConsumerStatefulWidget {
  const ReaderScreen({super.key, required this.id, this.at});
  final String id;

  /// The block to open at (a search result). Otherwise where the student stopped reading.
  final int? at;
  @override
  ConsumerState<ReaderScreen> createState() => _ReaderScreenState();
}

class _ReaderScreenState extends ConsumerState<ReaderScreen> {
  final _scroll = ScrollController();
  final _page = GlobalKey();

  /// The list from [_start] on. Another list, upside down, holds what comes before.
  final _fromStart = GlobalKey();
  int _start = 0;

  String? _markdown;
  List<Block> _blocks = const [];

  /// The blocks that are built now, by number.
  final _built = <int, BuildContext>{};

  /// The block at the top when the page last stood still.
  int _spot = 0;

  /// True while the page moves by itself: that is not reading, so no place is saved.
  bool _placing = false;

  /// Where listening began. Null when the note is not being read aloud.
  int? _listenFrom;

  @override
  void dispose() {
    // The spot is saved whenever scrolling stops, so nothing to do here.
    _scroll.dispose();
    super.dispose();
  }

  /// Where block [i] starts and ends, counted from the top of the page. Null when it is not built.
  (double top, double bottom)? _edgesOf(int i) {
    final page = _page.currentContext?.findRenderObject(), spot = _built[i];
    if (page is! RenderBox || !page.attached || spot == null || !spot.mounted) return null;
    final box = spot.findRenderObject();
    if (box is! RenderBox || !box.attached || !box.hasSize) return null;
    final top = box.localToGlobal(Offset.zero, ancestor: page).dy;
    return (top, top + box.size.height);
  }

  /// The first block whose bottom is below the top of the page.
  int _currentBlock() {
    for (final i in _built.keys.toList()..sort()) {
      final edges = _edgesOf(i);
      if (edges != null && edges.$2 > 8) return i;
    }
    return _spot;
  }

  void _saveSpot() {
    if (!mounted || _blocks.isEmpty) return;
    _spot = _currentBlock();
    ref.read(storeProvider).setReadingPlace(widget.id, _spot);
  }

  void _jump(double to) {
    if (!_scroll.hasClients) return;
    _placing = true;
    _scroll.jumpTo(to);
    _placing = false;
  }

  /// Near its end, a note has less than a page after [_start]. Then the page moves up until it is
  /// full, and [_start] with it, so there is never an empty half. How long the part above is, is
  /// only an estimate until it is built: hence a few tries.
  void _fillPageAfterThisFrame([int tries = 4]) {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      final list = _fromStart.currentContext?.findRenderObject();
      if (!mounted || tries == 0 || _start == 0 || !_scroll.hasClients || list is! RenderSliver) return;
      final position = _scroll.position;
      final empty = position.viewportDimension + position.pixels - (list.geometry?.scrollExtent ?? 0);
      if (empty < 1) return;
      _jump(max(position.pixels - empty, position.minScrollExtent));
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted || !_scroll.hasClients) return;
        final first = _currentBlock(), top = _edgesOf(first)?.$1 ?? 0;
        setState(() => _start = first);
        // The same picture, counted from another block: nothing scrolls.
        _scroll.position.correctPixels(top < 0 ? -top : 0);
        _fillPageAfterThisFrame(tries - 1);
      });
      WidgetsBinding.instance.ensureVisualUpdate();
    });
  }

  /// Follows the voice while the note is read aloud.
  void _showBlock(int block) {
    if (!mounted || block < 0 || block >= _blocks.length) return;
    final target = _built[block];
    if (target != null && target.mounted) {
      Scrollable.ensureVisible(target, duration: Motion.of(context, Motion.slow), curve: Motion.ease, alignment: 0.2);
      return;
    }
    // Too far away to scroll to: the page is laid out again from there.
    _jump(0);
    setState(() => _start = _spot = block);
    _fillPageAfterThisFrame();
    ref.read(storeProvider).setReadingPlace(widget.id, block);
  }

  Future<void> _delete() async {
    final store = ref.read(storeProvider);
    final ok = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Delete this note?'),
        content: const Text('It is removed from this phone and your computer.'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Cancel')),
          TextButton(onPressed: () => Navigator.pop(context, true), style: TextButton.styleFrom(foregroundColor: context.colors.danger), child: const Text('Delete')),
        ],
      ),
    );
    if (ok != true) return;
    store.remove('document', widget.id);
    store.remove('reading_pos', widget.id);
    store.removeMeta(NoteDraft.keyFor(widget.id));
    if (!mounted) return;
    // Opened from a link there is nothing behind it to go back to.
    context.canPop() ? context.pop() : context.go('/notes');
  }

  @override
  Widget build(BuildContext context) {
    final store = ref.watch(storeProvider);
    final doc = store.document(widget.id);
    if (doc == null) {
      return Scaffold(appBar: AppBar(), body: const Center(child: EmptyState(icon: Icons.description_outlined, title: 'Note not found', body: 'It may have been deleted on another device.')));
    }
    if (_markdown != doc.markdown) {
      // Read once, not at every frame. When the note changed while it was open, the page stays
      // about where it was.
      final isFirst = _markdown == null;
      _markdown = doc.markdown;
      _blocks = parseBlocks(doc.markdown);
      final at = isFirst ? widget.at ?? store.readingPlace(widget.id)?.block ?? 0 : _spot;
      _start = _spot = at >= 0 && at < _blocks.length ? at : 0;
      _listenFrom = null;
      if (_scroll.hasClients) _scroll.position.correctPixels(0);
      _fillPageAfterThisFrame();
    }
    final blocks = _blocks, listenFrom = _listenFrom;
    return Scaffold(
      appBar: AppBar(actions: [
        IconButton(icon: const Icon(Icons.ios_share), tooltip: 'Export', onPressed: () => showExportSheet(context, doc)),
        PopupMenuButton<String>(
          onSelected: (choice) {
            switch (choice) {
              case 'ask':
                context.push('/notes/${widget.id}/ask');
              case 'quiz':
                context.push('/practice/quiz/${widget.id}');
              case 'listen':
                setState(() => _listenFrom = _currentBlock());
              case 'edit':
                context.push('/notes/${widget.id}/edit');
              case 'delete':
                _delete();
            }
          },
          itemBuilder: (_) => const [
            PopupMenuItem(value: 'ask', child: Text('Ask about this note')),
            PopupMenuItem(value: 'quiz', child: Text('Quiz me on this')),
            PopupMenuItem(value: 'listen', child: Text('Listen')),
            PopupMenuItem(value: 'edit', child: Text('Edit')),
            PopupMenuItem(value: 'delete', child: Text('Delete')),
          ],
        ),
      ]),
      bottomNavigationBar: listenFrom == null ? null : ListenBar(blocks: blocks, from: listenFrom, onBlock: _showBlock, onClose: () => setState(() => _listenFrom = null)),
      body: NotificationListener<ScrollEndNotification>(
        onNotification: (end) {
          // Not the sideways scrolling of a table or a piece of code.
          if (end.depth == 0 && !_placing) {
            // After this frame: scrolling can end while the page is being laid out, and then nothing
            // can be measured.
            WidgetsBinding.instance.addPostFrameCallback((_) => _saveSpot());
            WidgetsBinding.instance.ensureVisualUpdate();
          }
          return false;
        },
        child: CustomScrollView(
          key: _page,
          controller: _scroll,
          center: _fromStart,
          slivers: [
            SliverPadding(
              padding: const EdgeInsets.symmetric(horizontal: Space.xl),
              sliver: SliverList.builder(itemCount: _start, itemBuilder: (context, i) => _spotFor(_start - 1 - i)),
            ),
            SliverPadding(
              key: _fromStart,
              padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xxl * 2),
              sliver: SliverList.builder(itemCount: blocks.length - _start, itemBuilder: (context, i) => _spotFor(_start + i)),
            ),
          ],
        ),
      ),
    );
  }

  Widget _spotFor(int i) {
    final block = BlockView(_blocks[i]);
    return _Spot(
      key: ValueKey(i),
      number: i,
      built: _built,
      child: i > 0 ? block : Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [SampleNotice(id: widget.id, goAfter: '/notes'), block]),
    );
  }
}

/// Writes down that a block is built, so the page knows what is on the screen.
class _Spot extends StatefulWidget {
  const _Spot({super.key, required this.number, required this.built, required this.child});
  final int number;
  final Map<int, BuildContext> built;
  final Widget child;
  @override
  State<_Spot> createState() => _SpotState();
}

class _SpotState extends State<_Spot> {
  @override
  void initState() {
    super.initState();
    widget.built[widget.number] = context;
  }

  @override
  void dispose() {
    // Another one for the same block may be there already.
    if (identical(widget.built[widget.number], context)) widget.built.remove(widget.number);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => widget.child;
}

/// One Markdown block, drawn with the app's type scale.
class BlockView extends StatelessWidget {
  const BlockView(this.block, {super.key});
  final Block block;

  static TextSpan spans(BuildContext context, String text, TextStyle base) => TextSpan(style: base, children: [
        for (final run in parseRuns(text))
          TextSpan(
            text: run.text,
            style: TextStyle(
              fontWeight: run.bold ? FontWeight.w700 : null,
              fontStyle: run.italic ? FontStyle.italic : null,
              fontFamily: run.code ? monoFamily : null,
              backgroundColor: run.code ? context.colors.surface2 : null,
            ),
          ),
      ]);

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final body = context.text.bodyLarge!;
    switch (block.kind) {
      case BlockKind.heading:
        final style = switch (block.level) { 1 => context.text.headlineMedium!, 2 => context.text.titleLarge!, _ => context.text.titleMedium! };
        return Padding(padding: EdgeInsets.only(top: block.level == 1 ? Space.sm : Space.xl, bottom: Space.sm), child: Text.rich(spans(context, block.text, style)));
      case BlockKind.paragraph:
        return Padding(padding: const EdgeInsets.only(bottom: Space.md), child: Text.rich(spans(context, block.text, body)));
      case BlockKind.bullet:
      case BlockKind.numbered:
        return Padding(
          padding: EdgeInsets.only(left: block.level * 18.0, bottom: Space.xs),
          child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
            // Wider for "10." and for large text, so the number stays on one line.
            ConstrainedBox(
              constraints: const BoxConstraints(minWidth: 24),
              child: Padding(
                padding: const EdgeInsets.only(right: Space.xs),
                child: Text(block.kind == BlockKind.bullet ? '•' : '${block.number}.', style: body.copyWith(color: c.textTertiary, fontFamily: block.kind == BlockKind.numbered ? monoFamily : null, fontSize: block.kind == BlockKind.numbered ? 14 : null)),
              ),
            ),
            Expanded(child: Text.rich(spans(context, block.text, body))),
          ]),
        );
      case BlockKind.quote:
        return Container(
          margin: const EdgeInsets.only(bottom: Space.md),
          padding: const EdgeInsets.only(left: Space.md),
          decoration: BoxDecoration(border: Border(left: BorderSide(color: c.cool, width: 3))),
          child: Text.rich(spans(context, block.text, body.copyWith(color: c.textSecondary))),
        );
      case BlockKind.code:
        return Container(
          margin: const EdgeInsets.only(bottom: Space.md),
          padding: const EdgeInsets.all(Space.md),
          decoration: BoxDecoration(color: c.surface1, borderRadius: BorderRadius.circular(Radii.sm)),
          child: SingleChildScrollView(scrollDirection: Axis.horizontal, child: Text(block.text, style: TextStyle(fontFamily: monoFamily, fontSize: 13, color: c.textPrimary))),
        );
      case BlockKind.divider:
        return const Padding(padding: EdgeInsets.symmetric(vertical: Space.md), child: Divider());
      case BlockKind.table:
        final columns = block.rows.fold<int>(0, (n, r) => r.length > n ? r.length : n);
        return Padding(
          padding: const EdgeInsets.only(bottom: Space.md),
          child: SingleChildScrollView(
            scrollDirection: Axis.horizontal,
            child: Table(
              defaultColumnWidth: const IntrinsicColumnWidth(),
              border: TableBorder.all(color: c.border),
              children: [
                for (var r = 0; r < block.rows.length; r++)
                  TableRow(
                    decoration: r == 0 ? BoxDecoration(color: c.surface1) : null,
                    children: [
                      for (var col = 0; col < columns; col++)
                        Padding(
                          padding: const EdgeInsets.symmetric(horizontal: Space.md, vertical: Space.sm),
                          child: ConstrainedBox(
                            constraints: const BoxConstraints(maxWidth: 220),
                            child: Text.rich(spans(context, col < block.rows[r].length ? block.rows[r][col] : '', context.text.bodyMedium!.copyWith(color: c.textPrimary, fontWeight: r == 0 ? FontWeight.w600 : null))),
                          ),
                        ),
                    ],
                  ),
              ],
            ),
          ),
        );
    }
  }
}

// ---------------------------------------------------------------- export

Uint8List? _readFont(String path) {
  try {
    return File(path).readAsBytesSync();
  } catch (_) {
    return null;
  }
}

/// Builds both files off the main thread with the phone's own Roboto (so more than Latin-1
/// prints), then offers the smaller first.
Future<List<ExportedFile>> exportBoth(StoredDocument doc) async {
  final markdown = doc.markdown;
  final title = doc.title;
  return Isolate.run(() async {
    final regular = _readFont('/system/fonts/Roboto-Regular.ttf');
    final bold = _readFont('/system/fonts/Roboto-Bold.ttf') ?? _readFont('/system/fonts/Roboto-Medium.ttf');
    final mono = _readFont('/system/fonts/DroidSansMono.ttf');
    final pdf = await buildPdf(
      markdown,
      regular: regular == null ? null : pw.Font.ttf(ByteData.sublistView(regular)),
      bold: bold == null ? null : pw.Font.ttf(ByteData.sublistView(bold)),
      mono: mono == null ? null : pw.Font.ttf(ByteData.sublistView(mono)),
    );
    final docx = buildDocx(markdown);
    return smallerFirst(
      ExportedFile(ExportFormat.pdf, pdf, fileNameFor(title, ExportFormat.pdf)),
      ExportedFile(ExportFormat.docx, docx, fileNameFor(title, ExportFormat.docx)),
    );
  });
}

String _size(int bytes) => bytes < 1024 ? '$bytes B' : (bytes < 1024 * 1024 ? '${(bytes / 1024).toStringAsFixed(0)} KB' : '${(bytes / 1048576).toStringAsFixed(1)} MB');

Future<void> showExportSheet(BuildContext context, StoredDocument doc) {
  // Once for the sheet, not again each time it is drawn.
  final files = exportBoth(doc);
  return showModalBottomSheet<void>(
    context: context,
    useSafeArea: true,
    isScrollControlled: true,
    builder: (context) => FutureBuilder<List<ExportedFile>>(
      future: files,
      builder: (context, snap) {
        final c = context.colors;
        return SingleChildScrollView(
          padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl),
          child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            Text('Share as', style: context.text.titleLarge),
            const SizedBox(height: Space.lg),
            if (snap.hasError)
              Text('Could not make the file.', style: TextStyle(color: c.danger))
            else if (!snap.hasData)
              const Padding(padding: EdgeInsets.all(Space.xl), child: Center(child: CircularProgressIndicator(strokeWidth: 2)))
            else
              Group(children: [
                for (var i = 0; i < snap.data!.length; i++)
                  ListTile(
                    leading: Icon(snap.data![i].format == ExportFormat.pdf ? Icons.picture_as_pdf_outlined : Icons.article_outlined, color: i == 0 ? c.accentText : c.textSecondary),
                    title: Text(snap.data![i].format == ExportFormat.pdf ? 'PDF' : 'Word document'),
                    subtitle: Text(i == 0 ? '${_size(snap.data![i].bytes.length)} · smaller' : _size(snap.data![i].bytes.length), style: TextStyle(fontFamily: monoFamily, fontSize: 12, color: c.textTertiary)),
                    trailing: const Icon(Icons.ios_share, size: 20),
                    onTap: () async {
                      final file = snap.data![i];
                      HapticFeedback.selectionClick();
                      Navigator.of(context).pop();
                      await SharePlus.instance.share(ShareParams(files: [XFile.fromData(file.bytes, mimeType: file.mimeType, name: file.fileName)], fileNameOverrides: [file.fileName]));
                    },
                  ),
              ]),
          ]),
        );
      },
    ),
  );
}
