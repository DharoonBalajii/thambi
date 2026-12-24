// A note as the phone reads it aloud.
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/markdown_blocks.dart';
import 'package:thambi_phone/rules/spoken_note.dart';

const _note = r'''# Physics: **motion**

Velocity is how *fast* position changes

- v = u + at
1. First: do it

| Quantity | Unit |
|---|---|
| Velocity | m/s |

```
x = 1
```

---

> Covalent bonds share them.

டெட்லாக் என்பது ஒரு நிலை

डेडलॉक एक स्थिति है।
''';

void main() {
  test('marks are gone, lists are sentences, tables and code are only announced', () {
    final parts = spokenParts(parseBlocks(_note));
    expect([for (final p in parts) (p.block, p.text, p.language)], [
      (0, 'Physics: motion.', ''),
      (1, 'Velocity is how fast position changes.', ''),
      (2, 'v = u + at.', ''),
      (3, '1. First: do it.', ''),
      (4, 'A table with 2 columns is on the screen here.', ''),
      (5, 'Code is on the screen here.', ''),
      (7, 'Covalent bonds share them.', ''),
      (8, 'டெட்லாக் என்பது ஒரு நிலை.', 'ta-IN'),
      (9, 'डेडलॉक एक स्थिति है।', 'hi-IN'),
    ]);
  });

  test('a long block is cut after sentences, and nothing is lost', () {
    final long = [for (var i = 0; i < 40; i++) 'Sentence number $i is about thirty letters.'].join(' ');
    final parts = spokenParts(parseBlocks(long));
    expect(parts.length, greaterThan(2));
    expect(parts.every((p) => p.block == 0 && p.text.length <= maxSpokenCharacters && p.text.endsWith('.')), isTrue);
    expect([for (final p in parts) p.text].join(' '), long);
  });

  test('without sentences it is cut after a word, and without words anywhere', () {
    expect(spokenParts(parseBlocks('word ' * 400)).every((p) => p.text.startsWith('word') && p.text.length <= maxSpokenCharacters), isTrue);
    expect([for (final p in spokenParts(parseBlocks('x' * 1500))) p.text.length], [600, 600, 301], reason: 'the full stop is added');
  });

  test('nothing to say gives nothing', () {
    expect(spokenParts(parseBlocks('')), isEmpty);
    expect(spokenParts(parseBlocks('***\n\n...\n')), isEmpty);
  });

  test('the voice follows most of the letters', () {
    expect(spokenLanguage('The word டெட்லாக் means deadlock here'), '');
    expect(spokenLanguage('PCB என்பது ஒரு தரவு அமைப்பு'), 'ta-IN');
    expect(spokenLanguage('12 + 7'), '');
    expect(languageName('ta-IN'), 'Tamil');
    expect(languageName('xx'), 'this language');
  });
}
