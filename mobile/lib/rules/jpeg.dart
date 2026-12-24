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
