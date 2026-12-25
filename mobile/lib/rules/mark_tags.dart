// The tags Thambi writes to mark a picture, "[MARK:box:120,80,460,150:loop body]", and how they are
// taken out of an answer. The same grammar as on the computer (SpeechTimedTags.swift,
// Core/Tags/TimedTags.cs), tested against the same table (Tests/fixtures/marks/table.json). A tag
// that is not exactly right disappears: it is never shown, and never drawn at a guessed place.
// Pure Dart, unit-tested.

/// What can be marked, by the word in its tag. The spotlight is only for the computer's screen.
enum MarkKind {
  box(4),
  underline(4),
  circle(3),
  highlight(4),
  arrow(4),
  number(2),
  bracket(4),
  spotlight(4),
  tick(2),
  cross(2);

  const MarkKind(this.numberCount);

  /// How many numbers its tag has.
  final int numberCount;
}

/// A mark as Thambi wrote it, in the pixels of the picture, from its top left corner.
class MarkTag {
  const MarkTag(this.kind, this.numbers, {this.label = '', this.screen});
  final MarkKind kind;

  /// A region: x1, y1, x2, y2. An arrow: from x, y, to x, y. A circle: centre x, y, radius.
  /// A number, a tick and a cross: x, y.
  final List<double> numbers;
  final String label;

  /// Which picture, counted from 1. The computer has screens instead, hence the name in the tag.
  final int? screen;
}

const maxMarks = 12;
const _maxLabelCharacters = 40;
const _largestNumber = 20000;

final _kinds = MarkKind.values.asNameMap();

/// The last part catches every mark tag that is no good, so a mistake is never shown. One that was
/// never closed goes only as far as it looks like a tag: the sentence after it stays.
final _tag = RegExp(
  r'\[STEP(?::?\s*\d*)?\]'
  '|\\[MARK:(${_kinds.keys.join('|')})'
  r':([0-9.,\s\-]+?)(?::(?!screen\d+\])([^\]:]*?))?(?::screen(\d+))?\]'
  r'|\[MARK\b(?:[^\[\]\r\n]{0,160}\]|[\p{L}\p{M}\p{N}_:.,\-]*(?:\s+[0-9.,:\-]+[\p{L}\p{M}\p{N}_]*)*)',
  caseSensitive: false,
  unicode: true,
);

/// The beginning of a tag at the end of an answer that was stopped just there. One that got as far
/// as its numbers is caught above.
final _begun = RegExp(r'\[(?:M(?:AR?)?|S(?:T(?:E(?:P[:\s\d]*)?)?)?)?$', caseSensitive: false);

/// The same while the answer is still being written, with everything a tag may still become.
final _unfinished = RegExp(r'\[(?:M(?:A(?:R(?:K[^\[\]\r\n]{0,200})?)?)?|S(?:T(?:E(?:P[^\[\]\r\n]{0,12})?)?)?)?$', caseSensitive: false);

final _spaceAtEnd = RegExp(r'[ \t]+$');
final _wordAtEnd = RegExp(r'[\p{L}\p{M})\]*"”’]([.!?:।]?)$', unicode: true);
final _onlyNumber = RegExp(r'^[0-9#.) ]*$');
final _character = RegExp(r'\P{M}\p{M}*', unicode: true);

/// [text] without its tags. [onTag] gets each good one, in order, and gives what is shown in its
/// place: nothing for most, "(1)" for a number. While [isWriting], a tag that has only begun to
/// arrive is held back.
String takeMarks(String text, String Function(MarkTag tag) onTag, {bool isWriting = false}) {
  if (!text.contains('[')) return text;
  final whole = text.replaceFirst(isWriting ? _unfinished : _begun, '');
  var out = '', position = 0, count = 0;
  for (final match in _tag.allMatches(whole)) {
    out += whole.substring(position, match.start);
    position = match.end;
    final tag = count < maxMarks ? _read(match) : null;
    if (tag != null) count++;
    // The space around the tag goes with it.
    out = out.replaceFirst(_spaceAtEnd, '');
    while (position < whole.length && (whole[position] == ' ' || whole[position] == '\t')) {
      position++;
    }
    out = _with(out, tag == null ? '' : onTag(tag));
    if (position == whole.length) break;
    final next = whole[position], isLineStart = out.isEmpty || out.endsWith('\n');
    if (isLineStart) {
      // The tag had the line to itself.
      if (next == '\n') position++;
    } else if (!'\r\n.,!?:;)'.contains(next)) {
      out += ' ';
    }
  }
  return out + whole.substring(position);
}

/// [words] after [out], inside the sentence it belongs to: "It is read (1)." and not "It is read. (1)".
String _with(String out, String words) {
  if (words.isEmpty) return out;
  if (out.isEmpty || out.endsWith('\n')) return '$out$words';
  final stop = _wordAtEnd.firstMatch(out)?[1] ?? '';
  return '${out.substring(0, out.length - stop.length)} $words$stop';
}

MarkTag? _read(RegExpMatch match) {
  final kind = _kinds[match[1]?.toLowerCase()];
  if (kind == null) return null;
  final numbers = [for (final part in (match[2] ?? '').split(',')) ?double.tryParse(part.trim())];
  if (numbers.length != kind.numberCount || numbers.any((n) => !(n >= 0 && n <= _largestNumber))) return null;
  var label = (match[3] ?? '').replaceAll(RegExp(r'\s+'), ' ').trim();
  // The app counts the numbers: one that Thambi wrote all the same would only disagree.
  if (kind == MarkKind.number && _onlyNumber.hasMatch(label)) label = '';
  label = _character.allMatches(label).take(_maxLabelCharacters).map((c) => c[0]).join();
  return MarkTag(kind, numbers, label: label, screen: int.tryParse(match[4] ?? ''));
}
