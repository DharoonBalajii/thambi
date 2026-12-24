// Pictures before they leave the phone: upright, small, and without the camera's notes.
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;
import 'package:thambi_phone/core/pictures.dart';
import 'package:thambi_phone/rules/jpeg.dart';

/// One block of a JPEG file: the marker, the length, then [data].
List<int> block(int marker, List<int> data) => [0xFF, marker, (data.length + 2) >> 8, (data.length + 2) & 0xFF, ...data];

/// What a phone writes when it is held upright: "turn this picture a quarter" (orientation 6),
/// followed by some words that stand in for the place and the phone's model.
List<int> cameraNotes() => block(0xE1, [
      ...ascii.encode('Exif'), 0, 0,
      ...ascii.encode('MM'), 0, 42, 0, 0, 0, 8, // big-endian, first list at byte 8
      0, 1, // one entry
      0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0, // orientation = 6
      0, 0, 0, 0,
      ...ascii.encode('GPS 13.0827 80.2707 PhoneModel'),
    ]);

Uint8List photo({int width = 40, int height = 20, bool notes = true}) {
  final plain = img.encodeJpg(img.Image(width: width, height: height));
  if (!notes) return plain;
  return Uint8List.fromList([...plain.sublist(0, 2), ...cameraNotes(), ...plain.sublist(2)]);
}

bool holds(Uint8List bytes, String word) => latin1.decode(bytes).contains(word);

void main() {
  group('the camera\'s notes', () {
    test('are removed, and the picture stays the same', () {
      final before = photo(), after = withoutMetadata(before);
      expect(holds(before, 'GPS'), isTrue);
      expect(holds(after, 'GPS'), isFalse);
      expect(holds(after, 'Exif'), isFalse);
      expect(after, withoutMetadata(photo(notes: false)));
      expect(img.decodeJpg(after)!.width, 40);
    });

    test('comments and later notes go too; colour and size blocks stay', () {
      final file = Uint8List.fromList([
        0xFF, 0xD8,
        ...block(0xE0, [1]), ...block(0xE2, [2]), ...block(0xED, [3]), ...block(0xEE, [4]), ...block(0xFE, [5]), 0xFF, ...block(0xDB, [6]), ...block(0xC0, [7]),
        0xFF, 0xDA, 0, 2, 9, 9, 0xFF, 0xD9,
      ]);
      expect(withoutMetadata(file), [
        0xFF, 0xD8,
        ...block(0xE0, [1]), ...block(0xEE, [4]), ...block(0xDB, [6]), ...block(0xC0, [7]),
        0xFF, 0xDA, 0, 2, 9, 9, 0xFF, 0xD9,
      ]);
    });

    test('a file that is not a whole JPEG is refused, never passed on', () {
      final whole = photo();
      for (final bad in [
        Uint8List(0),
        Uint8List.fromList(utf8.encode('hello there')),
        Uint8List.sublistView(whole, 0, 30),
        Uint8List.fromList([0xFF, 0xD8, 0xFF, 0xE1, 0, 1, 0, 0]),
        Uint8List.fromList([0xFF, 0xD8, 0xFF, 0xE1, 0xFF, 0xFF, 0, 0]),
      ]) {
        expect(() => withoutMetadata(bad), throwsFormatException);
      }
    });
  });

  group('a picture for a question', () {
    test('is turned upright and carries no notes', () async {
      final ready = await Pictures.prepare(photo());
      expect(ready, isNotNull);
      expect((ready!.width, ready.height), (20, 40));
      expect(holds(ready.jpeg, 'GPS'), isFalse);
      expect(holds(ready.jpeg, 'Exif'), isFalse);
    });

    test('is made smaller, never larger', () async {
      final wide = await Pictures.prepare(photo(width: 300, height: 100, notes: false), longestSide: 150);
      expect((wide!.width, wide.height), (150, 50));
      final tall = await Pictures.prepare(photo(width: 100, height: 300, notes: false), longestSide: 150);
      expect((tall!.width, tall.height), (50, 150));
      final small = await Pictures.prepare(photo(notes: false), longestSide: 150);
      expect((small!.width, small.height), (40, 20));
    });

    test('fits the size asked for, or says it cannot', () async {
      final noisy = img.Image(width: 400, height: 400);
      var seed = 7;
      for (final pixel in noisy) {
        seed = (seed * 1103515245 + 12345) & 0x7fffffff;
        pixel.setRgb(seed & 255, (seed >> 8) & 255, (seed >> 16) & 255);
      }
      final bytes = img.encodeJpg(noisy, quality: 95);
      final ready = await Pictures.prepare(bytes, maxBytes: bytes.length ~/ 4);
      expect(ready!.jpeg.length, lessThanOrEqualTo(bytes.length ~/ 4));
      expect(await Pictures.prepare(bytes, maxBytes: 100), isNull);
    });

    test('something that is not a picture gives nothing', () async {
      expect(await Pictures.prepare(Uint8List.fromList(utf8.encode('not a picture'))), isNull);
      expect(await Pictures.prepare(Uint8List(0)), isNull);
    });
  });
}
