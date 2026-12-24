// Searching notes: several words, accents, Tamil and Hindi, what is marked, and how long it takes.
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/note_search.dart';

import 'support/sample_data.dart';

void main() {
  NoteText note(String id, String markdown) => NoteText(id, markdown, '2027-03-01T10:00:00.000Z');
  final notes = [note('physics', physicsNotes), note('chem', chemistryNotes)];

  /// The marked parts of [text] for a search.
  List<String> marked(String text, String query) => [for (final (start, end) in marksIn(text, searchWords(query))) text.substring(start, end)];

  test('nothing typed finds nothing', () {
    expect(searchNotes(notes, ''), isEmpty);
    expect(searchNotes(notes, '  \n '), isEmpty);
  });

  test('every word has to be there, in the title or the text, in any order', () {
    expect(searchNotes(notes, 'position motion').single.note.id, 'physics', reason: 'one word in the text, one in the title');
    expect(searchNotes(notes, 'motion bonding'), isEmpty);
    expect(searchNotes(notes, 'zebra'), isEmpty);
  });

  test('the result says which block it is in and shows that line with the words marked', () {
    final hit = searchNotes(notes, 'fast VELOCITY').single;
    expect(hit.block, 1);
    expect(hit.line, 'Velocity is how fast position changes.');
    expect([for (final (start, end) in hit.lineMarks) hit.line.substring(start, end)], ['Velocity', 'fast']);
    expect(hit.titleMarks, isEmpty);
  });

  test('a match in a table is found', () {
    final hit = searchNotes(notes, 'acceleration').single;
    expect(hit.line, contains('Acceleration'));
  });

  test('a note with only its title matching has no line', () {
    final hit = searchNotes([note('x', '# Osmosis\n\nWater moves.')], 'osmosis').single;
    expect(hit.block, isNull);
    expect(hit.line, isEmpty);
    expect(hit.titleMarks, [(0, 7)]);
  });

  test('notes with the words in the title come first', () {
    final found = searchNotes([note('text', '# Biology\n\nOsmosis and more.'), note('title', '# Osmosis\n\nWater moves.')], 'osmosis');
    expect([for (final hit in found) hit.note.id], ['title', 'text']);
  });

  test('capital letters and accents do not matter, either way round', () {
    expect(marked('Śrīmad Bhāgavatam', 'srimad bhaga'), ['Śrīmad', 'Bhāga']);
    expect(marked('Srimad', 'śrīmad'), ['Srimad']);
    expect(marked('El Niño in 1997', 'NINO'), ['Niño']);
    expect(marked('cafe\u0301 menu', 'café'), ['cafe\u0301']);
    expect(marked('Newton’s law', "newton's"), ['Newton’s']);
  });

  test('Tamil is found however its vowel signs were typed, and marked in whole letters', () {
    const oneSign = '\u0B95\u0BCA\u0BB3\u0BCD\u0B95\u0BC8', twoSigns = '\u0B95\u0BC6\u0BBE\u0BB3\u0BCD\u0B95\u0BC8';
    expect(marked('தமிழ் $twoSigns', oneSign), [twoSigns]);
    expect(marked('தமிழ் $oneSign', twoSigns), [oneSign]);
    // Searching for the bare letter marks its vowel sign with it.
    expect(marked('வேகம்', 'வ'), ['வே']);
    expect(marked('வேகம்', 'கம்'), ['கம்']);
  });

  test('Hindi is found with or without the dot under a letter', () {
    expect(marked('विज्ञान की पढ़ाई', 'पढाई'), ['पढ़ाई']);
    expect(marked('\u095B\u092E\u0940\u0928', '\u091C\u092E\u0940\u0928'), ['\u095B\u092E\u0940\u0928']);
    expect(marked('विज्ञान', 'विज'), ['विज्ञा'], reason: 'joined letters are drawn as one');
  });

  test('marks that touch or overlap become one', () {
    expect(marked('photosynthesis', 'photo synthesis tosyn'), ['photosynthesis']);
  });

  test('a long line is cut between words, with the match in it', () {
    final long = '${'word ' * 60}needle in the hay ${'tail ' * 60}'.trim();
    final (line, marks) = excerpt(long, marksIn(long, searchWords('needle')));
    expect(line.length, lessThan(170));
    expect(line, startsWith('…word '));
    expect(line, endsWith(' tail…'));
    expect(line.substring(marks.single.$1, marks.single.$2), 'needle');
    final unbroken = '${'x' * 500}needle${'y' * 500}';
    final (piece, at) = excerpt(unbroken, marksIn(unbroken, searchWords('needle')));
    expect(piece.length, lessThan(170));
    expect(piece.substring(at.single.$1, at.single.$2), 'needle');
  });

  test('a note is read again only when it changed', () {
    final shelf = NoteShelf();
    final first = shelf.update([('a', '# One', 't1'), ('b', '# Two', 't1')]);
    final second = shelf.update([('a', '# One', 't1'), ('b', '# Two!', 't2')]);
    expect(identical(first[0], second[0]), isTrue);
    expect(second[1].title, 'Two!');
    expect(shelf.update([]), isEmpty);
  });

  test('500 notes are searched while typing', () {
    final many = [
      for (var i = 0; i < 500; i++) note('n$i', '# Lecture $i\n\n${'Velocity is how fast position changes, and இயற்பியல் too. ' * 40}\n\n- item $i\n- the needle${i == 499 ? ' haystack' : ''}'),
    ];
    final first = Stopwatch()..start();
    expect(searchNotes(many, 'n'), hasLength(500));
    first.stop();
    final later = Stopwatch()..start();
    for (final typed in ['ne', 'nee', 'need', 'needl', 'needle', 'needle h', 'needle hay', 'needle hayst', 'needle haystac', 'needle haystack']) {
      searchNotes(many, typed);
    }
    later.stop();
    expect(searchNotes(many, 'needle haystack').single.note.id, 'n499');
    // Generous, so a busy computer passes: usually the first search takes a tenth of this.
    expect(first.elapsedMilliseconds, lessThan(4000), reason: 'the first search reads every note once');
    expect(later.elapsedMilliseconds / 10, lessThan(150), reason: 'each key press after that');
  });
}
