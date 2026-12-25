// Marks on the photo of a question, end to end on the phone with a stand-in cloud: when they are
// asked for, how they are drawn, the large photo, and that no tag gets anywhere.
import 'dart:async';
import 'dart:convert';
import 'dart:ui' show ImageByteFormat, PictureRecorder;

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:image_picker_platform_interface/image_picker_platform_interface.dart';
import 'package:thambi_phone/features/ask/ask_marks.dart';
import 'package:thambi_phone/rules/ask_prompt.dart';
import 'package:thambi_phone/rules/mark_tags.dart';
import 'package:thambi_phone/rules/photo_marks.dart';

import 'support/fake_phone.dart';
import 'support/study_phone.dart' show catchCopies;

const _title = 'The title. [MARK:box:40,40,360,120:title]';
const _formula = 'The formula. [MARK:highlight:40,200,360,260:formula]';
const _result = 'The result. [MARK:number:60,500:result]';
const _inWords = '3 marks on the photo: title, formula, number 1 result';

final _marked = find.byWidgetPredicate((widget) => widget is CustomPaint && widget.painter is PhotoMarksPainter);
PhotoMarksPainter _painter(WidgetTester tester) => tester.widget<CustomPaint>(_marked).painter! as PhotoMarksPainter;

void main() {
  late AskCloud cloud;
  late AskPhone phone;
  setUp(() {
    cloud = AskCloud()..answer = '$_title $_formula $_result';
    phone = AskPhone(cloud: cloud);
    // Held upright: 400 pixels wide and 600 high once it is ready to be sent.
    ImagePickerPlatform.instance = FakePicker([photo(width: 600, height: 400)]);
  });

  Future<void> takePicture(WidgetTester tester) async {
    await tester.tap(find.byTooltip('Add a picture'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Camera'));
    await arrive(tester);
  }

  Future<void> ask(WidgetTester tester, String question) async {
    await tester.enterText(find.byType(TextField), question);
    await tester.pump();
    await tester.tap(find.byTooltip('Send'));
    await arrive(tester);
  }

  Future<void> press(WidgetTester tester, Finder finder) async {
    await tester.ensureVisible(finder);
    await tester.pumpAndSettle();
    await tester.tap(finder);
    await tester.pumpAndSettle();
  }

  /// The short messages at the bottom of the page go away by themselves.
  Future<void> untilQuiet(WidgetTester tester) async {
    await tester.pump(const Duration(seconds: 5));
    await tester.pumpAndSettle();
  }

  testWidgets('marks are asked for only while a picture goes along', (tester) async {
    cloud.answer = 'A short answer.';
    await withCloud(cloud, () async {
      await phone.open(tester, '/ask');
      await ask(tester, 'What is paging?');
      await takePicture(tester);
      for (final question in ['What is this?', 'Go on', 'And then?', 'Why?']) {
        await ask(tester, question);
      }
      expect(cloud.asked, hasLength(5));
      // The picture goes along with two more questions, which may be about it too.
      for (final i in [1, 2, 3]) {
        expect(cloud.asked[i]['system'], '$askSystem$marksSection', reason: 'question $i');
        final content = ((cloud.asked[i]['messages'] as List).last as Map)['content'];
        final words = content is List ? (content.last as Map)['text'] : content;
        expect(words, endsWith('\n\n(The picture is 400 by 600 pixels.)'), reason: 'question $i');
        expect('pixels'.allMatches(jsonEncode(cloud.asked[i]['messages'])), hasLength(1), reason: 'said once, with the new question');
        expect(cloud.asked[i]['max_tokens'], greaterThan(cloud.asked[0]['max_tokens'] as int));
      }
      for (final i in [0, 4]) {
        expect(cloud.asked[i]['system'], askSystem, reason: 'question $i');
        expect(jsonEncode(cloud.asked[i]['messages']), isNot(contains('pixels')), reason: 'question $i');
      }
      expect(find.byType(MarkedPhoto), findsNothing);
    });
  });

  testWidgets('the photo appears under the answer with its marks, and they can be hidden', (tester) async {
    await withCloud(cloud, () async {
      await phone.open(tester, '/ask');
      await takePicture(tester);
      await ask(tester, 'What is this?');
      expect(find.text('The title. The formula. The result (1).'), findsOneWidget);
      expect(find.textContaining('MARK', findRichText: true), findsNothing);
      expect([for (final mark in _painter(tester).marks) mark.name], ['title', 'formula', 'number 1 result']);
      expect(_painter(tester).drawn, 3);
      expect(find.bySemanticsLabel(_inWords), findsWidgets);

      await press(tester, find.text(hideMarksTitle));
      expect(_painter(tester).marks, isEmpty);
      expect(find.bySemanticsLabel(photoWithoutMarks), findsWidgets);
      await press(tester, find.text(showMarksTitle));
      expect((_painter(tester).marks.length, _painter(tester).drawn), (3, 3));
      expect(cloud.asked, hasLength(1));
    });
  });

  testWidgets('they are drawn one after another as the answer arrives, once, and then nothing moves', (tester) async {
    cloud.pieces = StreamController<List<int>>();
    final counts = <int>[];
    var movingFrames = 0;
    Future<void> watch() async {
      for (var i = 0; i < 80; i++) {
        await tester.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 1)));
        await tester.pump(const Duration(milliseconds: 50));
        if (_marked.evaluate().isEmpty) continue;
        final drawn = _painter(tester).drawn;
        if (counts.isEmpty || counts.last != drawn) counts.add(drawn);
        if (tester.hasRunningAnimations) movingFrames++;
      }
    }

    await withCloud(cloud, () async {
      await phone.open(tester, '/ask');
      await takePicture(tester);
      await ask(tester, 'What is this?');
      cloud.pieces!.add(piece('$_title $_formula The res'));
      await watch();
      expect(counts, [0, 1, 2]);
      // Two marks, each between 0.3 and 0.9 seconds.
      expect(movingFrames, inInclusiveRange(10, 45));
      expect(tester.hasRunningAnimations, isFalse);

      cloud.pieces!
        ..add(piece('ult. [MARK:number:60,500:result]'))
        ..add(ending());
      unawaited(cloud.pieces!.close());
      await watch();
      expect(counts, [0, 1, 2, 3], reason: 'the first two are not drawn again');
      expect(tester.hasRunningAnimations, isFalse);
    });
  });

  testWidgets('with animations removed they are simply there', (tester) async {
    cloud.pieces = StreamController<List<int>>();
    await withCloud(cloud, () async {
      await phone.open(tester, '/ask', still: true);
      await takePicture(tester);
      await ask(tester, 'What is this?');
      cloud.pieces!.add(piece('$_title $_formula'));
      for (var i = 0; i < 20 && _marked.evaluate().isEmpty; i++) {
        await tester.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 1)));
        await tester.pump(const Duration(milliseconds: 50));
      }
      expect((_painter(tester).marks.length, _painter(tester).drawn), (2, 2));
      cloud.pieces!.add(ending());
      unawaited(cloud.pieces!.close());
      await arrive(tester);
    });
  });

  testWidgets('a tap shows the photo large, two fingers enlarge it, and the marks can go', (tester) async {
    await withCloud(cloud, () async {
      await phone.open(tester, '/ask');
      await takePicture(tester);
      await ask(tester, 'What is this?');
      final small = _painter(tester);
      expect(small.withLabels, isFalse);
      await press(tester, find.byType(PhotoWithMarks));
      expect(find.byType(PhotoPage), findsOneWidget);
      expect(find.bySemanticsLabel(_inWords), findsWidgets);
      final large = _painter(tester);
      expect((large.marks.length, large.drawn, large.withLabels, large.point), (3, 3, true, small.point));

      final middle = tester.getCenter(find.byType(InteractiveViewer));
      final one = await tester.startGesture(middle - const Offset(30, 0), pointer: 7), two = await tester.startGesture(middle + const Offset(30, 0), pointer: 8);
      for (var i = 0; i < 4; i++) {
        await one.moveBy(const Offset(-20, 0));
        await two.moveBy(const Offset(20, 0));
        await tester.pump();
      }
      await one.up();
      await two.up();
      await tester.pumpAndSettle();
      expect(_painter(tester).point, lessThan(large.point), reason: 'the lines stay thin when the photo is enlarged');

      await tester.tap(find.byTooltip(hideMarksTitle));
      await tester.pumpAndSettle();
      expect(_painter(tester).marks, isEmpty);
      expect(find.byTooltip(showMarksTitle), findsOneWidget);
      await tester.tap(find.byTooltip('Close'));
      await tester.pumpAndSettle();
      expect(find.byType(PhotoPage), findsNothing);
      expect(find.text(showMarksTitle), findsOneWidget, reason: 'the same choice under the answer');
    });
  });

  testWidgets('a copy, a note, a report and the next question hold no tag, and a number only where the photo is', (tester) async {
    final copied = catchCopies(tester);
    const words = 'The title. The formula. The result.';
    await withCloud(cloud, () async {
      await phone.open(tester, '/ask');
      await takePicture(tester);
      await ask(tester, 'What is this?');
      await press(tester, find.byTooltip('Copy'));
      expect(copied, [words]);
      await untilQuiet(tester);
      await press(tester, find.byTooltip('Save as a note'));
      expect(phone.store.documents().single.markdown, '# What is this?\n\n$words\n');
      await untilQuiet(tester);

      await press(tester, find.byTooltip('More'));
      await tester.tap(find.text('Report this answer'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('It is not from my materials'));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Send report'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Send report'));
      await arrive(tester);
      expect(cloud.reports.single['answer'], words);
      await untilQuiet(tester);

      await ask(tester, 'Go on');
      expect(((cloud.asked[1]['messages'] as List)[1] as Map)['content'], 'The title. The formula. The result (1).');
    });
  });

  testWidgets('large letters on a small, dark screen fit', (tester) async {
    await withCloud(cloud, () async {
      await phone.open(tester, '/ask', brightness: Brightness.dark, textScale: 2, size: const Size(945, 1680));
      await takePicture(tester);
      await ask(tester, 'What is this?');
      expect(tester.takeException(), isNull);
      await tester.ensureVisible(find.byType(PhotoWithMarks));
      await tester.pumpAndSettle();
      // Its top: the lower part may lie behind the field on a screen this small.
      await tester.tapAt(tester.getTopLeft(find.byType(PhotoWithMarks)) + const Offset(24, 24));
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull);
      expect(find.byType(PhotoPage), findsOneWidget);
      expect(_painter(tester).point, closeTo(1.05, 0.001), reason: 'the marks and their numbers are larger too');
    });
  });

  test('a mark lies over the same part of a photo that is shown in another shape', () async {
    // 1000 by 500 pixels in a square: 400 by 200, with 100 free above and below.
    final painter = PhotoMarksPainter(
      marks: const [PhotoMark(MarkTag(MarkKind.box, [100, 100, 500, 300]), picture: 0)],
      picture: const Size(1000, 500),
      point: 1,
      drawn: 1,
    );
    final recorder = PictureRecorder();
    painter.paint(Canvas(recorder), const Size(400, 400));
    final image = await recorder.endRecording().toImage(400, 400);
    final bytes = (await image.toByteData(format: ImageByteFormat.rawRgba))!;
    List<int> at(int x, int y) => [for (var i = 0; i < 4; i++) bytes.getUint8((y * 400 + x) * 4 + i)];
    void isYellow(int x, int y) => expect(at(x, y), [closeTo(255, 2), closeTo(214, 2), closeTo(10, 2), closeTo(255, 2)], reason: '$x, $y');
    // The region is 40,140 to 200,220 there, and the line stands 5 outside it.
    isYellow(35, 180);
    isYellow(205, 180);
    isYellow(120, 135);
    isYellow(120, 225);
    for (final (x, y) in const [(120, 180), (35, 120), (120, 40), (300, 180), (120, 350)]) {
      expect(at(x, y), [0, 0, 0, 0], reason: '$x, $y');
    }
    image.dispose();
  });
}
