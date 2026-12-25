// Marks on the photo of a question: which of them are taken, how they are counted, and that nothing
// of a tag is ever left in the words.
import 'dart:typed_data';
import 'dart:ui' show Rect, Size;

import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;
import 'package:thambi_phone/rules/answer_format.dart';
import 'package:thambi_phone/rules/answer_language.dart';
import 'package:thambi_phone/rules/ask_note.dart';
import 'package:thambi_phone/rules/ask_prompt.dart';
import 'package:thambi_phone/rules/jpeg.dart';
import 'package:thambi_phone/rules/mark_shape.dart';
import 'package:thambi_phone/rules/mark_tags.dart';
import 'package:thambi_phone/rules/photo_marks.dart';

const _photo = Size(1152, 864);

MarkedAnswer read(String written, {List<Size> pictures = const [_photo], int newPictures = 1, bool isWriting = false}) =>
    MarkedAnswer.read(written, pictures: pictures, newPictures: newPictures, isWriting: isWriting);

void main() {
  group('the words', () {
    test('a number stands where its mark belongs, and only next to the photo', () {
      final answer = read('The lexer reads. [MARK:number:100,100:lexer] Then the **parser**. [MARK:number:100,300] Done.');
      expect(answer.text, 'The lexer reads (1). Then the **parser** (2). Done.');
      expect(answer.plain, 'The lexer reads. Then the **parser**. Done.');
      expect([for (final m in answer.marks) m.number], [1, 2]);
    });

    test('lists, paragraphs and lines stay as they were', () {
      expect(read('1. Lexer [MARK:number:100,100]\n2. Parser [MARK:box:10,10,90,90:parser]\n- end').text, '1. Lexer (1)\n2. Parser\n- end');
      expect(read('1. [MARK:number:100,100] Lexer').text, '1. (1) Lexer');
      expect(read('One.\n[MARK:tick:10,10]\n- two').text, 'One.\n- two');
      expect(read('  - inner [MARK:box:10,10,90,90]\n  - next').text, '  - inner\n  - next');
      expect(read('சூத்திரம். [MARK:number:100,100:x] அடுத்து').text, 'சூத்திரம் (1). அடுத்து');
      expect(read('[MARK:highlight:10,10,90,90:key]').text, isEmpty);
    });

    test('a tag that is still arriving is held back', () {
      const whole = 'The title. [MARK:box:10,10,90,90:the title] Then the rest.';
      for (var end = 0; end <= whole.length; end++) {
        final sofar = read(whole.substring(0, end), isWriting: true);
        expect(sofar.text, isNot(contains('[')), reason: whole.substring(0, end));
        expect('The title. Then the rest.', startsWith(sofar.text.trimRight()), reason: whole.substring(0, end));
      }
      expect(read('See [note', isWriting: true).text, 'See [note', reason: 'not every bracket is a tag');
      expect(read('a[i] is', isWriting: true).text, 'a[i] is');
    });

    test('an answer that was stopped inside a tag shows nothing of it', () {
      for (final whole in ['The title. [MARK:box:10,10,90,90:', 'The title. [STEP: 1']) {
        for (var end = 11; end <= whole.length; end++) {
          expect(read(whole.substring(0, end)).text.trimRight(), 'The title.', reason: whole.substring(0, end));
        }
      }
    });

    test('with no picture a tag disappears, and nothing is counted', () {
      final answer = read('One. [MARK:number:100,100:x] Two. [MARK:box:10,10,90,90]', pictures: const [], newPictures: 0);
      expect((answer.text, answer.plain, answer.marks.length), ('One. Two.', 'One. Two.', 0));
    });
  });

  group('the marks', () {
    test('at most twelve, and none that is not exactly right', () {
      expect(read([for (var i = 0; i < 20; i++) 'x [MARK:number:${i * 50},10]'].join(' ')).marks, hasLength(maxMarks));
      for (final tag in ['box:1,2,3', 'box:1,2,3,4,5', 'box:-1,2,30,40', 'box:1,2,3,99999', 'box:a,b,c,d', 'star:1,2,3,4', 'box:10,10,12,90', 'arrow:10,10,14,14', 'spotlight:10,10,90,90']) {
        final answer = read('A. [MARK:$tag:x] B.');
        expect((answer.text, answer.marks.length), ('A. B.', 0), reason: tag);
      }
    });

    test('the same place twice is one mark with one number', () {
      final answer = read('Here. [MARK:number:100,100:a] There. [MARK:number:300,300:b] Here again. [MARK:number:104,98:a]');
      expect(answer.text, 'Here (1). There (2). Here again (1).');
      expect(answer.marks, hasLength(2));
    });

    test('with several pictures a mark goes to the one it names, and never to a guessed one', () {
      const two = [_photo, Size(600, 800)];
      List<int> places(String tag, {int newPictures = 2, List<Size> pictures = two}) => [for (final m in read('x [MARK:$tag]', pictures: pictures, newPictures: newPictures).marks) m.picture];
      expect(places('box:10,10,90,90:a:screen1'), [0]);
      expect(places('box:10,10,90,90:a:screen2'), [1]);
      expect(places('box:10,10,90,90:screen2'), [1]);
      expect(places('box:10,10,90,90:a'), isEmpty);
      expect(places('box:10,10,90,90:a:screen3'), isEmpty);
      expect(places('box:10,10,90,90:a:screen3', newPictures: 1), isEmpty);
      // Without a number it can only mean the one picture there is, or the one that is new.
      expect(places('box:10,10,90,90:a', newPictures: 1), [1]);
      expect(places('box:10,10,90,90:a', newPictures: 0), isEmpty);
      expect(places('box:10,10,90,90:a', newPictures: 0, pictures: const [_photo]), [0]);
    });

    test('in words for a screen reader', () {
      expect(marksInWords(read('[MARK:box:10,10,90,90:title] [MARK:highlight:10,200,90,240:formula] [MARK:circle:300,300,20:result]').marks), '3 marks on the photo: title, formula, result');
      expect(marksInWords(read('[MARK:arrow:10,10,90,90]').marks), '1 mark on the photo: arrow');
      expect(marksInWords(read('[MARK:tick:10,10] [MARK:cross:10,90:sign] [MARK:number:10,200:lexer] [MARK:number:10,400]').marks), '4 marks on the photo: tick, cross sign, number 1 lexer, number 2');
    });
  });

  group('the places', () {
    test('a photo is shown whole in the middle of whatever room there is', () {
      expect(shownPicture(const Size(1000, 500), const Size(400, 400)), const Rect.fromLTWH(0, 100, 400, 200));
      expect(shownPicture(const Size(500, 1000), const Size(400, 400)), const Rect.fromLTWH(100, 0, 200, 400));
      expect(shownPicture(const Size(200, 100), const Size(400, 200)), const Rect.fromLTWH(0, 0, 400, 200));
      expect(shownPicture(const Size(1000, 500), Size.zero), Rect.zero);
    });

    test('the pixels of the sent picture become places on the shown one', () {
      const tag = MarkTag(MarkKind.box, [250, 125, 750, 250]);
      expect(PlacedMark.of(tag, picture: const Size(1000, 500), screen: const Size(400, 200)).rect, const Rect.fromLTRB(100, 50, 300, 100));
      // Off the picture: moved to its edge.
      expect(PlacedMark.of(const MarkTag(MarkKind.box, [900, 400, 5000, 5000]), picture: const Size(1000, 500), screen: const Size(400, 200)).rect, const Rect.fromLTRB(360, 160, 400, 200));
    });

    test('the size of a picture is read from its file', () {
      final jpeg = Uint8List.fromList(img.encodeJpg(img.Image(width: 300, height: 20)));
      expect(jpegSize(jpeg), (width: 300, height: 20));
      expect(SentPicture.all([jpeg])!.single.size, const Size(300, 20));
      for (final damaged in [Uint8List(0), Uint8List(40), Uint8List.sublistView(jpeg, 0, 12), Uint8List.fromList([0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0])]) {
        expect(jpegSize(damaged), isNull);
        expect(SentPicture.all([jpeg, damaged]), isNull);
      }
    });
  });

  group('what Thambi is told', () {
    test('every tag in the instructions is one the phone draws', () {
      final sample = marksSection.replaceAll('x1,y1,x2,y2', '100,100,300,200').replaceAll('x,y,r', '100,100,40').replaceAll('x,y', '100,100');
      final kinds = <MarkKind>{};
      takeMarks(sample, (tag) {
        kinds.add(tag.kind);
        return '';
      });
      expect(kinds, MarkKind.values.toSet()..remove(MarkKind.spotlight));
      expect(marksSection, isNot(contains('—')));
    });

    test('only when a picture goes along, and after a note that is kept ready', () {
      expect(systemFor(), askSystem);
      expect(systemFor(canMark: true), '$askSystem$marksSection');
      final note = noteFor('# T\n\nShort.', 'q');
      final without = systemFor(note: note, noteTitle: 'T') as List, withPicture = systemFor(note: note, noteTitle: 'T', canMark: true) as List;
      expect(withPicture.take(2), without);
      expect(withPicture.last, {'type': 'text', 'text': marksSection.trim()});
    });

    test('how large the pictures are', () {
      expect(picturesNote(const [_photo]), '(The picture is 1152 by 864 pixels.)');
      expect(picturesNote(const [_photo, Size(600, 800)]), '(The pictures, in the order they were shown: 1 is 1152 by 864 pixels, 2 is 600 by 800 pixels.)');
    });

    test('marks have room of their own', () {
      int room(AnswerFormat format, {required bool canMark}) => maxTokensFor(format: format, language: AnswerLanguage.english, question: 'x', canMark: canMark);
      expect(room(AnswerFormat.twoMarks, canMark: true), greaterThan(room(AnswerFormat.twoMarks, canMark: false)));
      expect(room(AnswerFormat.sixteenMarks, canMark: true), lessThanOrEqualTo(3000));
    });
  });
}
