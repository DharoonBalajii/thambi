// Which part of a note goes along with a question about it. A note of up to 24,000 characters goes
// whole. From a longer one go the sections that share the most words with the question, in the
// note's own order. Works for Tamil and Hindi words too. Pure Dart, unit-tested.
import 'dart:math';

/// The most characters of a note in one question.
const maxNoteCharacters = 24000;

/// Below about 4,000 tokens the server keeps nothing ready, and the mark that asks for it is useless.
const _keptReadyFrom = 16000;

/// A section is cut into pieces of about this size, so one long section does not take all the room.
const _pieceCharacters = 2500;

class NoteForAsk {
  const NoteForAsk(this.text, {required this.isWhole});
  final String text;
  final bool isWhole;

  /// Whether to ask the server to keep the note ready for the next question, which then costs a
  /// tenth. Only a note that goes whole is the same text the next time: marking a choice of
  /// sections would cost a quarter more and never be used again.
  bool get keepReady => isWhole && text.length > _keptReadyFrom;
}

/// [before] is the question asked just before this one: "explain it more simply" has no words of
/// its own to look for.
NoteForAsk noteFor(String markdown, String question, {String before = '', int limit = maxNoteCharacters}) {
  final whole = markdown.trim();
  if (whole.length <= limit) return NoteForAsk(whole, isWhole: true);

  final pieces = notePieces(whole);
  var scores = _scores(pieces, question);
  if (scores.every((s) => s == 0) && before.isNotEmpty) scores = _scores(pieces, before);
  final headings = _headingList(pieces);
  var room = limit - headings.length;
  final order = [for (var i = 0; i < pieces.length; i++) i]
    // The best first. The same score: the one that comes first in the note.
    ..sort((a, b) => scores[a] == scores[b] ? a.compareTo(b) : scores[b].compareTo(scores[a]));
  final chosen = <int>[];
  for (final index in order) {
    final size = pieces[index].text.length + 2;
    if (size > room) continue;
    chosen.add(index);
    room -= size;
  }
  chosen.sort();
  return NoteForAsk('$headings${[for (final index in chosen) pieces[index].text].join('\n\n')}', isWhole: false);
}

class NotePiece {
  const NotePiece(this.heading, this.text);

  /// The heading this piece stands under, without its marks. Empty before the first one.
  final String heading;

  /// The Markdown itself. Every piece of a long section starts with its heading, so it is clear
  /// what it is about when the others are left out.
  final String text;
}

final _headingLine = RegExp(r'^#{1,6}\s+(.*)$');

/// The note cut at its headings, and long sections cut again between paragraphs.
List<NotePiece> notePieces(String markdown) {
  final pieces = <NotePiece>[];
  var heading = '', headingLine = '';
  var paragraphs = <String>[];
  var lines = <String>[];
  var inCode = false;

  void endParagraph() {
    if (lines.isEmpty) return;
    paragraphs.addAll(_shortEnough(lines.join('\n')));
    lines = [];
  }

  void endSection() {
    endParagraph();
    var text = headingLine;
    var isEmpty = true;
    for (final paragraph in paragraphs) {
      if (!isEmpty && text.length + paragraph.length > _pieceCharacters) {
        pieces.add(NotePiece(heading, text));
        text = headingLine;
        isEmpty = true;
      }
      text = text.isEmpty ? paragraph : '$text\n\n$paragraph';
      isEmpty = false;
    }
    if (text.isNotEmpty) pieces.add(NotePiece(heading, text));
    paragraphs = [];
  }

  for (final line in markdown.replaceAll('\r\n', '\n').split('\n')) {
    if (line.trimLeft().startsWith('```')) inCode = !inCode;
    final found = inCode ? null : _headingLine.firstMatch(line);
    if (found != null) {
      endSection();
      heading = found[1]!.trim();
      headingLine = line.trim();
    } else if (line.trim().isEmpty && !inCode) {
      endParagraph();
    } else {
      lines.add(line);
    }
  }
  endSection();
  return pieces;
}

/// A paragraph with no end (text pasted from a PDF) is cut after a sentence, else after a word.
List<String> _shortEnough(String paragraph) {
  final parts = <String>[];
  var rest = paragraph;
  while (rest.length > _pieceCharacters) {
    var cut = 0;
    for (final end in const ['. ', '\n', '? ', '! ', '। ']) {
      cut = max(cut, rest.lastIndexOf(end, _pieceCharacters - 2) + 1);
    }
    if (cut < _pieceCharacters ~/ 2) cut = max(cut, rest.lastIndexOf(' ', _pieceCharacters) + 1);
    if (cut <= 0) cut = _pieceCharacters;
    parts.add(rest.substring(0, cut).trimRight());
    rest = rest.substring(cut).trimLeft();
  }
  if (rest.isNotEmpty) parts.add(rest);
  return parts;
}

/// Thambi can say where to look when the part it needs was left out.
String _headingList(List<NotePiece> pieces) {
  final names = <String>{for (final piece in pieces) if (piece.heading.isNotEmpty) piece.heading};
  if (names.isEmpty) return '';
  final list = names.join('; ');
  return 'All headings of the note: ${list.length > 1500 ? '${list.substring(0, 1500)} ...' : list}\n\n';
}

List<int> _scores(List<NotePiece> pieces, String question) {
  final wanted = searchWords(question);
  return [for (final piece in pieces) _score(piece, wanted)];
}

/// One point for each word of the question found in the piece, two when it is in the heading.
int _score(NotePiece piece, Set<String> wanted) {
  if (wanted.isEmpty) return 0;
  final inHeading = searchWords(piece.heading), inText = searchWords(piece.text);
  var score = 0;
  for (final word in wanted) {
    if (inHeading.any((other) => sameWord(word, other))) {
      score += 2;
    } else if (inText.any((other) => sameWord(word, other))) {
      score += 1;
    }
  }
  return score;
}

final _word = RegExp(r'[\p{L}\p{M}\p{N}]+', unicode: true);

/// The words that say what a text is about: small letters, simple English endings taken off.
Set<String> searchWords(String text) {
  final words = <String>{};
  for (final match in _word.allMatches(text.toLowerCase())) {
    final word = match[0]!;
    if (word.length < 2 && int.tryParse(word) == null) continue;
    if (_stopWords.contains(word)) continue;
    words.add(_withoutEnding(word));
  }
  return words;
}

/// The same word, or one with a longer ending. Tamil and Hindi put endings on the word itself:
/// "டெட்லாக்" and "டெட்லாக்கின்" are the same thing.
bool sameWord(String a, String b) {
  if (a == b) return true;
  final (short, long) = a.length < b.length ? (a, b) : (b, a);
  if (short.isEmpty) return false;
  // Three signs are enough to know a word in an Indian script; "cat" also starts "category".
  final enough = short.codeUnitAt(0) >= 0x0900 ? 3 : 4;
  return short.length >= enough && long.length - short.length <= 8 && long.startsWith(short);
}

final _plainLetters = RegExp(r'^[a-z]+$');

/// The English endings and the small words are those of the Mac's library search
/// (StudyLibrary.swift); a last "e" goes too, so "page", "pages" and "paging" are one word. A Tamil
/// word loses the last sign, which changes when it gets an ending: "நேரம்" and "நேரத்தின்" both
/// start with "நேர".
String _withoutEnding(String word) {
  if (!_plainLetters.hasMatch(word)) {
    if (word.length <= 4 || !word.endsWith('்')) return word;
    return word.substring(0, word.length - (word.endsWith('ம்') ? 2 : 1));
  }
  if (word.length > 4) {
    for (final (ending, instead) in const [('ies', 'y'), ('sses', 'ss'), ('ing', ''), ('ed', ''), ('es', ''), ('s', '')]) {
      if (word.endsWith(ending) && word.length - ending.length >= 3 && !(ending == 's' && word.endsWith('ss'))) {
        return word.substring(0, word.length - ending.length) + instead;
      }
    }
  }
  return word.length >= 4 && word.endsWith('e') ? word.substring(0, word.length - 1) : word;
}

const _stopWords = {
  'a', 'an', 'the', 'and', 'or', 'but', 'if', 'of', 'to', 'in', 'on', 'at', 'by', 'for', 'with', 'from', //
  'is', 'are', 'was', 'were', 'be', 'been', 'being', 'it', 'its', 'this', 'that', 'these', 'those',
  'as', 'into', 'than', 'then', 'so', 'such', 'can', 'could', 'will', 'would', 'should', 'may', 'might',
  'do', 'does', 'did', 'has', 'have', 'had', 'not', 'no', 'what', 'which', 'who', 'whom', 'how', 'why',
  'when', 'where', 'i', 'me', 'my', 'you', 'your', 'we', 'our', 'they', 'them', 'their', 'he', 'she',
  'his', 'her', 'there', 'here', 'also', 'about', 'explain', 'tell', 'please', 'thambi', 'give', 'show',
  'define', 'describe', 'between', 'all', 'any', 'some', 'each', 'more', 'most', 'very', 'just', 'only',
  'write', 'answer', 'assignment', 'words', 'word', 'marks', 'mark', 'notes', 'note', 'make', 'summary', 'summarise',
  'summarize', 'short', 'detail', 'detailed', 'example', 'examples', 'question', 'questions', 'difference', 'compare',
  // The small words of a question in Tamil and Hindi: "what is", "how", "about", "and", "this".
  'என்ன', 'என்றால்', 'எப்படி', 'ஏன்', 'பற்றி', 'மற்றும்', 'ஒரு', 'இது', 'அது', 'இந்த', 'அந்த', 'சொல்லு', 'விளக்கு', 'விளக்குக',
  'क्या', 'है', 'हैं', 'का', 'की', 'के', 'में', 'से', 'और', 'को', 'पर', 'एक', 'यह', 'वह', 'कैसे', 'क्यों', 'बताओ', 'समझाओ', 'समझाइए',
};
