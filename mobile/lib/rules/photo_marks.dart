// Marks on the photo of a question. When a picture goes along, Thambi may mark places on it, as on
// the computer's screen. Here is what Thambi is told about that, and how an answer is split into its
// words and its marks. A mark whose place or picture is not certain is left out: a place is never
// made up. No widgets in here, unit-tested.
import 'dart:typed_data';
import 'dart:ui' show Size;

import 'jpeg.dart';
import 'mark_shape.dart';
import 'mark_tags.dart';

/// Added to the instructions only when a picture goes along. The tags and what they mean are the
/// computer's (SpeechTimedTags.swift); the spotlight is left out, because a photo has nothing
/// around it to dim.
const marksSection = '''

Marking the picture:
When a place in the picture matters (a formula, a line, one step, one part of a diagram), mark it on the picture. Put the tag right after the sentence about that place. Coordinates are in pixels of the picture, from its top left corner, and a region goes from its top left to its bottom right corner:
[MARK:highlight:x1,y1,x2,y2:label] a see-through band over text.
[MARK:underline:x1,y1,x2,y2:label] a line under text, from its left end to its right end.
[MARK:box:x1,y1,x2,y2:label] a box around a region.
[MARK:circle:x,y,r:label] a circle around something small, centre and radius.
[MARK:bracket:x1,y1,x2,y2:label] a bracket beside several lines.
[MARK:arrow:x1,y1,x2,y2:label] an arrow from the first point to the second, to connect two things.
[MARK:number:x,y:label] a numbered badge beside something, for steps in order. The app counts by itself and writes (1), (2) in your answer where the tag stands, so never write the number.
[MARK:tick:x,y] and [MARK:cross:x,y] beside what is right or wrong, only when checking the student's own work.
The label is one to three words and may be left out. At most eight marks in an answer, and none when nothing has to be shown. Mark only what is visible in the picture. When there are several pictures, end each tag with the number of its picture: [MARK:box:x1,y1,x2,y2:label:screen2] is on the second one.
''';

/// How large the pictures are, for the question that goes with them.
String picturesNote(List<Size> sizes) {
  String size(Size s) => '${s.width.round()} by ${s.height.round()} pixels';
  if (sizes.length == 1) return '(The picture is ${size(sizes.single)}.)';
  return '(The pictures, in the order they were shown: ${[for (final (i, s) in sizes.indexed) '${i + 1} is ${size(s)}'].join(', ')}.)';
}

/// A picture as it was sent.
class SentPicture {
  const SentPicture(this.jpeg, this.size);
  final Uint8List jpeg;
  final Size size;

  /// Null when the size of one of them cannot be read. Then nothing can be marked.
  static List<SentPicture>? all(Iterable<Uint8List> pictures) {
    final all = <SentPicture>[];
    for (final jpeg in pictures) {
      final size = jpegSize(jpeg);
      if (size == null) return null;
      all.add(SentPicture(jpeg, Size(size.width.toDouble(), size.height.toDouble())));
    }
    return all;
  }
}

class PhotoMark {
  const PhotoMark(this.tag, {required this.picture, this.number});
  final MarkTag tag;

  /// Its picture, counted from 0.
  final int picture;

  /// Counted by the app for a number mark. Null for every other kind.
  final int? number;

  /// What a screen reader says: the label, and what kind of mark it is when that says something.
  String get name => switch (tag.kind) {
        MarkKind.number => 'number $number ${tag.label}'.trimRight(),
        MarkKind.tick || MarkKind.cross => '${tag.kind.name} ${tag.label}'.trimRight(),
        _ => tag.label.isEmpty ? tag.kind.name : tag.label,
      };
}

/// "3 marks on the photo: title, formula, result"
String marksInWords(List<PhotoMark> marks) => '${marks.length == 1 ? '1 mark' : '${marks.length} marks'} on the photo: ${[for (final mark in marks) mark.name].join(', ')}';

/// An answer, split into its words and its marks. Tags are never in the words.
class MarkedAnswer {
  const MarkedAnswer._(this.text, this.plain, this.marks);
  static const empty = MarkedAnswer._('', '', []);

  /// [pictures] are the sizes of the pictures the answer is about, oldest first; the last
  /// [newPictures] of them came with the question itself.
  factory MarkedAnswer.read(String written, {List<Size> pictures = const [], int newPictures = 0, bool isWriting = false}) {
    final marks = <PhotoMark>[];
    var numbers = 0;
    final text = takeMarks(written, (tag) {
      final picture = _pictureOf(tag, pictures.length, newPictures);
      if (picture == null || !_canBeDrawn(tag, pictures[picture])) return '';
      final before = marks.indexWhere((mark) => mark.picture == picture && _isSamePlace(mark.tag, tag));
      if (before < 0) marks.add(PhotoMark(tag, picture: picture, number: tag.kind == MarkKind.number ? ++numbers : null));
      final number = marks[before < 0 ? marks.length - 1 : before].number;
      return number == null ? '' : '($number)';
    }, isWriting: isWriting);
    return MarkedAnswer._(text, numbers == 0 ? text : takeMarks(written, (_) => '', isWriting: isWriting), marks);
  }

  /// The words as they stand next to the photo: "(1)" where the mark with that number belongs.
  final String text;

  /// The words alone, for everywhere the photo is not: a note, the clipboard, reading aloud.
  final String plain;
  final List<PhotoMark> marks;

  /// The picture a tag names, or the only one it can mean.
  static int? _pictureOf(MarkTag tag, int count, int newPictures) {
    if (count <= 1) return count == 1 ? 0 : null;
    final said = tag.screen;
    if (said != null) return said >= 1 && said <= count ? said - 1 : null;
    return newPictures == 1 ? count - 1 : null;
  }

  static bool _canBeDrawn(MarkTag tag, Size picture) => tag.kind != MarkKind.spotlight && PlacedMark.of(tag, picture: picture, screen: picture).marksSomething;

  /// Thambi came back to a mark that is already there: the same kind, every number within 12 pixels.
  static bool _isSamePlace(MarkTag one, MarkTag other) {
    if (one.kind != other.kind) return false;
    for (var i = 0; i < one.numbers.length; i++) {
      if ((one.numbers[i] - other.numbers[i]).abs() > 12) return false;
    }
    return true;
  }
}
