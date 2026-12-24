// Photos and screenshots before they leave the phone: turned upright, made small, and without what
// the camera wrote next to them. The copies the picker leaves behind are deleted after reading.
import 'dart:io';
import 'dart:isolate';
import 'dart:math';

import 'package:flutter/foundation.dart';
import 'package:image/image.dart' as img;
import 'package:image_picker/image_picker.dart';
import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';

import '../rules/jpeg.dart';

/// A picture ready to be sent: a JPEG with nothing in it but the picture.
class ReadyPicture {
  const ReadyPicture(this.jpeg, this.width, this.height);
  final Uint8List jpeg;
  final int width;
  final int height;
}

class Pictures {
  /// Off in widget tests: their clock does not wait for work in another isolate.
  @visibleForTesting
  static bool inBackground = true;

  /// Longest side of a picture in a question: enough to read a page, and cheap.
  static const questionSide = 1152;

  /// Null when [bytes] are not a picture Thambi can read. With [maxBytes] the picture is made
  /// smaller until it fits.
  static Future<ReadyPicture?> prepare(Uint8List bytes, {int longestSide = questionSide, int quality = 80, int? maxBytes}) async {
    if (!inBackground) return _prepare(bytes, longestSide, quality, maxBytes);
    return Isolate.run(() => _prepare(bytes, longestSide, quality, maxBytes));
  }

  static ReadyPicture? _prepare(Uint8List bytes, int longestSide, int quality, int? maxBytes) {
    try {
      final decoded = img.decodeImage(bytes);
      if (decoded == null) return null;
      var picture = img.bakeOrientation(decoded);
      var side = longestSide;
      // At most eight tries: each one is about a fifth smaller.
      for (var tries = 0; tries < 8; tries++) {
        picture = _fit(picture, side);
        final jpeg = withoutMetadata(img.encodeJpg(picture, quality: quality));
        if (maxBytes == null || jpeg.length <= maxBytes) return ReadyPicture(jpeg, picture.width, picture.height);
        if (quality > 60) {
          quality -= 10;
        } else {
          side = (max(picture.width, picture.height) * 0.85).round();
        }
      }
      return null;
    } catch (_) {
      return null;
    }
  }

  static img.Image _fit(img.Image picture, int side) {
    if (max(picture.width, picture.height) <= side) return picture;
    return picture.width >= picture.height
        ? img.copyResize(picture, width: side, interpolation: img.Interpolation.average)
        : img.copyResize(picture, height: side, interpolation: img.Interpolation.average);
  }

  /// The bytes of a picture the student picked or took. The picker's own copies are then deleted;
  /// the picture in the student's gallery is never touched.
  static Future<Uint8List> read(XFile picked) async {
    final bytes = await picked.readAsBytes();
    await forgetPicked();
    return bytes;
  }

  static final _pickerFolder = RegExp(r'^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$', caseSensitive: false);
  static const _pictureTypes = {'.jpg', '.jpeg', '.png', '.webp', '.heic', '.gif'};

  /// Deletes pictures the picker left in the app's own cache folder.
  static Future<void> forgetPicked() async {
    try {
      final cache = await getTemporaryDirectory();
      await for (final entry in cache.list(followLinks: false)) {
        final name = p.basename(entry.path);
        final isPicked = entry is Directory ? _pickerFolder.hasMatch(name) : entry is File && _pictureTypes.contains(p.extension(name).toLowerCase());
        if (isPicked) await entry.delete(recursive: true);
      }
    } catch (_) {
      // No cache folder (tests), or a file still in use: Android empties the folder by itself too.
    }
  }
}
