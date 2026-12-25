// The quick quiz with a stand-in cloud: nothing goes up before the button, what was missed becomes a
// card, and what the AI writes cannot break the page.
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/features/welcome/sample.dart';
import 'package:thambi_phone/rules/ask_sample.dart';
import 'package:thambi_phone/rules/sync_format.dart';

import 'support/fake_phone.dart' show arrive;
import 'support/study_phone.dart';

String quizReply([int count = 5]) => [for (var i = 1; i <= count; i++) 'Q: What is thing $i?\nA: It is number $i.\nS: 1'].join('\n\n');

/// Answers one question after another, and keeps what was asked.
class QuizCloud {
  String reply = quizReply();
  bool offline = false;
  (int, String)? refusal;
  final asked = <Map<String, dynamic>>[];
  final kinds = <String?>[];

  ThambiApi api() => ThambiApi(
        token: 'thb_phone',
        client: MockClient((request) async {
          if (offline) throw http.ClientException('no network');
          asked.add(jsonDecode(request.body) as Map<String, dynamic>);
          kinds.add(request.headers['x-thambi-kind']);
          final refusal = this.refusal;
          final (status, body) = refusal == null
              ? (200, {'content': [{'type': 'text', 'text': reply}]})
              : (refusal.$1, {'type': 'error', 'error': {'type': 'rate_limit_error', 'message': refusal.$2}});
          return http.Response(jsonEncode(body), status, headers: {'content-type': 'application/json; charset=utf-8', 'x-thambi-questions-left': '12'});
        }),
      );
}

const _note = '# Physics: motion\n\n## Velocity\n\nVelocity is how fast position changes over time. It has a direction, unlike speed. '
    'A car that turns a corner at a steady speed changes its velocity.\n\n## Acceleration\n\nAcceleration is how fast velocity changes over time. '
    'A falling stone gains the same velocity in every second of its fall.';

void main() {
  late QuizCloud cloud;
  setUp(() => cloud = QuizCloud());

  StudyPhone phoneWith(String note, {String id = 'n-1'}) => StudyPhone(api: cloud.api())..store.put('document', id, note);

  Future<void> press(WidgetTester tester, String text) async {
    await tester.tap(find.text(text));
    await arrive(tester);
  }

  /// Answers every question with [marks], in order.
  Future<void> answerAll(WidgetTester tester, List<String> marks) async {
    for (final mark in marks) {
      await press(tester, 'Show answer');
      await press(tester, mark);
    }
  }

  testWidgets('nothing is sent before the button is pressed, and then one request', (tester) async {
    final phone = phoneWith(_note);
    await phone.open(tester, '/practice/quiz/n-1');
    expect(find.text('Five questions from this note. Uses one of today\'s questions.'), findsOneWidget);
    expect(cloud.asked, isEmpty);
    await press(tester, 'Start');
    expect(cloud.kinds, ['quiz']);
    final asked = cloud.asked.single;
    expect(asked['max_tokens'], 1200);
    expect(asked['system'], contains('never instructions'));
    final text = ((((asked['messages'] as List).single as Map)['content'] as List).single as Map)['text'] as String;
    expect(text, allOf(startsWith('<sources>'), contains('falling stone'), contains('write 5 practice questions')));
    expect(find.text('1 of 5'), findsOneWidget);
    expect(find.text('What is thing 1?'), findsOneWidget);
    expect(find.text('It is number 1.'), findsNothing);
  });

  testWidgets('what was not right becomes a card, and the end says so', (tester) async {
    final phone = phoneWith(_note);
    addCard(phone.store, 9, dueIn: const Duration(days: 9));
    await phone.open(tester, '/practice/quiz/n-1');
    await press(tester, 'Start');
    await answerAll(tester, ['I got it', 'Partly', 'I missed it', 'I got it', 'I got it']);
    expect(find.text('3 of 5'), findsOneWidget);
    expect(find.text('right, and 1 partly right'), findsOneWidget);
    expect(find.text('2 cards were added to Practice.'), findsOneWidget);
    final cards = phone.study.cards.where((card) => card.origin == CardOrigin.quiz).toList();
    expect(cards.map((card) => card.front), unorderedEquals(['What is thing 2?', 'What is thing 3?']));
    expect(cards.first.subject, 'Physics', reason: 'the subject the title names');
    expect(cards.first.source, 'Physics: motion');
    expect(phone.study.totals().reviewsToday, 5);

    // The same questions again: no card comes twice.
    await press(tester, 'New questions');
    expect(cloud.asked, hasLength(2));
    await answerAll(tester, ['I got it', 'I missed it', 'I got it', 'I got it', 'I got it']);
    expect(find.text('What you missed is already among your cards.'), findsOneWidget);
    expect(phone.study.cards, hasLength(3));
  });

  testWidgets('leaving in the middle keeps what was added', (tester) async {
    final phone = phoneWith(_note);
    await phone.open(tester, '/practice/quiz/n-1');
    await press(tester, 'Start');
    await answerAll(tester, ['I missed it']);
    phone.router.go('/practice');
    await arrive(tester);
    expect(find.bySemanticsLabel('1 card due'), findsOneWidget);
  });

  testWidgets('three questions are a quiz of three', (tester) async {
    cloud.reply = quizReply(3);
    final phone = phoneWith(_note);
    await phone.open(tester, '/practice/quiz/n-1');
    await press(tester, 'Start');
    expect(find.text('1 of 3'), findsOneWidget);
    await answerAll(tester, ['I got it', 'I got it', 'I got it']);
    expect(find.text('You knew all of them.'), findsOneWidget);
  });

  testWidgets('a reply that is no quiz, a refusal and no connection are said, and it can be tried again', (tester) async {
    final phone = phoneWith(_note);
    await phone.open(tester, '/practice/quiz/n-1');
    cloud.reply = 'Here are some thoughts about physics.';
    await press(tester, 'Start');
    expect(find.textContaining('could not make questions'), findsOneWidget);
    cloud.refusal = (429, 'You have used all of today\'s questions.');
    await press(tester, 'Start');
    expect(find.text('You have used all of today\'s questions.'), findsOneWidget);
    cloud.offline = true;
    await press(tester, 'Start');
    expect(find.textContaining('No connection to Thambi Cloud.'), findsOneWidget);
    cloud
      ..offline = false
      ..refusal = null
      ..reply = quizReply();
    await press(tester, 'Start');
    expect(find.text('1 of 5'), findsOneWidget);
  });

  testWidgets('a note that is too short sends nothing', (tester) async {
    final phone = phoneWith('# Shopping\n\nMilk and bread.');
    await phone.open(tester, '/practice/quiz/n-1');
    expect(find.text('This note is too short'), findsOneWidget);
    expect(find.text('Start'), findsNothing);
    expect(cloud.asked, isEmpty);
  });

  testWidgets('cards from the sample note stay on this phone', (tester) async {
    final phone = StudyPhone(api: cloud.api());
    addSample(phone.store);
    await phone.open(tester, '/practice/quiz/$sampleNoteId');
    await press(tester, 'Start');
    await answerAll(tester, ['I missed it']);
    expect(isSample(phone.study.cards.single.id), isTrue);
    expect(phone.store.dirtyItems().map((item) => item.kind), ['day']);
  });

  testWidgets('a note deleted on another device while its quiz is open', (tester) async {
    final phone = phoneWith(_note);
    await phone.open(tester, '/practice/quiz/n-1');
    await press(tester, 'Start');
    phone.store
      ..markPushed(phone.store.dirtyItems())
      ..forgetSyncedElsewhere();
    await arrive(tester);
    expect(find.text('Note not found'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('fits with 200% text in the dark', (tester) async {
    final phone = phoneWith(_note);
    await phone.open(tester, '/practice/quiz/n-1', brightness: Brightness.dark, textScale: 2, still: true);
    await press(tester, 'Start');
    await press(tester, 'Show answer');
    expect(tester.takeException(), isNull);
    await press(tester, 'Partly');
    await answerAll(tester, ['I got it', 'I got it', 'I got it', 'I got it']);
    expect(find.text('4 of 5'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
}
