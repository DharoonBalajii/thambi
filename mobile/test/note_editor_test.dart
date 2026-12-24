// Writing a note: saved on Done, kept as a draft before that, and never lost to another device.
import 'package:flutter/material.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/rules/note_draft.dart';

import 'support/harness.dart';
import 'support/sample_data.dart';

void main() {
  final title = find.byType(TextField).first, text = find.byType(TextField).last;
  String shown(WidgetTester tester, Finder field) => tester.widget<TextField>(field).controller!.text;

  Future<void> tap(WidgetTester tester, Finder what) async {
    await tester.tap(what);
    await tester.pumpAndSettle();
  }

  /// The editor on top of another page, so there is something to go back to.
  Future<PhoneHarness> open(WidgetTester tester, String from, String editor, {LocalStore? store, double textScale = 1}) async {
    final h = PhoneHarness(store: store, withData: store == null);
    await h.pump(tester, location: from, textScale: textScale);
    h.router.push(editor);
    await tester.pumpAndSettle();
    return h;
  }

  testWidgets('a new note is saved on Done and opened', (tester) async {
    final h = await open(tester, '/notes', '/notes/new', store: agreedStore());
    await tester.enterText(title, 'Osmosis');
    await tester.enterText(text, 'Water moves.');
    await tap(tester, find.text('Done'));
    final note = h.store.documents().single;
    expect(note.markdown, '# Osmosis\n\nWater moves.');
    expect(h.location, '/notes/${note.id}');
    expect(h.store.meta(NoteDraft.newKey), isNull);
    expect(h.store.dirtyItems().map((item) => item.id), contains(note.id));
  });

  testWidgets('an empty note is not saved', (tester) async {
    final h = await open(tester, '/notes', '/notes/new', store: agreedStore());
    await tester.enterText(text, '  \n ');
    await tap(tester, find.text('Done'));
    expect(h.store.documents(), isEmpty);
    expect(h.location, '/notes');
  });

  testWidgets('Done without a change does not touch the note', (tester) async {
    final h = await open(tester, '/notes/d-physics', '/notes/d-physics/edit');
    final before = h.store.document('d-physics')!.updatedAt;
    expect(shown(tester, title), 'Physics: motion');
    await tap(tester, find.text('Done'));
    expect(h.store.document('d-physics')!.updatedAt, before);
    expect(h.location, '/notes/d-physics');
  });

  testWidgets('what is written is kept after a few seconds, and is there the next time', (tester) async {
    final h = await open(tester, '/notes', '/notes/new', store: agreedStore());
    await tester.enterText(text, 'Half a thought');
    await tester.pump(const Duration(seconds: 1));
    expect(h.store.meta(NoteDraft.newKey), isNull);
    await tester.pump(const Duration(seconds: 3));
    final kept = h.store.meta(NoteDraft.newKey)!;
    expect(NoteDraft.fromJson(kept)!.text, 'Half a thought');

    // Android closed the app. It opens again with what was kept.
    await tester.pumpWidget(const SizedBox.shrink());
    final again = PhoneHarness(store: agreedStore()..setMeta(NoteDraft.newKey, kept), withData: false);
    await again.pump(tester, location: '/notes');
    await tap(tester, find.text('A note you did not finish'));
    expect(shown(tester, text), 'Half a thought');
    expect(find.text('This is what you wrote last time and did not save.'), findsOneWidget);
    await tap(tester, find.text('Done'));
    expect(again.store.documents().single.markdown, 'Half a thought');
    expect(again.store.meta(NoteDraft.newKey), isNull);
  });

  testWidgets('leaving the app for another one keeps the draft at once', (tester) async {
    final h = await open(tester, '/notes', '/notes/new', store: agreedStore());
    await tester.enterText(text, 'Just now');
    tester.binding
      ..handleAppLifecycleStateChanged(AppLifecycleState.inactive)
      ..handleAppLifecycleStateChanged(AppLifecycleState.hidden);
    expect(NoteDraft.fromJson(h.store.meta(NoteDraft.newKey))!.text, 'Just now');
    tester.binding
      ..handleAppLifecycleStateChanged(AppLifecycleState.inactive)
      ..handleAppLifecycleStateChanged(AppLifecycleState.resumed);
  });

  testWidgets('starting over goes back to the saved note and forgets the draft', (tester) async {
    final store = agreedStore();
    loadSampleData(store);
    store.setMeta(NoteDraft.keyFor('d-chem'), NoteDraft(id: 'd-chem', title: 'Other', text: 'Words', openedAs: markOf(chemistryNotes)).toJson());
    final h = await open(tester, '/notes/d-chem', '/notes/d-chem/edit', store: store);
    expect(shown(tester, title), 'Other');
    await tap(tester, find.text('Start over'));
    expect(shown(tester, title), 'Chemistry: bonding');
    expect(h.store.meta(NoteDraft.keyFor('d-chem')), isNull);
    await tap(tester, find.byTooltip('Back'));
    expect(h.location, '/notes/d-chem', reason: 'nothing changed, so nothing is asked');
  });

  testWidgets('changed on another device meanwhile: both are kept', (tester) async {
    final h = await open(tester, '/notes/d-chem', '/notes/d-chem/edit');
    await tester.enterText(text, 'My words.');
    h.store.applyRemote([SyncItem(kind: 'document', id: 'd-chem', updatedAt: DateTime.now().toUtc().add(const Duration(minutes: 1)).toIso8601String(), body: '# Chemistry: bonding\n\nFrom the computer.')]);
    await tester.pumpAndSettle();
    expect(shown(tester, text), 'My words.');
    await tap(tester, find.text('Done'));
    expect(h.store.document('d-chem')!.markdown, '# Chemistry: bonding\n\nFrom the computer.');
    expect(h.store.documents().map((d) => d.markdown), contains('# Chemistry: bonding (from my phone)\n\nMy words.'));
    expect(find.textContaining('Yours is saved beside it.'), findsOneWidget);
  });

  testWidgets('going back with changes asks first', (tester) async {
    final h = await open(tester, '/notes/d-chem', '/notes/d-chem/edit');
    await tester.enterText(text, 'My words.');
    await tester.pump();
    await tap(tester, find.byTooltip('Back'));
    await tap(tester, find.text('Keep writing'));
    expect(shown(tester, text), 'My words.');
    await tap(tester, find.byTooltip('Back'));
    await tap(tester, find.text('Discard'));
    expect(h.location, '/notes/d-chem');
    expect(h.store.document('d-chem')!.markdown, chemistryNotes);
    expect(h.store.meta(NoteDraft.keyFor('d-chem')), isNull);

    h.router.push('/notes/d-chem/edit');
    await tester.pumpAndSettle();
    await tester.enterText(text, 'Other words.');
    await tester.pump();
    await tap(tester, find.byTooltip('Back'));
    await tap(tester, find.text('Save'));
    expect(h.store.document('d-chem')!.markdown, '# Chemistry: bonding\n\nOther words.');
    expect(h.location, '/notes/d-chem');
  });

  testWidgets('another page takes its place: the draft is kept, but not after signing out', (tester) async {
    FlutterSecureStorage.setMockInitialValues({});
    final h = await open(tester, '/notes', '/notes/new', store: agreedStore());
    await tester.enterText(text, 'One');
    h.router.go('/today');
    await tester.pumpAndSettle();
    expect(NoteDraft.fromJson(h.store.meta(NoteDraft.newKey))!.text, 'One');

    h.router.push('/notes/new');
    await tester.pumpAndSettle();
    await tester.enterText(text, 'Two');
    await h.app.signOut(serverToo: false);
    await tester.pumpAndSettle();
    expect(find.byType(TextField), findsNothing);
    expect(h.store.meta(NoteDraft.newKey), isNull);
  });

  testWidgets('heading, list and bold change the line the cursor is on', (tester) async {
    await open(tester, '/notes', '/notes/new', store: agreedStore());
    await tester.enterText(text, 'Water');
    await tap(tester, find.byTooltip('Heading'));
    expect(shown(tester, text), '## Water');
    await tap(tester, find.byTooltip('List'));
    expect(shown(tester, text), '- Water');
    await tap(tester, find.byTooltip('List'));
    expect(shown(tester, text), 'Water');
    await tap(tester, find.byTooltip('Bold'));
    expect(shown(tester, text), 'Water****');
  });

  testWidgets('a note that is too long cannot be saved, and says so', (tester) async {
    await open(tester, '/notes', '/notes/new', store: agreedStore());
    await tester.enterText(text, 'water ' * (maxNoteBytes ~/ 6 + 200));
    await tester.pump();
    expect(find.textContaining('KB too long'), findsOneWidget);
    expect(tester.widget<TextButton>(find.widgetWithText(TextButton, 'Done')).onPressed, isNull);
  });

  testWidgets('a note that is gone says so, and large text fits', (tester) async {
    final h = await open(tester, '/notes', '/notes/gone/edit');
    expect(find.text('Note not found'), findsOneWidget);
    h.router.pop();
    await tester.pumpAndSettle();
    await tester.pumpWidget(const SizedBox.shrink());
    await open(tester, '/notes/d-physics', '/notes/d-physics/edit', textScale: 2);
    expect(tester.takeException(), isNull);
  });
}
