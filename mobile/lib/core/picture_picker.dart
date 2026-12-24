// Asks for photographs, from the camera or the gallery, and gets each one ready to leave the phone.
// Android may close Thambi while the camera is open; what was taken meanwhile is picked up when the
// same page opens again.
import 'dart:async';

import 'package:flutter/services.dart';
import 'package:image_picker/image_picker.dart';

import 'local_store.dart';
import 'pictures.dart';

/// What came of asking for a picture. Nothing at all when the student changed their mind.
class PickedPictures {
  const PickedPictures(this.pictures, {this.problem, this.cameraRefused = false});

  /// JPEG files that hold only the picture.
  final List<Uint8List> pictures;

  /// A sentence for the student, or null.
  final String? problem;

  /// The camera is not allowed: offer the gallery instead.
  final bool cameraRefused;
}

class PicturePicker {
  const PicturePicker(this._store, {required this.purpose, this.longestSide = Pictures.questionSide, required this.maxBytes});
  final LocalStore _store;

  /// The page that asks, one word: a picture taken for one page never turns up on another.
  final String purpose;
  final int longestSide;
  final int maxBytes;

  static const _openFor = 'pickingFor';

  /// The phone makes a first, quick reduction. It also turns the HEIC photos of newer phones into
  /// JPEG, which the careful second step (Pictures) can read.
  static const _firstSide = 2048.0;
  static const _firstQuality = 90;

  /// One photograph, or up to [limit] pictures from the gallery.
  Future<PickedPictures> pick(ImageSource source, {int limit = 1, void Function(int done, int all)? onProgress}) async {
    _store.setMeta(_openFor, purpose);
    try {
      final picker = ImagePicker();
      final List<XFile> files;
      if (source == ImageSource.gallery && limit > 1) {
        files = await picker.pickMultiImage(maxWidth: _firstSide, maxHeight: _firstSide, imageQuality: _firstQuality, limit: limit);
      } else {
        final one = await picker.pickImage(source: source, maxWidth: _firstSide, maxHeight: _firstSide, imageQuality: _firstQuality);
        files = [?one];
      }
      return await _ready(files.take(limit).toList(), onProgress);
    } on PlatformException catch (e) {
      if (e.code == 'camera_access_denied') {
        return const PickedPictures([], cameraRefused: true, problem: 'Thambi may not use the camera. Allow it in Android\'s settings, under Apps, Thambi, Permissions. Or choose a picture from your gallery.');
      }
      return _notOpened(source);
    } catch (_) {
      return _notOpened(source);
    } finally {
      _store.setMeta(_openFor, '');
    }
  }

  static PickedPictures _notOpened(ImageSource source) =>
      PickedPictures(const [], problem: source == ImageSource.camera ? 'The camera did not open. Try again, or choose a picture from your gallery.' : 'The gallery did not open. Try again.');

  /// What was taken for this page just before Android closed the app. Null when there is nothing.
  Future<PickedPictures?> lost() async {
    if (_store.meta(_openFor) != purpose) return null;
    _store.setMeta(_openFor, '');
    try {
      final response = await ImagePicker().retrieveLostData();
      final one = response.file;
      final files = response.files ?? [?one];
      return files.isEmpty ? null : await _ready(files, null);
    } catch (_) {
      return null;
    }
  }

  Future<PickedPictures> _ready(List<XFile> files, void Function(int done, int all)? onProgress) async {
    final pictures = <Uint8List>[];
    for (var i = 0; i < files.length; i++) {
      onProgress?.call(i, files.length);
      final ready = await _one(files[i]);
      if (ready != null) pictures.add(ready);
    }
    // Only now: the copies of the others would go with the first one.
    if (files.isNotEmpty) unawaited(Pictures.forgetPicked());
    return PickedPictures(pictures, problem: unreadableText(files.length - pictures.length, all: files.length));
  }

  Future<Uint8List?> _one(XFile file) async {
    try {
      return (await Pictures.prepare(await file.readAsBytes(), longestSide: longestSide, maxBytes: maxBytes))?.jpeg;
    } catch (_) {
      return null;
    }
  }
}

/// What the student reads when [count] of their pictures could not be used.
String? unreadableText(int count, {required int all}) => switch (count) {
      0 => null,
      _ when all == 1 => 'Thambi cannot read this picture. Try another one.',
      1 => 'One picture could not be read, so it was left out.',
      _ => '$count pictures could not be read, so they were left out.',
    };
