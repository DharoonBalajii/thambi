// What a camera writes next to a photo: the place, the time, the phone's model, sometimes a small
// second copy of the picture. None of it helps to read a page, so it never leaves the phone.
import 'dart:typed_data';

/// [jpeg] without those blocks. The picture itself is copied as it is. Throws a [FormatException]
/// when the file is not a whole JPEG, so nothing unchecked is ever sent by mistake.
Uint8List withoutMetadata(Uint8List jpeg) {
  if (jpeg.length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8) throw const FormatException('not a JPEG');
  final out = BytesBuilder()..add(Uint8List.sublistView(jpeg, 0, 2));
  var at = 2;
  while (at + 4 <= jpeg.length) {
    if (jpeg[at] != 0xFF) throw const FormatException('damaged JPEG');
    final marker = jpeg[at + 1];
    if (marker == 0xFF) {
      at++; // padding between blocks
      continue;
    }
    if (marker == 0xDA) {
      // The picture data starts here and runs to the end.
      out.add(Uint8List.sublistView(jpeg, at));
      return out.takeBytes();
    }
    final end = at + 2 + (jpeg[at + 2] << 8 | jpeg[at + 3]);
    if (end < at + 4 || end > jpeg.length) throw const FormatException('damaged JPEG');
    // APP1 to APP15 hold the camera's notes, 0xFE a comment. APP14 says how the colours are stored.
    final isNote = marker == 0xFE || (marker >= 0xE1 && marker <= 0xEF && marker != 0xEE);
    if (!isNote) out.add(Uint8List.sublistView(jpeg, at, end));
    at = end;
  }
  throw const FormatException('damaged JPEG');
}

/// How large the picture in [jpeg] is, in pixels, or null when that cannot be read.
({int width, int height})? jpegSize(Uint8List jpeg) {
  if (jpeg.length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8) return null;
  var at = 2;
  while (at + 9 <= jpeg.length && jpeg[at] == 0xFF) {
    final marker = jpeg[at + 1];
    if (marker == 0xFF) {
      at++; // padding between blocks
      continue;
    }
    // The picture data starts here: the size should have come before it.
    if (marker == 0xDA) return null;
    // 0xC0 to 0xCF describe the picture, except the three that hold tables.
    if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC) {
      final height = jpeg[at + 5] << 8 | jpeg[at + 6], width = jpeg[at + 7] << 8 | jpeg[at + 8];
      return width > 0 && height > 0 ? (width: width, height: height) : null;
    }
    final length = jpeg[at + 2] << 8 | jpeg[at + 3];
    if (length < 2) return null;
    at += 2 + length;
  }
  return null;
}
