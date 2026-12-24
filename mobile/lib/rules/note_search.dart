// Searching the student's notes on the phone: every word has to be somewhere in the title or the
// text. Capital letters and accents do not matter, and Tamil and Hindi are found however their
// vowel signs were typed. Pure Dart, unit-tested, and quick enough to run at every key press.
import 'markdown_blocks.dart';

// ---------------------------------------------------------------- comparing letters

const _accented = {
  'a': 'àáâãäåāăąǎǟǡǻȁȃȧḁạảấầẩẫậắằẳẵặ',
  'b': 'ḃḅḇ',
  'c': 'çćĉċčḉ',
  'd': 'ďḋḍḏḑḓ',
  'e': 'èéêëēĕėęěȅȇȩḕḗḙḛḝẹẻẽếềểễệ',
  'f': 'ḟ',
  'g': 'ĝğġģǧǵḡ',
  'h': 'ĥȟḣḥḧḩḫẖ',
  'i': 'ìíîïĩīĭįǐȉȋḭḯỉị',
  'j': 'ĵǰ',
  'k': 'ķǩḱḳḵ',
  'l': 'ĺļľḷḹḻḽ',
  'm': 'ḿṁṃ',
  'n': 'ñńņňǹṅṇṉṋ',
  'o': 'òóôõöōŏőơǒǫǭȍȏȫȭȯȱṍṏṑṓọỏốồổỗộớờởỡợ',
  'p': 'ṕṗ',
  'r': 'ŕŗřȑȓṙṛṝṟ',
  's': 'śŝşšșṡṣṥṧṩ',
  't': 'ţťțṫṭṯṱẗ',
  'u': 'ùúûüũūŭůűųưǔǖǘǚǜȕȗṳṵṷṹṻụủứừửữự',
  'v': 'ṽṿ',
  'w': 'ŵẁẃẅẇẉẘ',
  'x': 'ẋẍ',
  'y': 'ýÿŷȳẏẙỳỵỷỹ',
  'z': 'źżžẑẓẕ',
};

/// Letters that are written with others: the way to type them without their own key.
const _others = {
  'ß': 'ss', 'æ': 'ae', 'œ': 'oe', 'ø': 'o', 'đ': 'd', 'ð': 'd', 'þ': 'th', 'ł': 'l', 'ħ': 'h', 'ı': 'i', 'ŧ': 't', 'ŋ': 'n',
  '\u2018': "'", '\u2019': "'", '\u201C': '"', '\u201D': '"',
};

/// Vowel signs that can be stored as one character or as two: here always as two. The dot under a Hindi
/// letter (nukta) is left out like an accent.
const _indian = {
  0x0929: [0x0928], 0x0931: [0x0930], 0x0934: [0x0933], 0x0958: [0x0915], 0x0959: [0x0916], 0x095A: [0x0917], 0x095B: [0x091C],
  0x095C: [0x0921], 0x095D: [0x0922], 0x095E: [0x092B], 0x095F: [0x092F], 0x093C: <int>[],
  0x09CB: [0x09C7, 0x09BE], 0x09CC: [0x09C7, 0x09D7],
  0x0B4B: [0x0B47, 0x0B3E], 0x0B4C: [0x0B47, 0x0B57],
  0x0B94: [0x0B92, 0x0BD7], 0x0BCA: [0x0BC6, 0x0BBE], 0x0BCB: [0x0BC7, 0x0BBE], 0x0BCC: [0x0BC6, 0x0BD7],
  0x0C48: [0x0C46, 0x0C56],
  0x0CC0: [0x0CBF, 0x0CD5], 0x0CC7: [0x0CC6, 0x0CD5], 0x0CC8: [0x0CC6, 0x0CD6], 0x0CCA: [0x0CC6, 0x0CC2], 0x0CCB: [0x0CC6, 0x0CC2, 0x0CD5],
  0x0D4A: [0x0D46, 0x0D3E], 0x0D4B: [0x0D47, 0x0D3E], 0x0D4C: [0x0D46, 0x0D57],
};

final Map<String, String> _plain = {
  for (final MapEntry(key: letter, value: marked) in _accented.entries)
    for (final one in marked.split('')) one: letter,
  ..._others,
  for (final MapEntry(key: code, value: parts) in _indian.entries) String.fromCharCode(code): String.fromCharCodes(parts),
};

/// Everything [_plain] knows, and what is dropped: loose accents and characters nobody can see.
final _special = RegExp('[\u00DF-\u024F\u0300-\u036F\u0929\u0931\u0934\u093C\u0958-\u095F\u09CB\u09CC\u0B4B\u0B4C\u0B94\u0BCA-\u0BCC\u0C48\u0CC0\u0CC7\u0CC8\u0CCA\u0CCB\u0D4A-\u0D4C\u1E00-\u1EFF\u200B-\u200F\u2018\u2019\u201C\u201D\u2060\uFEFF]');
final _dropped = RegExp('[\u0300-\u036F\u200B-\u200F\u2060\uFEFF]');

/// [text] as it is compared: small letters, no accents.
String foldText(String text) => text.toLowerCase().replaceAllMapped(_special, (m) => _plain[m[0]!] ?? (_dropped.hasMatch(m[0]!) ? '' : m[0]!));

/// The words of a search, ready to compare.
List<String> searchWords(String query) => {for (final word in foldText(query).split(_space)) if (word.isNotEmpty) word}.toList();
final _space = RegExp(r'\s+');

// ---------------------------------------------------------------- one note, ready to search

/// Everything about it is worked out when it is first needed: a list only needs the titles of the
/// notes on the screen, a search the words of all of them.
class NoteText {
  NoteText(this.id, this.markdown, this.updatedAt);
  final String id;
  final String markdown;
  final String updatedAt;

  late final List<Block> _blocks = parseBlocks(markdown);
  late final String title = titleOfBlocks(_blocks);
  late final int minutes = (wordCount(markdown) / 200).ceil().clamp(1, 999);

  /// What each block of the note says, without marks. The place in the list is the block's number.
  late final List<String> lines = [for (final block in _blocks) _lineOf(block)];

  /// The block that is already shown as the title, or -1.
  late final int _titleLine = _blocks.indexWhere((b) => b.kind == BlockKind.heading);

  late final String _foldedTitle = foldText(title);
  late final List<String> _foldedLines = [for (final line in lines) foldText(line)];
  late final String _all = '$_foldedTitle\n${_foldedLines.join('\n')}';

  static String _lineOf(Block block) {
    final text = switch (block.kind) {
      BlockKind.table => [for (final row in block.rows) row.map(plainText).join(' ')].join(' '),
      BlockKind.code => block.text,
      _ => plainText(block.text),
    };
    return text.replaceAll(_space, ' ').trim();
  }
}

/// All notes, read again only when they changed.
class NoteShelf {
  Map<String, NoteText> _known = {};

  List<NoteText> update(Iterable<(String id, String markdown, String updatedAt)> notes) {
    final next = <String, NoteText>{};
    for (final (id, markdown, updatedAt) in notes) {
      final old = _known[id];
      next[id] = old != null && old.updatedAt == updatedAt && old.markdown.length == markdown.length ? old : NoteText(id, markdown, updatedAt);
    }
    _known = next;
    return next.values.toList();
  }
}

// ---------------------------------------------------------------- searching

/// Characters [start] up to, not with, [end].
typedef Marked = (int start, int end);

/// One note that was found. What is drawn is worked out only for the rows on the screen.
class NoteHit {
  NoteHit(this.note, this._words, this.block);
  final NoteText note;
  final List<String> _words;

  /// The block with the match, or null when only the title has it.
  final int? block;

  late final List<Marked> titleMarks = marksIn(note.title, _words);
  late final (String, List<Marked>) _piece = _pieceOf(block);

  /// A piece of that block around the match.
  String get line => _piece.$1;
  List<Marked> get lineMarks => _piece.$2;

  (String, List<Marked>) _pieceOf(int? block) {
    if (block == null) return ('', const []);
    final whole = note.lines[block];
    return excerpt(whole, marksIn(whole, _words));
  }
}

/// The notes that hold every word of [query]. Those with it in the title come first; otherwise the
/// order of [notes] stays.
List<NoteHit> searchNotes(List<NoteText> notes, String query) {
  final words = searchWords(query);
  if (words.isEmpty) return const [];
  final ranked = <List<NoteHit>>[[], [], []];
  for (final note in notes) {
    if (!words.every(note._all.contains)) continue;
    final inTitle = words.where(note._foldedTitle.contains).length;
    int? best;
    var most = 0;
    for (var i = 0; i < note._foldedLines.length && most < words.length; i++) {
      if (i == note._titleLine) continue;
      final line = note._foldedLines[i];
      final count = words.where(line.contains).length;
      if (count > most) {
        most = count;
        best = i;
      }
    }
    ranked[inTitle == words.length ? 0 : (inTitle > 0 ? 1 : 2)].add(NoteHit(note, words, best));
  }
  return [for (final group in ranked) ...group];
}

final _vowelSign = RegExp(r'\p{M}', unicode: true);
const _hindiJoin = 0x094D;

/// Where [words] (from [searchWords]) are in [text]. A mark never ends in the middle of a letter:
/// the vowel sign after a Tamil or Hindi letter belongs to it.
List<Marked> marksIn(String text, List<String> words) {
  // For each character of the folded text, the one of [text] it came from.
  final folded = StringBuffer(), from = <int>[];
  var at = 0;
  for (final rune in text.runes) {
    final letter = String.fromCharCode(rune), plain = foldText(letter);
    folded.write(plain);
    for (var i = 0; i < plain.length; i++) {
      from.add(at);
    }
    at += letter.length;
  }
  final line = folded.toString();
  final found = <Marked>[];
  for (final word in words) {
    for (var i = line.indexOf(word); i >= 0; i = line.indexOf(word, i + word.length)) {
      final last = from[i + word.length - 1];
      found.add(_wholeLetters(text, from[i], last + 1));
    }
  }
  found.sort((a, b) => a.$1 != b.$1 ? a.$1.compareTo(b.$1) : a.$2.compareTo(b.$2));
  final marks = <Marked>[];
  for (final (start, end) in found) {
    if (marks.isNotEmpty && start <= marks.last.$2) {
      if (end > marks.last.$2) marks[marks.length - 1] = (marks.last.$1, end);
    } else {
      marks.add((start, end));
    }
  }
  return marks;
}

Marked _wholeLetters(String text, int start, int end) {
  bool belongs(int i) => _vowelSign.hasMatch(text[i]) || _isInvisible(text.codeUnitAt(i)) || _isSecondHalf(text.codeUnitAt(i));
  while (start > 0 && belongs(start)) {
    start--;
  }
  while (end < text.length && (belongs(end) || text.codeUnitAt(end - 1) == _hindiJoin)) {
    end++;
  }
  return (start, end);
}

bool _isInvisible(int unit) => unit == 0x200C || unit == 0x200D;
bool _isSecondHalf(int unit) => unit >= 0xDC00 && unit <= 0xDFFF;

/// A piece of a long line with the first match in it, cut between words, and the marks moved along.
(String, List<Marked>) excerpt(String line, List<Marked> marks, {int before = 40, int length = 160}) {
  if (line.length <= length) return (line, marks);
  final first = marks.isEmpty ? 0 : marks.first.$1;
  var start = first <= before ? 0 : first - before;
  if (start > 0) {
    final space = line.indexOf(' ', start);
    start = space >= 0 && space < first ? space + 1 : first;
  }
  var end = start + length < line.length ? start + length : line.length;
  if (end < line.length) {
    final space = line.lastIndexOf(' ', end);
    final least = marks.isEmpty ? start : marks.first.$2;
    if (space > least) {
      end = space;
    } else {
      if (end < least) end = least;
      while (end < line.length && _isSecondHalf(line.codeUnitAt(end))) {
        end++;
      }
    }
  }
  final lead = start > 0 ? '…' : '', tail = end < line.length ? '…' : '';
  final moved = lead.length - start;
  return (
    '$lead${line.substring(start, end)}$tail',
    [for (final (from, to) in marks) if (from >= start && from < end) (from + moved, (to > end ? end : to) + moved)],
  );
}
