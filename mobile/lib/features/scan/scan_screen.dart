// "Scan into my library": photographs of notes or a whiteboard become one PDF in the library on the
// student's computer. The pages stay on this phone until they are sent or removed, also when Android
// closes the app in between, and what was sent is listed until the computer has taken it.
import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:image_picker/image_picker.dart' show ImageSource;
import 'package:intl/intl.dart';
import 'package:uuid/uuid.dart';

import '../../core/app_controller.dart';
import '../../core/local_store.dart';
import '../../core/pdf_drawings.dart';
import '../../core/phone_parts.dart';
import '../../core/picture_picker.dart';
import '../../core/pictures.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/ask_sample.dart';
import '../../rules/scan.dart';
import 'scan_intake.dart';

class ScanScreen extends ConsumerStatefulWidget {
  const ScanScreen({super.key});

  @override
  ConsumerState<ScanScreen> createState() => _ScanScreenState();
}

class _ScanScreenState extends ConsumerState<ScanScreen> {
  static const _savedName = 'scan.name', _savedSubject = 'scan.subject';

  late final AppController _app = ref.read(appProvider);
  late final LocalStore _store = _app.store;
  late final PicturePicker _picker = PicturePicker(_store, purpose: 'scan', longestSide: scanSide, maxBytes: maxScanPicture);
  final _name = TextEditingController();

  /// The same pages as in the store, which keeps them when the app is closed.
  List<DraftPage> _pages = const [];
  String _subject = '';

  /// What is being done, while pages are on their way.
  String? _progress;
  String? _notice;
  bool _cameraRefused = false;

  @override
  void initState() {
    super.initState();
    _pages = _store.scanDraft();
    final name = _pages.isEmpty ? '' : _store.meta(_savedName) ?? '';
    _name.text = name.isEmpty ? scanName(DateTime.now()) : name;
    _subject = _pages.isEmpty ? '' : _store.meta(_savedSubject) ?? '';
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) unawaited(_collect());
    });
  }

  @override
  void dispose() {
    _name.dispose();
    super.dispose();
  }

  /// What was shared into Thambi for the library, or taken just before Android closed the app.
  Future<void> _collect() async {
    final shared = ref.read(scanIntakeProvider).handOver();
    if (shared != null) {
      await _takeShared(shared);
      return;
    }
    final lost = await _picker.lost();
    if (lost != null) _keep(lost);
  }

  Future<void> _takeShared(SharedItem item) async {
    final room = maxScanPages - _pages.length;
    final (count, read) = switch (item) {
      SharedPictures pictures => (pictures.paths.length, (int i) => _bytesOf(pictures.paths[i])),
      SharedPdf pdf => (pdf.pages, PdfDrawings(pdf.path).large),
      _ => (0, (int _) => Future<Uint8List?>.value()),
    };
    final all = count > room ? room : count;
    var unreadable = 0;
    for (var i = 0; i < all; i++) {
      _show(i, all);
      final page = await _ready(await read(i));
      if (!mounted) return;
      if (page == null) {
        unreadable++;
      } else {
        _addPage(page);
      }
    }
    unawaited(PhoneShare.instance.clear());
    setState(() {
      _progress = null;
      _notice = [
        ?unreadableText(unreadable, all: all),
        if (count > all) 'One scan takes up to $maxScanPages pages, so the last ${count - all} were left out.',
      ].join(' ');
    });
  }

  static Future<Uint8List?> _bytesOf(String path) async {
    try {
      return await File(path).readAsBytes();
    } catch (_) {
      return null;
    }
  }

  static Future<Uint8List?> _ready(Uint8List? bytes) async =>
      bytes == null ? null : (await Pictures.prepare(bytes, longestSide: scanSide, maxBytes: maxScanPicture))?.jpeg;

  void _show(int done, int all) {
    if (mounted) setState(() => _progress = all == 1 ? 'Getting the page ready…' : 'Getting page ${done + 1} of $all ready…');
  }

  // ---- the pages

  void _addPage(Uint8List jpeg, {String? insteadOf}) {
    _store.putDraftPage(insteadOf ?? const Uuid().v4(), jpeg);
    _pages = _store.scanDraft();
    // The name and the subject belong to these pages.
    _store.setMeta(_savedName, _name.text);
    _store.setMeta(_savedSubject, _subject);
  }

  Future<void> _pick(ImageSource source, {String? insteadOf}) async {
    final room = insteadOf == null ? maxScanPages - _pages.length : 1;
    if (room <= 0 || _progress != null) return;
    setState(() {
      _progress = source == ImageSource.camera ? 'Waiting for the camera…' : 'Waiting for the gallery…';
      _notice = null;
      _cameraRefused = false;
    });
    _keep(await _picker.pick(source, limit: source == ImageSource.camera ? 1 : room, onProgress: _show), insteadOf: insteadOf);
  }

  void _keep(PickedPictures picked, {String? insteadOf}) {
    if (!mounted) return;
    for (final jpeg in picked.pictures.take(maxScanPages)) {
      _addPage(jpeg, insteadOf: insteadOf);
    }
    setState(() {
      _progress = null;
      _notice = picked.problem;
      _cameraRefused = picked.cameraRefused;
    });
  }

  void _remove(DraftPage page) {
    _store.removeDraftPage(page.id);
    setState(() => _pages = _store.scanDraft());
  }

  void _move(int from, int to) {
    final ids = [for (final page in _pages) page.id];
    ids.insert(to, ids.removeAt(from));
    _store.orderDraft(ids);
    setState(() => _pages = _store.scanDraft());
  }

  // ---- sending

  void _send() {
    final scan = const Uuid().v4().replaceAll('-', '');
    final title = cleanScanName(_name.text, DateTime.now());
    final bodies = <({String id, String body})>[];
    for (var i = 0; i < _pages.length; i++) {
      final body = encodeScanPage(scan: scan, page: i + 1, pages: _pages.length, title: title, subject: _subject, picture: base64Encode(_pages[i].jpeg));
      if (body == null) {
        setState(() => _notice = 'Page ${i + 1} is too large to send. Take it again.');
        return;
      }
      bodies.add((id: scanPageId(scan, i + 1), body: body));
    }
    _store.sendScan(bodies);
    _app.settings.scanExplained = true;
    _app.sync?.soon();
    HapticFeedback.lightImpact();
    setState(() {
      _pages = const [];
      _notice = null;
      _subject = '';
      _name.text = scanName(DateTime.now());
    });
  }

  Future<void> _takeBack(WaitingScan scan) async {
    final isSure = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        scrollable: true,
        title: const Text('Remove this scan?'),
        content: Text('"${scan.title}" is removed from this phone and from Thambi Cloud. If your computer has not taken it yet, it does not get it.'),
        actions: [
          TextButton(onPressed: () => Navigator.of(context).pop(false), child: const Text('Cancel')),
          TextButton(onPressed: () => Navigator.of(context).pop(true), style: TextButton.styleFrom(foregroundColor: context.colors.danger), child: const Text('Remove')),
        ],
      ),
    );
    if (isSure == true) _store.removeAll(scanKind, scan.ids);
  }

  // ---- the page

  @override
  Widget build(BuildContext context) {
    final app = ref.watch(appProvider), store = ref.watch(storeProvider), settings = ref.watch(settingsProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Scan into my library')),
      body: SafeArea(
        child: ReorderableListView.builder(
          padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl),
          buildDefaultDragHandles: false,
          onReorderItem: _move,
          header: _header(context, store, isExplained: settings.scanExplained),
          itemCount: _pages.length,
          itemBuilder: (context, i) => _PageRow(
            key: ValueKey(_pages[i].id),
            index: i,
            jpeg: _pages[i].jpeg,
            onAgain: _progress == null ? () => _pick(ImageSource.camera, insteadOf: _pages[i].id) : null,
            onRemove: _progress == null ? () => _remove(_pages[i]) : null,
          ),
          footer: ListenableBuilder(
            listenable: Listenable.merge([app.sync]),
            builder: (context, _) => _footer(context, app, store),
          ),
        ),
      ),
    );
  }

  Widget _header(BuildContext context, LocalStore store, {required bool isExplained}) {
    final c = context.colors;
    final subjects = {for (final exam in store.exams()) if (!isSample(exam.id)) exam.subject}.take(12).toList();
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Text('Photograph notes or a whiteboard. They reach the library on your computer as one PDF.', style: context.text.bodyMedium),
      if (!isExplained)
        Padding(
          padding: const EdgeInsets.only(top: Space.sm),
          child: Text('On the computer, Thambi has to be open, with your phone connected and "Send to my phone" switched on. Pages wait in Thambi Cloud for up to 14 days.', style: context.text.bodyMedium),
        ),
      const SectionLabel('Name'),
      TextField(
        controller: _name,
        maxLength: maxScanTitle,
        textCapitalization: TextCapitalization.sentences,
        decoration: const InputDecoration(hintText: 'Name of the scan', counterText: ''),
        onChanged: (name) => _store.setMeta(_savedName, name),
      ),
      if (subjects.isNotEmpty) ...[
        const SectionLabel('Subject, if it belongs to one'),
        Wrap(spacing: Space.sm, runSpacing: Space.xs, children: [
          for (final subject in subjects)
            ChoiceChip(
              label: Text(subject),
              selected: subject == _subject,
              selectedColor: c.accentSubtle,
              onSelected: (on) {
                setState(() => _subject = on ? subject : '');
                _store.setMeta(_savedSubject, _subject);
              },
            ),
        ]),
      ],
      SectionLabel(_pages.isEmpty ? 'Pages' : 'Pages, ${_pages.length} of up to $maxScanPages'),
    ]);
  }

  Widget _footer(BuildContext context, AppController app, LocalStore store) {
    final c = context.colors, small = context.text.bodyMedium;
    final notice = _notice, progress = _progress;
    final isSyncOn = app.settings.syncOn, isFull = _pages.length >= maxScanPages;
    final space = _pages.isEmpty
        ? null
        : spaceNote(bytes: _pages.fold(0, (sum, page) => sum + page.jpeg.length), used: app.sync?.usedBytes, limit: app.sync?.limitBytes);
    final waiting = store.scansWaiting();
    Widget line(Widget child) => Padding(padding: const EdgeInsets.only(top: Space.md), child: child);
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      const SizedBox(height: Space.sm),
      Row(children: [
        Expanded(
          child: OutlinedButton.icon(
            onPressed: progress != null || isFull ? null : () => _pick(ImageSource.camera),
            icon: const Icon(Icons.photo_camera_outlined),
            label: Text(_pages.isEmpty ? 'Camera' : 'Next page'),
          ),
        ),
        const SizedBox(width: Space.md),
        Expanded(
          child: OutlinedButton.icon(
            onPressed: progress != null || isFull ? null : () => _pick(ImageSource.gallery),
            icon: const Icon(Icons.photo_library_outlined),
            label: const Text('Gallery'),
          ),
        ),
      ]),
      if (progress != null) line(Semantics(liveRegion: true, child: Text(progress, style: small?.copyWith(color: c.cool)))),
      if (notice != null && notice.isNotEmpty) line(Semantics(liveRegion: true, child: Text(notice, style: small))),
      if (_cameraRefused) Align(alignment: Alignment.centerLeft, child: TextButton(onPressed: () => _pick(ImageSource.gallery), child: const Text('Open the gallery'))),
      if (!isSyncOn)
        line(Wrap(crossAxisAlignment: WrapCrossAlignment.center, spacing: Space.sm, children: [
          Text('Sync is off, so pages cannot reach your computer.', style: small),
          TextButton(onPressed: () => app.settings.syncOn = true, child: const Text('Turn on sync')),
        ])),
      if (space != null) line(Text(space.text, style: small?.copyWith(color: space.fits ? c.textSecondary : c.danger))),
      line(FilledButton(
        onPressed: _pages.isEmpty || progress != null || !isSyncOn || space?.fits == false ? null : _send,
        child: const Text('Send to my library'),
      )),
      if (waiting.isNotEmpty) ...[
        const SectionLabel('Waiting for your computer'),
        Group(children: [
          for (final scan in waiting) _WaitingRow(scan: scan, onRemove: () => _takeBack(scan), onAgain: () {
            store.sendAgain(scanKind, scan.ids);
            app.sync?.soon();
          }),
        ]),
        line(Text('They leave this list when your computer has taken them.', style: small)),
      ],
    ]);
  }
}

class _PageRow extends StatelessWidget {
  const _PageRow({super.key, required this.index, required this.jpeg, required this.onAgain, required this.onRemove});
  final int index;
  final Uint8List jpeg;
  final VoidCallback? onAgain;
  final VoidCallback? onRemove;

  @override
  Widget build(BuildContext context) {
    final c = context.colors, number = index + 1;
    return Material(
      color: c.background,
      child: Padding(
        padding: const EdgeInsets.symmetric(vertical: Space.xs),
        child: Row(children: [
          ClipRRect(
            borderRadius: BorderRadius.circular(Radii.sm),
            child: Image.memory(
              jpeg,
              width: 56,
              height: 74,
              cacheWidth: 168,
              fit: BoxFit.cover,
              gaplessPlayback: true,
              excludeFromSemantics: true,
              errorBuilder: (_, _, _) => SizedBox(width: 56, height: 74, child: ColoredBox(color: c.surface2)),
            ),
          ),
          const SizedBox(width: Space.md),
          Expanded(child: Text('Page $number', style: context.text.bodyLarge)),
          IconButton(icon: const Icon(Icons.replay), tooltip: 'Take page $number again', onPressed: onAgain),
          IconButton(icon: const Icon(Icons.close), tooltip: 'Remove page $number', onPressed: onRemove),
          ReorderableDragStartListener(
            index: index,
            child: Tooltip(message: 'Drag to move', child: SizedBox(width: 48, height: 48, child: Icon(Icons.drag_handle, color: c.textTertiary))),
          ),
        ]),
      ),
    );
  }
}

class _WaitingRow extends StatelessWidget {
  const _WaitingRow({required this.scan, required this.onRemove, required this.onAgain});
  final WaitingScan scan;
  final VoidCallback onRemove;
  final VoidCallback onAgain;

  @override
  Widget build(BuildContext context) {
    final since = scan.since?.toLocal();
    final facts = [scan.pages == 1 ? '1 page' : '${scan.pages} pages', if (since != null) DateFormat('d MMM, HH:mm').format(since), if (scan.subject.isNotEmpty) scan.subject].join(' · ');
    return ListTile(
      title: Text(scan.title, maxLines: 2, overflow: TextOverflow.ellipsis),
      subtitle: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(facts, style: context.text.bodyMedium),
        switch (scan.state) {
          PageState.sent => const SizedBox.shrink(),
          PageState.notSent => Text('Not sent yet. It goes when there is a connection.', style: context.text.bodyMedium),
          PageState.refused => Wrap(crossAxisAlignment: WrapCrossAlignment.center, spacing: Space.sm, children: [
              Text('Thambi Cloud did not take it. Your space there may be full.', style: context.text.bodyMedium?.copyWith(color: context.colors.danger)),
              TextButton(onPressed: onAgain, child: const Text('Send again')),
            ]),
        },
      ]),
      trailing: IconButton(icon: const Icon(Icons.delete_outline), tooltip: 'Remove', onPressed: onRemove),
    );
  }
}
