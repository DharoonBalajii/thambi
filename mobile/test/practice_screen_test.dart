// Practice and reviewing: what is due, one sitting with undo, and cards that disappear meanwhile.
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/rules/fsrs.dart';

import 'support/study_phone.dart';

void main() {
  Future<void> press(WidgetTester tester, String text) async {
    await tester.tap(find.text(text));
    await tester.pumpAndSettle();
  }

  group('the Practice page', () {
    testWidgets('without cards says how they get here', (tester) async {
      final phone = StudyPhone();
      await phone.open(tester, '/practice');
      expect(find.text('No flashcards yet'), findsOneWidget);
      expect(find.text('Quiz me on a note'), findsNothing, reason: 'there is no note yet');
      expect(find.text('Exam plan'), findsOneWidget);
    });

    testWidgets('without cards but with notes offers a quiz on one', (tester) async {
      final phone = StudyPhone(withNotes: true);
      await phone.open(tester, '/practice');
      await press(tester, 'Quiz me on a note');
      expect(find.text('Which note?'), findsOneWidget);
      await press(tester, 'Physics: motion');
      expect(phone.location, '/practice/quiz/d-physics');
    });

    testWidgets('shows what is due by subject, and a subject can be reviewed alone', (tester) async {
      final phone = StudyPhone();
      addCard(phone.store, 1);
      addCard(phone.store, 2);
      addCard(phone.store, 3, subject: 'C++ & "more"');
      addCard(phone.store, 4, subject: 'Maths', dueIn: const Duration(days: 3));
      await phone.open(tester, '/practice');
      expect(find.bySemanticsLabel('3 cards due'), findsOneWidget);
      expect(find.text('2 due'), findsOneWidget);
      expect(find.text('0 due'), findsOneWidget);
      await press(tester, 'Maths');
      expect(phone.location, '/practice', reason: 'nothing of it is due');
      await press(tester, 'C++ & "more"');
      expect(phone.location, '/practice/review');
      expect(find.text('1 of 1'), findsOneWidget);
      expect(find.text('Question 3'), findsOneWidget);
    });

    testWidgets('with nothing due says when the next ones come', (tester) async {
      final phone = StudyPhone();
      addCard(phone.store, 1, dueIn: const Duration(days: 1));
      await phone.open(tester, '/practice');
      expect(find.text('The next one comes tomorrow.'), findsOneWidget);
      expect(find.text('Review'), findsNothing);
      phone.router.go('/practice/review');
      await tester.pumpAndSettle();
      expect(find.text('Nothing is due right now'), findsOneWidget);
    });

    testWidgets('opens with two thousand cards', (tester) async {
      final phone = StudyPhone();
      phone.store.together(() {
        for (var i = 1; i <= 2000; i++) {
          addCard(phone.store, i, subject: 'Subject ${i % 200}');
        }
      });
      await phone.open(tester, '/practice');
      expect(find.bySemanticsLabel('2000 cards due'), findsOneWidget);
      expect(tester.widgetList(find.byType(ListTile)).length, lessThan(60), reason: 'only the rows near the screen are built');
    });
  });

  group('a review', () {
    testWidgets('goes from question to answer to the next card, and saves each one at once', (tester) async {
      final phone = StudyPhone();
      addCard(phone.store, 1, source: 'Unit 1 notes, page 4');
      addCard(phone.store, 2);
      await phone.open(tester, '/practice');
      await press(tester, 'Review');
      expect(find.text('1 of 2'), findsOneWidget);
      expect(find.text('Answer 1'), findsNothing);
      await press(tester, 'Show answer');
      expect(find.text('Answer 1'), findsOneWidget);
      expect(find.text('Unit 1 notes, page 4'), findsOneWidget);
      for (final (rating, interval) in [('Again', '10 min'), ('Hard', '1 day'), ('Good', '4 days'), ('Easy', '14 days')]) {
        expect(find.widgetWithText(OutlinedButton, rating), findsOneWidget);
        expect(find.text(interval), findsOneWidget);
      }
      await press(tester, 'Good');
      expect(phone.study.card(cardId(1))!.reviews, 1);
      expect(phone.study.totals().reviewsToday, 1);

      expect(find.text('2 of 2'), findsOneWidget);
      expect(find.text('Answer 2'), findsNothing, reason: 'the next answer is not shown yet');
      await press(tester, 'Show answer');
      await press(tester, 'Again');
      expect(find.text('Done. 2 cards reviewed.'), findsOneWidget);
      expect(find.text('1 card comes back in about 10 minutes.'), findsOneWidget);
      await press(tester, 'Done');
      expect(phone.location, '/practice');
    });

    testWidgets('undo puts the last card back, also from the end', (tester) async {
      final phone = StudyPhone();
      final card = addCard(phone.store, 1);
      await phone.open(tester, '/practice/review');
      expect(find.text('Undo'), findsNothing);
      await press(tester, 'Show answer');
      await press(tester, 'Easy');
      expect(find.text('Done. 1 card reviewed.'), findsOneWidget);
      await press(tester, 'Undo');
      expect(find.text('1 of 1'), findsOneWidget);
      expect(find.text('Answer 1'), findsOneWidget, reason: 'it was already seen');
      expect(find.text('Undo'), findsNothing);
      expect(phone.study.card(card.id)!.encode(), card.encode());
      expect(phone.study.totals().reviewsToday, 0);
      await press(tester, 'Good');
      expect(phone.study.card(card.id)!.reviews, 1);
    });

    testWidgets('says how many days in a row', (tester) async {
      final phone = StudyPhone();
      addCard(phone.store, 1);
      final now = DateTime.now();
      // Yesterday's study.
      phone.clock = DateTime(now.year, now.month, now.day - 1, 12);
      phone.study.countReview();
      phone.clock = null;
      await phone.open(tester, '/practice/review');
      await press(tester, 'Show answer');
      await press(tester, 'Good');
      expect(find.text('2 days in a row.'), findsOneWidget);
    });

    testWidgets('a card can be copied, and deleted after asking', (tester) async {
      final phone = StudyPhone();
      final copied = catchCopies(tester);
      addCard(phone.store, 1);
      addCard(phone.store, 2);
      await phone.open(tester, '/practice/review');
      await tester.tap(find.byTooltip('More'));
      await tester.pumpAndSettle();
      await press(tester, 'Copy the text');
      expect(find.text('Copied'), findsOneWidget);
      expect(copied, ['Question 1\n\nAnswer 1']);

      Future<void> delete(String answer) async {
        await tester.tap(find.byTooltip('More'));
        await tester.pumpAndSettle();
        await press(tester, 'Delete this card');
        expect(find.text('Delete this card?'), findsOneWidget);
        await press(tester, answer);
      }

      await delete('Cancel');
      expect(find.text('Question 1'), findsOneWidget);
      await delete('Delete');
      expect(phone.study.card(cardId(1)), isNull);
      expect(find.text('Question 2'), findsOneWidget);
      expect(find.text('1 of 1'), findsOneWidget);
      expect(phone.study.totals().reviewsToday, 0);
    });

    testWidgets('a card reviewed or deleted on the computer leaves the page', (tester) async {
      final phone = StudyPhone();
      final card = addCard(phone.store, 1);
      addCard(phone.store, 2);
      addCard(phone.store, 3);
      await phone.open(tester, '/practice/review');
      phone.store.applyRemote([SyncItem(kind: 'card', id: card.id, updatedAt: '2099-01-01T00:00:00.000Z', body: Fsrs.review(card, StudyRating.good, DateTime.now()).encode())]);
      await tester.pumpAndSettle();
      expect(find.text('Question 2'), findsOneWidget);
      expect(find.text('1 of 2'), findsOneWidget);
      phone.store.applyRemote([SyncItem(kind: 'card', id: cardId(2), updatedAt: '2099-01-01T00:00:00.000Z', deleted: true)]);
      await tester.pumpAndSettle();
      expect(find.text('Question 3'), findsOneWidget);
    });

    testWidgets('all synced data deleted on another device ends it, without an error', (tester) async {
      final phone = StudyPhone();
      addCard(phone.store, 1);
      addCard(phone.store, 2);
      await phone.open(tester, '/practice/review');
      await press(tester, 'Show answer');
      await press(tester, 'Good');
      phone.store
        ..markPushed(phone.store.dirtyItems())
        ..forgetSyncedElsewhere();
      await tester.pumpAndSettle();
      expect(find.text('Done. 1 card reviewed.'), findsOneWidget);
      await press(tester, 'Undo');
      expect(tester.takeException(), isNull);
      expect(phone.study.cards, isEmpty, reason: 'undo does not bring a deleted card back');
    });
  });

  for (final (name, brightness, scale) in [('light, 200% text', Brightness.light, 2.0), ('dark, no animations', Brightness.dark, 1.0)]) {
    testWidgets('fits and works: $name', (tester) async {
      final phone = StudyPhone(withNotes: true);
      addCard(phone.store, 1, subject: 'A subject with quite a long name that goes on');
      addCard(phone.store, 2, dueIn: const Duration(days: 2));
      await phone.open(tester, '/practice', brightness: brightness, textScale: scale, still: brightness == Brightness.dark);
      expect(tester.takeException(), isNull);
      await press(tester, 'Review');
      await press(tester, 'Show answer');
      expect(tester.takeException(), isNull);
      for (final button in tester.widgetList<OutlinedButton>(find.byType(OutlinedButton))) {
        expect(tester.getSize(find.byWidget(button)).shortestSide, greaterThanOrEqualTo(48));
      }
      await press(tester, 'Good');
      expect(find.text('Done. 1 card reviewed.'), findsOneWidget);
      expect(tester.takeException(), isNull);
    });
  }
}
