// Reading a note aloud: where it starts, how the page follows, and that each language gets its own voice.
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/design/tokens.dart';
import 'package:thambi_phone/features/notes/listen_bar.dart';
import 'package:thambi_phone/rules/markdown_blocks.dart';

import 'support/fake_phone.dart';

const _note = '# Paging\n\nMemory is cut into frames.\n\nடெட்லாக் என்பது ஒரு நிலை\n\nThe end';

void main() {
  late FakeVoice voice;
  final followed = <int>[];

  Future<void> open(WidgetTester tester, String markdown, {int from = 0}) async {
    voice = FakeVoice(tester);
    followed.clear();
    await tester.pumpWidget(MaterialApp(
      theme: buildTheme(Brightness.light),
      home: Scaffold(bottomNavigationBar: ListenBar(blocks: parseBlocks(markdown), from: from, onBlock: followed.add, onClose: () {})),
    ));
    await tester.pump();
  }

  Map<Object?, Object?> spoken() => voice.last('speak').arguments as Map;

  testWidgets('it starts at the block on screen, and the page follows', (tester) async {
    await open(tester, _note, from: 1);
    expect(spoken(), {'parts': ['Memory is cut into frames.'], 'rate': 1.0, 'language': ''});
    await voice.tell('speaking', 0);
    expect(followed, [1]);
  });

  testWidgets('a part in another language is read by its own voice, and the end is the end', (tester) async {
    await open(tester, _note);
    expect(spoken()['parts'], ['Paging.', 'Memory is cut into frames.']);
    await voice.tell('speaking', 0);
    await voice.tell('speaking', 1);
    await voice.tell('spoken');
    expect(spoken()['parts'], ['டெட்லாக் என்பது ஒரு நிலை.']);
    expect(spoken()['language'], 'ta-IN');
    await voice.tell('speaking', 0);
    await voice.tell('spoken');
    expect(spoken()['parts'], ['The end.']);
    await voice.tell('speaking', 0);
    await voice.tell('spoken');
    expect(followed, [0, 1, 2, 3]);
    expect(find.byTooltip('Play'), findsOneWidget);
    expect(voice.names.where((n) => n == 'speak'), hasLength(3));
  });

  testWidgets('pausing keeps the place, and the speed starts the part again', (tester) async {
    await open(tester, _note);
    await voice.tell('speaking', 0);
    await voice.tell('speaking', 1);
    await tester.tap(find.byTooltip('Pause'));
    await tester.pump();
    expect(voice.names.last, 'stopSpeaking');
    await tester.tap(find.byTooltip('Play'));
    await tester.pump();
    expect(spoken()['parts'], ['Memory is cut into frames.']);
    await tester.tap(find.text('1×'));
    await tester.pump();
    expect(find.text('1.25×'), findsOneWidget);
    expect(spoken()['parts'], ['Memory is cut into frames.']);
    expect(spoken()['rate'], 1.25);
  });

  testWidgets('back and forward go one block', (tester) async {
    await open(tester, _note);
    await tester.tap(find.byTooltip('Forward'));
    await tester.pump();
    expect((spoken()['parts'] as List).first, 'Memory is cut into frames.');
    await tester.tap(find.byTooltip('Back'));
    await tester.pump();
    expect((spoken()['parts'] as List).first, 'Paging.');
    expect(followed, [1, 0]);
  });

  testWidgets('a missing voice says for which language, and where to add one', (tester) async {
    await open(tester, _note, from: 2);
    expect(spoken()['language'], 'ta-IN');
    await voice.tell('speakFailed', 'noLanguage');
    expect(find.textContaining('No voice for Tamil on this phone. Add one in Android\'s settings'), findsOneWidget);
    expect(find.byTooltip('Play'), findsOneWidget);
  });

  testWidgets('leaving the note stops the voice', (tester) async {
    final heard = FakeVoice(tester);
    final phone = PhoneHarness(withData: true);
    await withCloud(phone.cloud, () async {
      await phone.open(tester, '/notes/d-chem');
      await tester.tap(find.byType(PopupMenuButton<String>));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Listen'));
      await tester.pumpAndSettle();
      expect(heard.names, contains('speak'));
      expect((heard.last('speak').arguments as Map)['parts'], contains('Covalent bonds share them.'));
      phone.router.go('/exams');
      await tester.pumpAndSettle();
      expect(heard.names.last, 'stopSpeaking');
    });
  });
}
