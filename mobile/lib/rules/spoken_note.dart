// A note or an answer as the phone reads it aloud: no Markdown marks, a list item as a sentence,
// and a table or code only announced, because heard cell by cell nobody can follow them. Each part
// remembers its block, so the page can follow the voice. Pure Dart, unit-tested.
import 'dart:math';

import 'markdown_blocks.dart';

class SpokenPart {
  const SpokenPart(this.block, this.text, this.language);

  /// Index of the block in the note.
  final int block;
  final String text;

  /// The voice it needs, such as "ta-IN". Empty: the phone's own.
  final String language;
}

/// Android takes about 4,000 characters at a time. Shorter parts keep the place better: after a
/// pause the voice starts at the beginning of the part it was in.
const maxSpokenCharacters = 600;

List<SpokenPart> spokenParts(List<Block> blocks) {
  final parts = <SpokenPart>[];
  for (var i = 0; i < blocks.length; i++) {
    final block = blocks[i];
    if (block.kind == BlockKind.table) {
      final columns = block.rows.fold<int>(0, (most, row) => max(most, row.length));
      parts.add(SpokenPart(i, 'A table with $columns ${columns == 1 ? 'column' : 'columns'} is on the screen here.', ''));
      continue;
    }
    if (block.kind == BlockKind.code) {
      parts.add(SpokenPart(i, 'Code is on the screen here.', ''));
      continue;
    }
    if (block.kind == BlockKind.divider) continue;
    var words = _spoken(block.text);
    if (words.isEmpty) continue;
    if (block.kind == BlockKind.numbered) words = '${block.number}. $words';
    for (final piece in _cutAtSentences(words)) {
      parts.add(SpokenPart(i, piece, spokenLanguage(piece)));
    }
  }
  return parts;
}

final _hasWords = RegExp(r'[\p{L}\p{N}]', unicode: true);
final _ends = RegExp(r'[.!?:;…।]["”’)]*$');

/// The words of one block, ending like a sentence so the voice makes a pause.
String _spoken(String text) {
  final words = plainText(text).replaceAll(RegExp(r'\s+'), ' ').trim();
  if (!_hasWords.hasMatch(words)) return '';
  return _ends.hasMatch(words) ? words : '$words.';
}

final _sentenceEnd = RegExp(r'[.!?।]["”’)]*\s');

/// Pieces of at most [maxSpokenCharacters], cut after a sentence, else after a word.
List<String> _cutAtSentences(String text) {
  final parts = <String>[];
  var rest = text;
  while (rest.length > maxSpokenCharacters) {
    var cut = 0;
    for (final end in _sentenceEnd.allMatches(rest)) {
      if (end.end > maxSpokenCharacters) break;
      cut = end.end;
    }
    if (cut == 0) {
      final space = rest.lastIndexOf(' ', maxSpokenCharacters);
      cut = space > 0 ? space + 1 : maxSpokenCharacters;
    }
    parts.add(rest.substring(0, cut).trim());
    rest = rest.substring(cut).trimLeft();
  }
  if (rest.isNotEmpty) parts.add(rest);
  return parts;
}

/// The scripts Thambi can answer in, and the voice each one needs. Marathi is written like Hindi.
const _voices = [
  (0x0900, 0x097F, 'hi-IN'),
  (0x0980, 0x09FF, 'bn-IN'),
  (0x0B80, 0x0BFF, 'ta-IN'),
  (0x0C00, 0x0C7F, 'te-IN'),
  (0x0C80, 0x0CFF, 'kn-IN'),
  (0x0D00, 0x0D7F, 'ml-IN'),
];

/// The voice for [text]: that of the script most of its letters are in, and the phone's own (empty)
/// for Latin letters. An English sentence with one Tamil word stays with the phone's voice.
String spokenLanguage(String text) {
  final counts = List.filled(_voices.length, 0);
  var latin = 0;
  for (final rune in text.runes) {
    if ((rune >= 65 && rune <= 90) || (rune >= 97 && rune <= 122)) {
      latin++;
      continue;
    }
    for (var i = 0; i < _voices.length; i++) {
      final (first, last, _) = _voices[i];
      if (rune >= first && rune <= last) counts[i]++;
    }
  }
  var best = 0;
  for (var i = 1; i < counts.length; i++) {
    if (counts[i] > counts[best]) best = i;
  }
  return counts[best] >= 2 && counts[best] > latin ? _voices[best].$3 : '';
}

/// "Tamil" for "ta-IN", for a sentence to the student.
String languageName(String tag) => switch (tag.split('-').first) {
      'ta' => 'Tamil',
      'hi' => 'Hindi',
      'te' => 'Telugu',
      'kn' => 'Kannada',
      'ml' => 'Malayalam',
      'bn' => 'Bengali',
      'mr' => 'Marathi',
      'en' => 'English',
      _ => 'this language',
    };
