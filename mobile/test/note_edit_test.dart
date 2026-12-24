// Heading, list and bold in the note editor: "[...]" stands for the selection.
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/note_edit.dart';

void main() {
  /// Runs a button on a text with the selection written into it, and writes the result the same way.
  String press(Edited Function(String, int, int) button, String marked) {
    final start = marked.indexOf('['), end = marked.indexOf(']') - 1;
    final done = button(marked.replaceFirst('[', '').replaceFirst(']', ''), start, end);
    return done.text.replaceRange(done.end, done.end, ']').replaceRange(done.start, done.start, '[');
  }

  void check(String name, Edited Function(String, int, int) button, Map<String, String> cases) {
    test(name, () {
      cases.forEach((before, after) => expect(press(button, before), after, reason: before));
    });
  }

  check('heading', toggleHeading, {
    '[]': '## []',
    'Mot[]ion': '## Mot[]ion',
    '## Mot[]ion': 'Mot[]ion',
    '# Mot[]ion': 'Mot[]ion',
    '- []Motion': '## []Motion',
    '[one\ntwo]\nthree': '## [one\n## two]\nthree',
    '[## one\ntwo]': '[## one\n## two]',
    '[one\n\ntwo]': '## [one\n\n## two]',
    'one\n[]': 'one\n## []',
  });

  check('list', toggleList, {
    'one\nt[]wo': 'one\n- t[]wo',
    '  - o[]ne': 'o[]ne',
    '## o[]ne': '- o[]ne',
    '[1. one\n2. two]': '[- one\n- two]',
    '-[] one': '[]one',
  });

  check('bold', toggleBold, {
    'a [word] here': 'a **[word]** here',
    'a **[word]** here': 'a [word] here',
    'a [**word**] here': 'a [word] here',
    'a[ word ]b': 'a **[word]** b',
    'a[]b': 'a**[]**b',
    'a**[]**b': 'a[]b',
    '[- one\n- two\n\nx]': '[- **one**\n- **two**\n\n**x**]',
    '[x **a** and b]': '**[x a and b]**',
    '[- one]': '[- **one**]',
  });

  test('without a cursor the end of the text counts, and a wrong place never crashes', () {
    expect(toggleHeading('one\ntwo', -1, -1), const Edited('one\n## two', 10, 10));
    expect(toggleBold('ab', 90, 1).text, 'a**b**');
  });
}
