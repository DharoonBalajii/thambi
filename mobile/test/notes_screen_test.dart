// The Notes page: searching, opening at the line that was found, and a very long note of which only
// the part near the screen is built.
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/design/tokens.dart';
import 'package:thambi_phone/features/notes/notes_screen.dart';
import 'package:thambi_phone/rules/markdown_blocks.dart';

import 'support/harness.dart';
import 'support/sample_data.dart';

/// The words that are marked on the page now.
List<String> marked(WidgetTester tester) {
  final words = <String>[];
  for (final text in tester.widgetList<RichText>(find.byType(RichText))) {
    text.text.visitChildren((span) {
      if (span is TextSpan && span.text != null && span.style?.backgroundColor == ThambiColors.light.accentSubtle) words.add(span.text!);
      return true;
    });
  }
  return words;
}

void main() {
  group('searching', () {
    testWidgets('shows the line with the words marked, and opens the note there', (tester) async {
      final h = PhoneHarness();
      await h.pump(tester, location: '/notes');
      await tester.enterText(find.byType(TextField), 'ACCELERATION velocity');
      await tester.pumpAndSettle();
      expect(find.text('Physics: motion'), findsOneWidget);
      expect(find.text('Chemistry: bonding'), findsNothing);
      expect(marked(tester), ['Velocity', 'Acceleration']);
      await tester.tap(find.text('Physics: motion'));
      await tester.pumpAndSettle();
      expect(h.location, '/notes/d-physics');
      expect(tester.widget<ReaderScreen>(find.byType(ReaderScreen)).at, 5, reason: 'the table');
      expect(h.store.readingPlace('d-physics')!.block, 2, reason: 'looking something up is not reading on');
    });

    testWidgets('says when nothing was found, and can be cleared', (tester) async {
      final h = PhoneHarness();
      await h.pump(tester, location: '/notes');
      expect(find.byTooltip('Clear the search'), findsNothing);
      await tester.enterText(find.byType(TextField), 'osmosis');
      await tester.pumpAndSettle();
      expect(find.text('Nothing found'), findsOneWidget);
      await tester.tap(find.byTooltip('Clear the search'));
      await tester.pumpAndSettle();
      expect(find.text('Physics: motion'), findsOneWidget);
      expect(find.text('Chemistry: bonding'), findsOneWidget);
      expect(marked(tester), isEmpty);
    });

    testWidgets('of many notes only the rows near the screen are built', (tester) async {
      final store = agreedStore();
      for (var i = 0; i < 300; i++) {
        store.put('document', 'd-$i', '# Note number $i\n\nWater moves.');
      }
      await PhoneHarness(store: store, withData: false).pump(tester, location: '/notes');
      expect(find.byType(ListTile).evaluate().length, inInclusiveRange(5, 40));
      await tester.enterText(find.byType(TextField), 'water');
      await tester.pumpAndSettle();
      expect(find.byType(ListTile).evaluate().length, inInclusiveRange(5, 40));
    });

    testWidgets('results fit with text twice as large, in the dark', (tester) async {
      final h = PhoneHarness();
      await h.pump(tester, location: '/notes', textScale: 2, brightness: Brightness.dark);
      await tester.enterText(find.byType(TextField), 'bonds');
      await tester.pumpAndSettle();
      expect(find.text('Chemistry: bonding'), findsOneWidget);
      expect(tester.takeException(), isNull);
    });
  });

  group('a note of 5,000 parts', () {
    LocalStore long({int? place}) {
      final store = agreedStore()..put('document', 'long', [for (var i = 0; i < 5000; i++) 'Part $i.'].join('\n\n'));
      if (place != null) store.setReadingPlace('long', place);
      return store;
    }

    double topOf(WidgetTester tester, String text) => tester.getTopLeft(find.text(text)).dy;

    testWidgets('opens where the student stopped, and only what is near the screen is built', (tester) async {
      final store = long(place: 4000);
      await PhoneHarness(store: store, withData: false).pump(tester, location: '/notes/long');
      expect(topOf(tester, 'Part 4000.'), lessThan(120));
      expect(find.byType(BlockView).evaluate().length, inInclusiveRange(10, 80));
      expect(store.readingPlace('long')!.block, 4000, reason: 'opening it is not reading on');

      // Back up, past the part it was opened at.
      await tester.drag(find.byType(CustomScrollView), const Offset(0, 600));
      await tester.pumpAndSettle();
      final place = store.readingPlace('long')!.block;
      expect(place, inInclusiveRange(3960, 3995));
      expect(topOf(tester, 'Part $place.'), lessThan(120));
      expect(find.byType(BlockView).evaluate().length, lessThan(80));
    });

    testWidgets('a search result opens at its own part', (tester) async {
      await PhoneHarness(store: long(place: 10), withData: false).pump(tester, location: '/notes/long?at=2500');
      expect(topOf(tester, 'Part 2500.'), lessThan(120));
    });

    testWidgets('at the very end the page is full, not half empty', (tester) async {
      final store = long(place: 4999);
      await PhoneHarness(store: store, withData: false).pump(tester, location: '/notes/long');
      expect(topOf(tester, 'Part 4999.'), greaterThan(700));
      await tester.drag(find.byType(CustomScrollView), const Offset(0, -400));
      await tester.pumpAndSettle();
      expect(topOf(tester, 'Part 4999.'), greaterThan(700), reason: 'there is nothing under the end');
    });

    testWidgets('a place that no longer exists opens at the top', (tester) async {
      await PhoneHarness(store: long(place: 9000), withData: false).pump(tester, location: '/notes/long');
      expect(topOf(tester, 'Part 0.'), lessThan(120));
    });

    testWidgets('a change from another device keeps the page about where it was', (tester) async {
      final store = long(place: 3000);
      await PhoneHarness(store: store, withData: false).pump(tester, location: '/notes/long');
      store.put('document', 'long', '${store.document('long')!.markdown}\n\nOne more.');
      await tester.pumpAndSettle();
      expect(topOf(tester, 'Part 3000.'), lessThan(120));
    });
  });

  testWidgets('a short note opened near its end shows all of it', (tester) async {
    final h = PhoneHarness();
    h.store.setReadingPlace('d-physics', 5);
    await h.pump(tester, location: '/notes/d-physics');
    expect(tester.getTopLeft(find.text('Physics: motion')).dy, inInclusiveRange(50, 120));
  });

  testWidgets('every way to add a note can be reached on a phone held sideways, with large letters', (tester) async {
    await PhoneHarness().pump(tester, location: '/notes', textScale: 2, size: const Size(2400, 1080));
    await tester.tap(find.text('Add'));
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.text('Scan into my library'));
    await tester.pumpAndSettle();
    expect(find.text('Scan into my library').hitTestable(), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('the number in a list stays on one line, also a long one in large letters', (tester) async {
    tester.platformDispatcher.textScaleFactorTestValue = 2;
    addTearDown(tester.platformDispatcher.clearTextScaleFactorTestValue);
    final blocks = parseBlocks([for (var i = 1; i <= 10; i++) '$i. Water'].join('\n'));
    await tester.pumpWidget(MaterialApp(theme: buildTheme(Brightness.light), home: Scaffold(body: ListView(children: [for (final block in blocks) BlockView(block)]))));
    expect(tester.getSize(find.text('10.')).height, tester.getSize(find.text('1.')).height);
  });
}
