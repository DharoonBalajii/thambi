// Writing a note: title and text, the draft, and what "Done" does when another device was quicker.
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/note_draft.dart';

import 'support/sample_data.dart';

void main() {
  test('a note that starts with a heading has it as its title', () {
    expect(splitNote('# Physics: motion\n\nVelocity.\n\n## Equations'), ('Physics: motion', 'Velocity.\n\n## Equations'));
    expect(splitNote('\n\n#  Osmosis  '), ('Osmosis', ''));
    expect(splitNote('# One\r\n\r\nTwo'), ('One', 'Two'));
  });

  test('any other note stays all text', () {
    expect(splitNote('Just words.\n\n# Later'), ('', 'Just words.\n\n# Later'));
    expect(splitNote('## Small heading\n\nText'), ('', '## Small heading\n\nText'));
    expect(splitNote(''), ('', ''));
  });

  test('title and text become one note, and nothing in both is nothing', () {
    expect(joinNote('  Physics:\n motion ', '\n\nVelocity.\n\n'), '# Physics: motion\n\nVelocity.');
    expect(joinNote('', 'Velocity.'), 'Velocity.');
    expect(joinNote('Osmosis', ' \n '), '# Osmosis');
    expect(joinNote(' ', ' \n '), '');
    expect(joinNote('', '  - nested\n  - list'), '  - nested\n  - list', reason: 'the spaces before a list item mean something');
  });

  NoteDraft draft(String title, String text, {String? opened}) => NoteDraft(id: 'd-physics', title: title, text: text, openedAs: opened == null ? null : markOf(opened));

  test('an empty note is not saved', () {
    expect(planDone(draft('', '  \n'), null).kind, DoneKind.empty);
    expect(planDone(draft('', '', opened: physicsNotes), physicsNotes).kind, DoneKind.empty);
  });

  test('opening a note and pressing Done changes nothing', () {
    for (final note in [physicsNotes, 'Just words.\n', '\n# One\nTwo\n\n\n']) {
      final (title, text) = splitNote(note);
      expect(planDone(draft(title, text, opened: note), note).kind, DoneKind.same, reason: note);
    }
  });

  test('a changed note is saved under its own id', () {
    final done = planDone(draft('Physics', 'New words.', opened: physicsNotes), physicsNotes);
    expect(done.kind, DoneKind.saved);
    expect(done.markdown, '# Physics\n\nNew words.');
  });

  test('a new note is saved', () {
    expect(planDone(draft('Osmosis', 'Water moves.'), null).kind, DoneKind.saved);
  });

  test('a note deleted elsewhere while it was written comes back', () {
    expect(planDone(draft('Physics', 'New words.', opened: physicsNotes), null).kind, DoneKind.saved);
  });

  test('a note changed elsewhere meanwhile is saved beside the other', () {
    final done = planDone(draft('Physics: motion', 'My words.', opened: physicsNotes), '$physicsNotes\nMore from the computer.');
    expect(done.kind, DoneKind.beside);
    expect(done.markdown, '# Physics: motion (from my phone)\n\nMy words.');
    // The second time the title already says so.
    expect(planDone(draft('Physics: motion (from my phone)', 'My words.', opened: physicsNotes), 'other').markdown, '# Physics: motion (from my phone)\n\nMy words.');
    // Without a title the first words name it.
    expect(planDone(draft('', 'My own words.', opened: physicsNotes), 'other').markdown, '# My own words. (from my phone)\n\nMy own words.');
  });

  test('changed elsewhere to exactly the same words is no conflict', () {
    expect(planDone(draft('A', 'B', opened: 'older'), '# A\n\nB\n').kind, DoneKind.same);
  });

  test('a draft is read back as it was written, and anything else is nothing', () {
    final saved = draft('A "title"', 'Line\nline', opened: physicsNotes).toJson();
    final back = NoteDraft.fromJson(saved)!;
    expect((back.id, back.title, back.text, back.openedAs), ('d-physics', 'A "title"', 'Line\nline', markOf(physicsNotes)));
    expect(back.isNew, isFalse);
    expect(NoteDraft.fromJson(draft('A', 'B').toJson())!.isNew, isTrue);
    for (final other in [null, '', '[]', '{"id":1}', '{"id":"../x","title":"","text":""}', '{"id":"a","title":"","text":4}']) {
      expect(NoteDraft.fromJson(other), isNull, reason: '$other');
    }
  });

  test('the size is said near the limit and over it', () {
    expect(sizeNote(100), isNull);
    expect(sizeNote(185 * 1024), '185 of 200 KB used');
    expect(sizeNote(203 * 1024), 'This note is 3 KB too long. Move a part of it into another note.');
    expect(noteBytes('', 'ஒ' * 1000), lessThanOrEqualTo(3100));
    expect(noteBytes('', 'ஒ' * 100000), 300000, reason: 'a Tamil letter takes three bytes');
  });
}
