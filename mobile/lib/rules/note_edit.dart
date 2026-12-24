// The three buttons above the keyboard in the note editor: heading, list and bold. Each takes the
// text and what is selected, and gives both back. Pressing it again takes the marks off again.
// Pure Dart, unit-tested.

/// A text and the selected part of it. [start] and [end] are the same when nothing is selected.
class Edited {
  const Edited(this.text, this.start, this.end);
  final String text;
  final int start;
  final int end;

  @override
  bool operator ==(Object other) => other is Edited && other.text == text && other.start == start && other.end == end;
  @override
  int get hashCode => Object.hash(text, start, end);
  @override
  String toString() => '"${text.substring(0, start)}[${text.substring(start, end)}]${text.substring(end)}"';
}

final _headingMark = RegExp(r'^#{1,6}[ \t]+');
final _listMark = RegExp(r'^[ \t]*[-*+][ \t]+');
final _anyMark = RegExp(r'^(#{1,6}[ \t]+|[ \t]*([-*+]|\d{1,3}[.)])[ \t]+)');

/// Every selected line becomes a heading, or plain text again when all of them are one.
Edited toggleHeading(String text, int start, int end) => _toggleLines(text, start, end, _headingMark, '## ');

/// Every selected line becomes a list item, or plain text again when all of them are one.
Edited toggleList(String text, int start, int end) => _toggleLines(text, start, end, _listMark, '- ');

Edited _toggleLines(String text, int start, int end, RegExp has, String mark) {
  final (from, to) = _inside(text, start, end);
  final first = from == 0 ? 0 : text.lastIndexOf('\n', from - 1) + 1;
  final next = text.indexOf('\n', to);
  final last = next < 0 ? text.length : next;
  final lines = text.substring(first, last).split('\n');
  final filled = lines.where((line) => line.trim().isNotEmpty);
  final off = filled.isNotEmpty && filled.every(has.hasMatch);

  final out = <String>[];
  var newStart = from, newEnd = to;
  var at = first; // where this line starts in the old text
  for (final line in lines) {
    final String old, fresh;
    if (off) {
      old = has.firstMatch(line)?[0] ?? '';
      fresh = '';
    } else if (line.trim().isEmpty && lines.length > 1) {
      old = fresh = ''; // the empty lines between paragraphs stay empty
    } else if (has.hasMatch(line)) {
      old = fresh = '';
    } else {
      old = _anyMark.firstMatch(line)?[0] ?? ''; // a heading becomes a list item, not both
      fresh = mark;
    }
    out.add('$fresh${line.substring(old.length)}');
    // Both ends of the selection stay on the letter they were on.
    if (from > at || (from == at && old.isEmpty)) newStart += fresh.length - (from - at < old.length ? from - at : old.length);
    if (to > at || (to == at && old.isEmpty)) newEnd += fresh.length - (to - at < old.length ? to - at : old.length);
    at += line.length + 1;
  }
  final result = text.replaceRange(first, last, out.join('\n'));
  if (newStart > newEnd) newStart = newEnd;
  return Edited(result, newStart, newEnd);
}

/// The selected words become bold, or plain again. With nothing selected the marks are put around
/// the place where the student goes on typing.
Edited toggleBold(String text, int start, int end) {
  var (from, to) = _inside(text, start, end);
  // Spaces at the ends stay outside: "** word**" would not be bold.
  while (from < to && text[from].trim().isEmpty) {
    from++;
  }
  while (to > from && text[to - 1].trim().isEmpty) {
    to--;
  }
  final around = from >= 2 && text.substring(from - 2, from) == '**' && text.startsWith('**', to);
  if (around) return Edited(text.replaceRange(to, to + 2, '').replaceRange(from - 2, from, ''), from - 2, to - 2);
  if (from == to) return Edited(text.replaceRange(from, to, '****'), from + 2, from + 2);

  final chosen = text.substring(from, to);
  if (chosen.length > 4 && chosen.startsWith('**') && chosen.endsWith('**') && !chosen.substring(2, chosen.length - 2).contains('**')) {
    return Edited(text.replaceRange(from, to, chosen.substring(2, chosen.length - 2)), from, to - 4);
  }
  // Bold ends with its line, so each line gets its own marks, after "- " or "## ".
  final bold = chosen.split('\n').map((line) {
    final mark = _anyMark.firstMatch(line)?[0] ?? '', words = line.substring(mark.length).trimRight().replaceAll('**', '');
    return words.trim().isEmpty ? line : '$mark**$words**';
  }).join('\n');
  final single = !chosen.contains('\n') && !_anyMark.hasMatch(chosen);
  return Edited(text.replaceRange(from, to, bold), single ? from + 2 : from, from + bold.length - (single ? 2 : 0));
}

/// A field without the cursor says -1: then the end of the text counts.
(int, int) _inside(String text, int start, int end) {
  if (start < 0 || end < 0) return (text.length, text.length);
  final a = start.clamp(0, text.length), b = end.clamp(0, text.length);
  return a <= b ? (a, b) : (b, a);
}
