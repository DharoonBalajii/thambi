// Pages of a PDF that was shared into Thambi, drawn by Android as pictures (SharePart.kt). One page
// at a time: a small and a large drawing of the same page use the same file.
import 'dart:io';

import 'package:flutter/services.dart';

import 'phone_parts.dart';

class PdfDrawings {
  PdfDrawings(this.path);
  final String path;

  static const _smallWidth = 240;
  static const _largeWidth = 1400;

  /// Small drawings stay in memory, so scrolling back does not draw them again.
  final _small = <int, Uint8List>{};
  Future<void> _last = Future.value();

  /// A page (from 0) for the list to choose from. By the time it is its turn the page may have been
  /// scrolled away: then [isWanted] says no, and nothing is drawn.
  Future<Uint8List?> small(int page, {required bool Function() isWanted}) async {
    final known = _small[page];
    if (known != null) return known;
    final drawn = await _draw(page, _smallWidth, isWanted);
    if (drawn != null) _small[page] = drawn;
    return drawn;
  }

  /// A page large enough to read. Null when it could not be drawn.
  Future<Uint8List?> large(int page) => _draw(page, _largeWidth, () => true);

  Future<Uint8List?> _draw(int page, int width, bool Function() isWanted) {
    final drawing = _last.then<Uint8List?>((_) async {
      if (!isWanted()) return null;
      try {
        final files = await PhoneShare.instance.pdfPages(path, from: page, count: 1, width: width);
        return files.isEmpty ? null : await File(files.first).readAsBytes();
      } catch (_) {
        return null;
      }
    });
    _last = drawing;
    return drawing;
  }
}
