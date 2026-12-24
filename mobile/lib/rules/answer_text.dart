// An answer or a note as plain words: for the clipboard, where "**" and "##" would only be in the
// way. Real bullets, and tables with tabs, so they paste into Word or a spreadsheet as a table.
// The same as the Mac's Copy. Pure Dart, unit-tested.
import 'markdown_blocks.dart';

String plainAnswer(String markdown) {
  final out = StringBuffer();
  BlockKind? last;
  for (final block in parseBlocks(markdown)) {
    if (last != null) out.write(_isItem(last) && _isItem(block.kind) ? '\n' : '\n\n');
    out.write(switch (block.kind) {
      BlockKind.bullet => '${'  ' * block.level}• ${plainText(block.text)}',
      BlockKind.numbered => '${'  ' * block.level}${block.number}. ${plainText(block.text)}',
      BlockKind.table => [for (final row in block.rows) [for (final cell in row) plainText(cell)].join('\t')].join('\n'),
      BlockKind.code => block.text,
      BlockKind.divider => '---',
      BlockKind.heading || BlockKind.paragraph || BlockKind.quote => plainText(block.text),
    });
    last = block.kind;
  }
  return out.toString();
}

bool _isItem(BlockKind kind) => kind == BlockKind.bullet || kind == BlockKind.numbered;

/// An answer kept as a note: the question becomes its title, as on the Mac.
String noteFromAnswer(String question, String answer) {
  final title = question.replaceAll(RegExp(r'\s+'), ' ').trim();
  return '# ${title.length > 80 ? '${title.substring(0, 80).trimRight()} ...' : title}\n\n${answer.trim()}\n';
}
