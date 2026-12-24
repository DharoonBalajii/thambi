// What another app shared into Thambi, shown before anything happens with it. The student chooses:
// ask about it, keep it, or not now. Nothing here sends by itself.
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../../core/pdf_drawings.dart';
import '../../core/phone_parts.dart';
import '../../core/picture_picker.dart' show unreadableText;
import '../../core/pictures.dart';
import '../../design/tokens.dart';
import '../../rules/ask_history.dart' show maxPicturesPerRequest, shortened;
import '../../rules/scan.dart' show maxScanPages;
import 'ask_answer.dart' show AskThumb;

/// Four of these fit in one question with room to spare: a request may be 3 MB.
const questionPictureBytes = 450 * 1024;

/// Android cuts a longer text (SharePart.kt).
const _maxSharedText = 20000;

/// Pages of one PDF in one question. More would cost the student's pictures for the day.
const _maxAskPages = 3;

class SharedPanel extends StatefulWidget {
  const SharedPanel({super.key, required this.item, required this.onAskText, required this.onAskPictures, required this.onSaveNote, required this.onScan, required this.onDismiss});
  final SharedItem item;
  final ValueChanged<String> onAskText;

  /// The pictures, ready to be sent, and a sentence when some could not be read.
  final void Function(List<Uint8List> pictures, String? problem) onAskPictures;
  final ValueChanged<String> onSaveNote;
  final VoidCallback onScan;
  final VoidCallback onDismiss;

  @override
  State<SharedPanel> createState() => _SharedPanelState();
}

class _SharedPanelState extends State<SharedPanel> {
  PdfDrawings? _drawings;
  final _chosen = <int>{};
  bool _isBusy = false;
  String? _problem;

  @override
  void initState() {
    super.initState();
    final item = widget.item;
    if (item is SharedPdf && item.pages > 0) {
      _drawings = PdfDrawings(item.path);
      if (item.pages == 1) _chosen.add(0);
    }
  }

  void _toggle(int page) => setState(() {
        if (!_chosen.remove(page) && _chosen.length < _maxAskPages) _chosen.add(page);
      });

  /// Reads each picture in turn, makes it small, and hands them over.
  Future<void> _askAbout(int count, Future<Uint8List?> Function(int index) read) async {
    setState(() {
      _isBusy = true;
      _problem = null;
    });
    final ready = <Uint8List>[];
    for (var i = 0; i < count; i++) {
      final picture = await _ready(read, i);
      if (!mounted) return;
      if (picture != null) ready.add(picture);
    }
    final problem = unreadableText(count - ready.length, all: count);
    if (ready.isNotEmpty) {
      widget.onAskPictures(ready, problem);
    } else {
      setState(() {
        _isBusy = false;
        _problem = problem;
      });
    }
  }

  static Future<Uint8List?> _ready(Future<Uint8List?> Function(int index) read, int index) async {
    try {
      final bytes = await read(index);
      return bytes == null ? null : (await Pictures.prepare(bytes, maxBytes: questionPictureBytes))?.jpeg;
    } catch (_) {
      return null;
    }
  }

  @override
  Widget build(BuildContext context) => switch (widget.item) {
        SharedText item => _panel(
            title: 'Text from another app',
            text: item.text.length >= _maxSharedText ? 'The text was long. Thambi took the first 20,000 characters.' : null,
            content: SliverToBoxAdapter(child: Text(shortened(item.text, 1500), style: context.text.bodyLarge)),
            ask: 'Ask about it',
            onAsk: () => widget.onAskText(item.text),
            others: [('Save as a note', () => widget.onSaveNote(item.text))],
          ),
        SharedPictures(:final paths) => _panel(
            title: paths.length == 1 ? 'A picture from another app' : '${paths.length} pictures from another app',
            text: paths.length > maxPicturesPerRequest ? 'One question takes up to $maxPicturesPerRequest, so the first $maxPicturesPerRequest go along.' : null,
            content: SliverToBoxAdapter(
              child: Wrap(spacing: Space.sm, runSpacing: Space.sm, children: [
                for (final path in paths)
                  ClipRRect(
                    borderRadius: BorderRadius.circular(Radii.sm),
                    child: Image.file(File(path), width: 104, height: 104, cacheWidth: 320, fit: BoxFit.cover, semanticLabel: 'Shared picture', errorBuilder: (_, _, _) => const SizedBox(width: 104, height: 104, child: Icon(Icons.image_outlined))),
                  ),
              ]),
            ),
            ask: paths.length == 1 ? 'Ask about it' : 'Ask about them',
            onAsk: () => _askAbout(paths.length.clamp(0, maxPicturesPerRequest), (i) => File(paths[i]).readAsBytes()),
            others: [('Scan into my library', widget.onScan)],
          ),
        SharedPdf item when item.pages <= 0 => _panel(title: 'Thambi cannot open this PDF', text: 'It may be locked with a password, or damaged.'),
        SharedPdf item => _pdf(item.pages, _drawings!),
        SharedUnreadable _ => _panel(title: 'Thambi cannot read this', text: 'Share text, pictures or a PDF.'),
      };

  Widget _pdf(int pages, PdfDrawings drawings) => _panel(
        title: pages == 1 ? 'PDF, 1 page' : 'PDF, $pages pages',
        text: [
          if (pages > 1) 'Choose up to $_maxAskPages pages to ask about.',
          if (pages > maxScanPages) 'Your library gets the first $maxScanPages pages.',
        ].join(' '),
        content: SliverGrid.builder(
          gridDelegate: const SliverGridDelegateWithMaxCrossAxisExtent(maxCrossAxisExtent: 130, mainAxisSpacing: Space.md, crossAxisSpacing: Space.md, childAspectRatio: 0.72),
          itemCount: pages,
          itemBuilder: (_, page) => _PageTile(key: ValueKey(page), drawings: drawings, page: page, isChosen: _chosen.contains(page), onTap: _isBusy ? null : () => _toggle(page)),
        ),
        ask: _chosen.isEmpty ? 'Choose a page to ask about' : (_chosen.length == 1 ? 'Ask about 1 page' : 'Ask about ${_chosen.length} pages'),
        onAsk: _chosen.isEmpty
            ? null
            : () {
                final pages = _chosen.toList()..sort();
                _askAbout(pages.length, (i) => drawings.large(pages[i]));
              },
        others: [('Scan into my library', widget.onScan)],
      );

  /// [ask] is left out for something nobody can ask about.
  Widget _panel({required String title, String? text, Widget? content, String? ask, VoidCallback? onAsk, List<(String, VoidCallback)> others = const []}) {
    final c = context.colors, problem = _problem;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Expanded(
        child: CustomScrollView(slivers: [
          SliverPadding(
            padding: const EdgeInsets.fromLTRB(Space.xl, Space.md, Space.xl, Space.lg),
            sliver: SliverList.list(children: [
              Text(title, style: context.text.titleLarge),
              if (text != null && text.isNotEmpty) Padding(padding: const EdgeInsets.only(top: Space.xs), child: Text(text, style: context.text.bodyMedium)),
              if (ask != null) Padding(padding: const EdgeInsets.only(top: Space.xs), child: Text('Nothing is asked until you press send.', style: context.text.bodyMedium)),
            ]),
          ),
          if (content != null) SliverPadding(padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl), sliver: content),
        ]),
      ),
      Padding(
        padding: const EdgeInsets.fromLTRB(Space.xl, Space.sm, Space.xl, Space.md),
        child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          if (problem != null)
            Padding(padding: const EdgeInsets.only(bottom: Space.md), child: Semantics(liveRegion: true, child: Text(problem, style: TextStyle(color: c.danger)))),
          if (ask != null) ...[
            FilledButton(onPressed: _isBusy ? null : onAsk, child: Text(_isBusy ? 'Getting it ready…' : ask, textAlign: TextAlign.center)),
            for (final (label, action) in others) ...[
              const SizedBox(height: Space.sm),
              OutlinedButton(onPressed: _isBusy ? null : action, child: Text(label, textAlign: TextAlign.center)),
            ],
          ],
          const SizedBox(height: Space.xs),
          TextButton(style: TextButton.styleFrom(minimumSize: const Size(48, 48)), onPressed: widget.onDismiss, child: Text(ask == null ? 'Close' : 'Not now')),
        ]),
      ),
    ]);
  }
}

/// One page of the PDF, drawn when it comes on screen.
class _PageTile extends StatefulWidget {
  const _PageTile({super.key, required this.drawings, required this.page, required this.isChosen, required this.onTap});
  final PdfDrawings drawings;
  final int page;
  final bool isChosen;
  final VoidCallback? onTap;

  @override
  State<_PageTile> createState() => _PageTileState();
}

class _PageTileState extends State<_PageTile> {
  late final Future<Uint8List?> _drawing = widget.drawings.small(widget.page, isWanted: () => mounted);

  @override
  Widget build(BuildContext context) {
    final c = context.colors, number = widget.page + 1;
    return Semantics(
      button: true,
      selected: widget.isChosen,
      enabled: widget.onTap != null,
      label: 'Page $number',
      onTap: widget.onTap,
      excludeSemantics: true,
      child: Material(
        color: widget.isChosen ? c.accentSubtle : c.surface1,
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(Radii.sm), side: BorderSide(color: widget.isChosen ? c.accent : c.border, width: widget.isChosen ? 2 : 1)),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: widget.onTap,
          child: Column(children: [
            Expanded(
              child: Padding(
                padding: const EdgeInsets.all(Space.xs),
                child: FutureBuilder<Uint8List?>(
                  future: _drawing,
                  builder: (context, snap) {
                    final drawing = snap.data;
                    return drawing == null ? const SizedBox.expand() : Image.memory(drawing, fit: BoxFit.contain, errorBuilder: (_, _, _) => const SizedBox.expand());
                  },
                ),
              ),
            ),
            Padding(
              padding: const EdgeInsets.symmetric(vertical: Space.xs),
              child: Text('$number', maxLines: 1, style: TextStyle(fontFamily: monoFamily, fontSize: 12, color: widget.isChosen ? c.accentText : c.textSecondary)),
            ),
          ]),
        ),
      ),
    );
  }
}

/// The pictures that will go with the next question, each with a way to take it out.
class AttachedPictures extends StatelessWidget {
  const AttachedPictures({super.key, required this.pictures, required this.onChanged});
  final List<Uint8List> pictures;
  final ValueChanged<List<Uint8List>> onChanged;

  @override
  Widget build(BuildContext context) => Wrap(spacing: Space.sm, runSpacing: Space.sm, children: [
        for (final picture in pictures)
          Row(mainAxisSize: MainAxisSize.min, children: [
            AskThumb(picture, size: 56, label: 'Picture that goes with the question'),
            IconButton(
              icon: const Icon(Icons.close),
              tooltip: 'Remove the picture',
              onPressed: () => onChanged([for (final p in pictures) if (!identical(p, picture)) p]),
            ),
          ]),
      ]);
}
