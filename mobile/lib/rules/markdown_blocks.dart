// Markdown notes as a list of blocks, the same kinds as the Mac's NoteBlocks.swift: heading,
// paragraph, bullet, numbered, quote, code, divider, table. Used to remember where the student
// stopped reading (block index) and to build PDF and Word files. Pure Dart, unit-tested.

enum BlockKind { heading, paragraph, bullet, numbered, quote, code, divider, table }

class Block {
  const Block(this.kind, this.text, {this.level = 0, this.number = 0, this.rows = const []});
  final BlockKind kind;
  final String text;
  /// Heading level 1-3, or list nesting depth.
  final int level;
  final int number;
  final List<List<String>> rows;

  @override
  String toString() => '$kind($level,$number): $text${rows.isEmpty ? '' : ' $rows'}';
}

/// A piece of inline text with its style.
class Run {
  const Run(this.text, {this.bold = false, this.italic = false, this.code = false});
  final String text;
  final bool bold;
  final bool italic;
  final bool code;

  @override
  bool operator ==(Object other) => other is Run && other.text == text && other.bold == bold && other.italic == italic && other.code == code;
  @override
  int get hashCode => Object.hash(text, bold, italic, code);
  @override
  String toString() => '${bold ? 'B' : ''}${italic ? 'I' : ''}${code ? 'C' : ''}"$text"';
}

final _heading = RegExp(r'^(#{1,6})\s+(.*)$');
final _bullet = RegExp(r'^(\s*)[-*+]\s+(.*)$');
final _numbered = RegExp(r'^(\s*)(\d{1,3})[.)]\s+(.*)$');
final _divider = RegExp(r'^\s*([-*_])(\s*\1){2,}\s*$');
final _tableRule = RegExp(r'^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$');

List<Block> parseBlocks(String markdown) {
  final lines = markdown.replaceAll('\r\n', '\n').split('\n');
  final blocks = <Block>[];
  final paragraph = <String>[];
  void flush() {
    if (paragraph.isNotEmpty) {
      blocks.add(Block(BlockKind.paragraph, paragraph.join(' ').trim()));
      paragraph.clear();
    }
  }

  var i = 0;
  while (i < lines.length) {
    final line = lines[i];
    if (line.trim().isEmpty) {
      flush();
      i++;
      continue;
    }
    if (line.trimLeft().startsWith('```')) {
      flush();
      final code = <String>[];
      i++;
      while (i < lines.length && !lines[i].trimLeft().startsWith('```')) {
        code.add(lines[i]);
        i++;
      }
      blocks.add(Block(BlockKind.code, code.join('\n')));
      i++;
      continue;
    }
    // A table: a row of cells followed by a |---| rule.
    if (line.contains('|') && i + 1 < lines.length && _tableRule.hasMatch(lines[i + 1])) {
      flush();
      final rows = <List<String>>[_cells(line)];
      i += 2;
      while (i < lines.length && lines[i].contains('|') && lines[i].trim().isNotEmpty) {
        rows.add(_cells(lines[i]));
        i++;
      }
      blocks.add(Block(BlockKind.table, '', rows: rows));
      continue;
    }
    final heading = _heading.firstMatch(line);
    if (heading != null) {
      flush();
      blocks.add(Block(BlockKind.heading, heading[2]!.trim(), level: heading[1]!.length.clamp(1, 3)));
    } else if (_divider.hasMatch(line)) {
      flush();
      blocks.add(const Block(BlockKind.divider, ''));
    } else if (_bullet.hasMatch(line)) {
      flush();
      final m = _bullet.firstMatch(line)!;
      blocks.add(Block(BlockKind.bullet, m[2]!.trim(), level: m[1]!.length ~/ 2));
    } else if (_numbered.hasMatch(line)) {
      flush();
      final m = _numbered.firstMatch(line)!;
      blocks.add(Block(BlockKind.numbered, m[3]!.trim(), level: m[1]!.length ~/ 2, number: int.parse(m[2]!)));
    } else if (line.trimLeft().startsWith('>')) {
      flush();
      blocks.add(Block(BlockKind.quote, line.trimLeft().substring(1).trim()));
    } else {
      paragraph.add(line.trim());
    }
    i++;
  }
  flush();
  return blocks;
}

List<String> _cells(String line) {
  var text = line.trim();
  if (text.startsWith('|')) text = text.substring(1);
  if (text.endsWith('|')) text = text.substring(0, text.length - 1);
  return text.split('|').map((c) => c.trim()).toList();
}

/// **bold**, *italic* / _italic_, `code`. Links keep only their text.
List<Run> parseRuns(String text) {
  final plain = text.replaceAllMapped(RegExp(r'\[([^\]]+)\]\([^)]*\)'), (m) => m[1]!);
  final runs = <Run>[];
  final pattern = RegExp(r'(\*\*([^*]+)\*\*|`([^`]+)`|\*([^*\s][^*]*)\*|_([^_\s][^_]*)_)');
  var last = 0;
  for (final m in pattern.allMatches(plain)) {
    if (m.start > last) runs.add(Run(plain.substring(last, m.start)));
    if (m[2] != null) {
      runs.add(Run(m[2]!, bold: true));
    } else if (m[3] != null) {
      runs.add(Run(m[3]!, code: true));
    } else {
      runs.add(Run(m[4] ?? m[5]!, italic: true));
    }
    last = m.end;
  }
  if (last < plain.length) runs.add(Run(plain.substring(last)));
  return runs;
}

String plainText(String text) => parseRuns(text).map((r) => r.text).join();

/// The note's title: the first heading, else the first words.
String titleOf(String markdown, {String fallback = 'Untitled'}) {
  final blocks = parseBlocks(markdown);
  for (final b in blocks) {
    if (b.kind == BlockKind.heading) return plainText(b.text);
  }
  for (final b in blocks) {
    if (b.text.isNotEmpty) {
      final words = plainText(b.text).split(' ');
      return words.take(8).join(' ');
    }
  }
  return fallback;
}

/// Words in a note, for "6 min read".
int wordCount(String markdown) => RegExp(r'[\p{L}\p{N}]+', unicode: true).allMatches(markdown).length;
