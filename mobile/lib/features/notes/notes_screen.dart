// Notes: the ones Thambi wrote on the Mac (sent with "Send to phone") and the ones written here.
// The reader remembers the block you were on, on every device, and exports PDF or Word.
import 'dart:io';
import 'dart:isolate';

import 'package:flutter/material.dart';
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

class NotesScreen extends ConsumerWidget {
  const NotesScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final docs = ref.watch(storeProvider).documents();
    final c = context.colors;
    return Scaffold(
      appBar: AppBar(title: const Text('Notes')),
      floatingActionButton: FloatingActionButton.extended(
        onPressed: () => context.push('/write'),
        backgroundColor: c.accent,
        foregroundColor: c.onAccent,
        icon: const Icon(Icons.edit_note),
        label: const Text('Write for me'),
      ),
      body: docs.isEmpty
          ? const Center(
              child: EmptyState(
                icon: Icons.description_outlined,
                title: 'No notes yet',
                body: 'Notes Thambi writes on your Mac show up here when you turn on Send to phone. Or let Thambi write one for you.',
              ),
            )
          : ListView(
              padding: const EdgeInsets.fromLTRB(Space.xl, Space.sm, Space.xl, 100),
              children: [
                Group(children: [
                  for (final d in docs)
                    ListTile(
                      contentPadding: const EdgeInsets.symmetric(horizontal: Space.lg, vertical: Space.xs),
                      title: Text(d.title, maxLines: 2, overflow: TextOverflow.ellipsis, style: context.text.titleMedium?.copyWith(fontSize: 15)),
                      subtitle: Text('${_when(d.updatedAt)} · ${d.minutesToRead} min read', style: context.text.bodyMedium),
                      onTap: () => context.push('/notes/${d.id}'),
                    ),
                ]),
              ],
            ),
    );
  }
}

String _when(String iso) {
  final t = DateTime.tryParse(iso)?.toLocal();
  if (t == null) return '';
  final now = DateTime.now();
  if (t.year == now.year && t.month == now.month && t.day == now.day) return DateFormat('HH:mm').format(t);
  return DateFormat(t.year == now.year ? 'd MMM' : 'd MMM y').format(t);
}

class ReaderScreen extends ConsumerStatefulWidget {
  const ReaderScreen({super.key, required this.id});
  final String id;
  @override
  ConsumerState<ReaderScreen> createState() => _ReaderScreenState();
}

class _ReaderScreenState extends ConsumerState<ReaderScreen> {
  final _scroll = ScrollController();
  List<GlobalKey> _keys = [];
  String? _builtFrom;
  bool _restored = false;

  @override
  void dispose() {
    // The spot is saved whenever scrolling stops, so nothing to do here.
    _scroll.dispose();
    super.dispose();
  }

  /// The first block whose bottom is below the top of the screen.
  int _currentBlock() {
    for (var i = 0; i < _keys.length; i++) {
      final box = _keys[i].currentContext?.findRenderObject() as RenderBox?;
      if (box == null || !box.attached) continue;
      final bottom = box.localToGlobal(Offset(0, box.size.height)).dy;
      if (bottom > kToolbarHeight + MediaQuery.of(context).padding.top + 8) return i;
    }
    return 0;
  }

  void _saveSpot() {
    if (!mounted || _keys.isEmpty) return;
    ref.read(storeProvider).setReadingPlace(widget.id, _currentBlock());
  }

  void _restore(int block) {
    if (_restored) return;
    _restored = true;
    if (block <= 0 || block >= _keys.length) return;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      final target = _keys[block].currentContext;
      if (target != null) Scrollable.ensureVisible(target, duration: Motion.of(context, Motion.slow), curve: Motion.ease);
    });
  }

  @override
  Widget build(BuildContext context) {
    final store = ref.watch(storeProvider);
    final doc = store.document(widget.id);
    if (doc == null) {
      return Scaffold(appBar: AppBar(), body: const Center(child: EmptyState(icon: Icons.description_outlined, title: 'Note not found', body: 'It may have been deleted on another device.')));
    }
    final blocks = parseBlocks(doc.markdown);
    if (_builtFrom != doc.markdown) {
      _builtFrom = doc.markdown;
      _keys = List.generate(blocks.length, (_) => GlobalKey());
    }
    final place = store.readingPlace(widget.id);
    _restore(place?.block ?? 0);
    return Scaffold(
      appBar: AppBar(actions: [
        IconButton(icon: const Icon(Icons.ios_share), tooltip: 'Export', onPressed: () => showExportSheet(context, doc)),
        PopupMenuButton<String>(
          onSelected: (v) async {
            if (v == 'delete') {
              final ok = await showDialog<bool>(
                context: context,
                builder: (context) => AlertDialog(
                  title: const Text('Delete this note?'),
                  content: const Text('It is removed from this phone and your Mac.'),
                  actions: [
                    TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Cancel')),
                    TextButton(onPressed: () => Navigator.pop(context, true), style: TextButton.styleFrom(foregroundColor: context.colors.danger), child: const Text('Delete')),
                  ],
                ),
              );
              if (ok == true) {
                store.remove('document', widget.id);
                store.remove('reading_pos', widget.id);
                // Opened from a link there is nothing behind it to go back to.
                if (context.mounted) context.canPop() ? context.pop() : context.go('/notes');
              }
            }
          },
          itemBuilder: (_) => const [PopupMenuItem(value: 'delete', child: Text('Delete'))],
        ),
      ]),
      body: NotificationListener<ScrollEndNotification>(
        onNotification: (_) {
          _saveSpot();
          return false;
        },
        child: SingleChildScrollView(
          controller: _scroll,
          padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xxl * 2),
          child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            for (var i = 0; i < blocks.length; i++) KeyedSubtree(key: _keys[i], child: BlockView(blocks[i])),
          ]),
        ),
      ),
    );
  }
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
            SizedBox(
              width: 24,
              child: Text(block.kind == BlockKind.bullet ? '•' : '${block.number}.', style: body.copyWith(color: c.textTertiary, fontFamily: block.kind == BlockKind.numbered ? monoFamily : null, fontSize: block.kind == BlockKind.numbered ? 14 : null)),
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
  return showModalBottomSheet<void>(
    context: context,
    useSafeArea: true,
    builder: (context) => FutureBuilder<List<ExportedFile>>(
      future: exportBoth(doc),
      builder: (context, snap) {
        final c = context.colors;
        return Padding(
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
