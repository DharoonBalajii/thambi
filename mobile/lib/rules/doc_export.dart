// Turns a note into a PDF or a Word (.docx) file on the phone. Nothing is uploaded: the server
// only ever has the Markdown. Both files are built in memory and the smaller one is offered
// first. Pure Dart (pdf and archive packages), unit-tested.
import 'dart:convert';
import 'dart:typed_data';

import 'package:archive/archive.dart';
import 'package:pdf/pdf.dart';
import 'package:pdf/widgets.dart' as pw;

import 'markdown_blocks.dart';

enum ExportFormat { pdf, docx }

class ExportedFile {
  const ExportedFile(this.format, this.bytes, this.fileName);
  final ExportFormat format;
  final Uint8List bytes;
  final String fileName;
  String get mimeType => format == ExportFormat.pdf ? 'application/pdf' : 'application/vnd.openxmlformats-officedocument.wordprocessingml.document';
}

/// The smaller file first; on a tie, PDF (it looks the same everywhere).
List<ExportedFile> smallerFirst(ExportedFile pdf, ExportedFile docx) => docx.bytes.length < pdf.bytes.length ? [docx, pdf] : [pdf, docx];

/// A safe file name from a title: letters, digits, spaces and dashes, at most 60 characters.
String fileNameFor(String title, ExportFormat format) {
  var base = title.replaceAll(RegExp(r'[^\p{L}\p{N} _-]', unicode: true), '').replaceAll(RegExp(r'\s+'), ' ').trim();
  if (base.isEmpty) base = 'Thambi note';
  if (base.length > 60) base = base.substring(0, 60).trim();
  return '$base.${format == ExportFormat.pdf ? 'pdf' : 'docx'}';
}

// ---------------------------------------------------------------- Word

String _xml(String text) => text.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');

String _runsXml(String text, {bool forceBold = false, bool mono = false}) {
  final buffer = StringBuffer();
  for (final run in parseRuns(text)) {
    final props = StringBuffer();
    if (run.bold || forceBold) props.write('<w:b/>');
    if (run.italic) props.write('<w:i/>');
    if (run.code || mono) props.write('<w:rFonts w:ascii="Courier New" w:hAnsi="Courier New"/>');
    buffer.write('<w:r>${props.isEmpty ? '' : '<w:rPr>$props</w:rPr>'}<w:t xml:space="preserve">${_xml(run.text)}</w:t></w:r>');
  }
  return buffer.toString();
}

String _paragraph(String inner, {String? style, int indentTwips = 0}) {
  final props = StringBuffer();
  if (style != null) props.write('<w:pStyle w:val="$style"/>');
  if (indentTwips > 0) props.write('<w:ind w:left="$indentTwips"/>');
  return '<w:p>${props.isEmpty ? '' : '<w:pPr>$props</w:pPr>'}$inner</w:p>';
}

Uint8List buildDocx(String markdown) {
  final body = StringBuffer();
  for (final block in parseBlocks(markdown)) {
    switch (block.kind) {
      case BlockKind.heading:
        body.write(_paragraph(_runsXml(block.text), style: 'Heading${block.level}'));
      case BlockKind.paragraph:
        body.write(_paragraph(_runsXml(block.text)));
      case BlockKind.bullet:
        body.write(_paragraph('<w:r><w:t xml:space="preserve">•  </w:t></w:r>${_runsXml(block.text)}', indentTwips: 360 + block.level * 360));
      case BlockKind.numbered:
        body.write(_paragraph('<w:r><w:t xml:space="preserve">${block.number}.  </w:t></w:r>${_runsXml(block.text)}', indentTwips: 360 + block.level * 360));
      case BlockKind.quote:
        body.write(_paragraph(_runsXml(block.text), style: 'Quote', indentTwips: 480));
      case BlockKind.code:
        for (final line in block.text.split('\n')) {
          body.write(_paragraph('<w:r><w:rPr><w:rFonts w:ascii="Courier New" w:hAnsi="Courier New"/></w:rPr><w:t xml:space="preserve">${_xml(line)}</w:t></w:r>'));
        }
      case BlockKind.divider:
        body.write('<w:p><w:pPr><w:pBdr><w:bottom w:val="single" w:sz="6" w:space="1" w:color="BBBBBB"/></w:pBdr></w:pPr></w:p>');
      case BlockKind.table:
        final columns = block.rows.fold<int>(0, (n, r) => r.length > n ? r.length : n);
        body.write('<w:tbl><w:tblPr><w:tblStyle w:val="TableGrid"/><w:tblW w:w="0" w:type="auto"/>'
            '<w:tblBorders><w:top w:val="single" w:sz="4" w:color="BBBBBB"/><w:left w:val="single" w:sz="4" w:color="BBBBBB"/>'
            '<w:bottom w:val="single" w:sz="4" w:color="BBBBBB"/><w:right w:val="single" w:sz="4" w:color="BBBBBB"/>'
            '<w:insideH w:val="single" w:sz="4" w:color="BBBBBB"/><w:insideV w:val="single" w:sz="4" w:color="BBBBBB"/></w:tblBorders></w:tblPr>');
        for (var r = 0; r < block.rows.length; r++) {
          body.write('<w:tr>');
          for (var c = 0; c < columns; c++) {
            final cell = c < block.rows[r].length ? block.rows[r][c] : '';
            body.write('<w:tc><w:tcPr><w:tcW w:w="0" w:type="auto"/></w:tcPr>${_paragraph(_runsXml(cell, forceBold: r == 0))}</w:tc>');
          }
          body.write('</w:tr>');
        }
        body.write('</w:tbl>');
    }
  }
  const ns = 'xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"';
  final document = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:document $ns><w:body>$body'
      '<w:sectPr><w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="1134" w:right="1134" w:bottom="1134" w:left="1134" w:header="0" w:footer="0" w:gutter="0"/></w:sectPr></w:body></w:document>';
  String heading(int level, int halfPoints) => '<w:style w:type="paragraph" w:styleId="Heading$level"><w:name w:val="heading $level"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/>'
      '<w:pPr><w:keepNext/><w:spacing w:before="240" w:after="80"/><w:outlineLvl w:val="${level - 1}"/></w:pPr><w:rPr><w:b/><w:sz w:val="$halfPoints"/></w:rPr></w:style>';
  final styles = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:styles $ns>'
      '<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii="Calibri" w:hAnsi="Calibri" w:cs="Calibri"/><w:sz w:val="22"/></w:rPr></w:rPrDefault>'
      '<w:pPrDefault><w:pPr><w:spacing w:after="120" w:line="276" w:lineRule="auto"/></w:pPr></w:pPrDefault></w:docDefaults>'
      '<w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/></w:style>'
      '${heading(1, 36)}${heading(2, 28)}${heading(3, 24)}'
      '<w:style w:type="paragraph" w:styleId="Quote"><w:name w:val="Quote"/><w:basedOn w:val="Normal"/><w:rPr><w:i/><w:color w:val="555555"/></w:rPr></w:style>'
      '<w:style w:type="table" w:styleId="TableGrid"><w:name w:val="Table Grid"/></w:style></w:styles>';
  const contentTypes = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
      '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>'
      '<Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>'
      '<Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/></Types>';
  const rels = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
      '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>';
  const documentRels = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
      '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>';
  final archive = Archive();
  void add(String name, String text) {
    final bytes = utf8.encode(text);
    archive.addFile(ArchiveFile(name, bytes.length, bytes));
  }

  add('[Content_Types].xml', contentTypes);
  add('_rels/.rels', rels);
  add('word/document.xml', document);
  add('word/_rels/document.xml.rels', documentRels);
  add('word/styles.xml', styles);
  return Uint8List.fromList(ZipEncoder().encode(archive));
}

// ---------------------------------------------------------------- PDF

/// [regular] and [bold] are TrueType fonts (the phone's own Roboto) so letters beyond Latin-1
/// print; without them the built-in Helvetica is used.
Future<Uint8List> buildPdf(String markdown, {pw.Font? regular, pw.Font? bold, pw.Font? mono}) async {
  final base = regular ?? pw.Font.helvetica();
  final strong = bold ?? regular ?? pw.Font.helveticaBold();
  final code = mono ?? pw.Font.courier();
  final theme = pw.ThemeData.withFont(base: base, bold: strong, italic: base, boldItalic: strong);

  pw.TextSpan spans(String text, {double size = 11, bool forceBold = false}) => pw.TextSpan(children: [
        for (final run in parseRuns(text))
          pw.TextSpan(
            text: run.text,
            style: pw.TextStyle(
              fontSize: size,
              font: run.code ? code : ((run.bold || forceBold) ? strong : base),
              fontStyle: run.italic ? pw.FontStyle.italic : pw.FontStyle.normal,
            ),
          ),
      ]);

  final widgets = <pw.Widget>[];
  for (final block in parseBlocks(markdown)) {
    switch (block.kind) {
      case BlockKind.heading:
        final size = switch (block.level) { 1 => 20.0, 2 => 15.0, _ => 13.0 };
        widgets.add(pw.Padding(padding: const pw.EdgeInsets.only(top: 10, bottom: 4), child: pw.RichText(text: spans(block.text, size: size, forceBold: true))));
      case BlockKind.paragraph:
        widgets.add(pw.Padding(padding: const pw.EdgeInsets.only(bottom: 6), child: pw.RichText(text: spans(block.text))));
      case BlockKind.bullet:
      case BlockKind.numbered:
        final marker = block.kind == BlockKind.bullet ? '•' : '${block.number}.';
        widgets.add(pw.Padding(
          padding: pw.EdgeInsets.only(left: 12.0 + block.level * 14, bottom: 3),
          child: pw.Row(crossAxisAlignment: pw.CrossAxisAlignment.start, children: [
            pw.SizedBox(width: 16, child: pw.Text(marker, style: const pw.TextStyle(fontSize: 11))),
            pw.Expanded(child: pw.RichText(text: spans(block.text))),
          ]),
        ));
      case BlockKind.quote:
        widgets.add(pw.Container(
          margin: const pw.EdgeInsets.only(bottom: 6),
          padding: const pw.EdgeInsets.only(left: 10),
          decoration: const pw.BoxDecoration(border: pw.Border(left: pw.BorderSide(color: PdfColors.grey500, width: 2))),
          child: pw.RichText(text: spans(block.text)),
        ));
      case BlockKind.code:
        widgets.add(pw.Container(
          margin: const pw.EdgeInsets.only(bottom: 6),
          padding: const pw.EdgeInsets.all(8),
          color: PdfColors.grey200,
          child: pw.Text(block.text, style: pw.TextStyle(font: code, fontSize: 9.5)),
        ));
      case BlockKind.divider:
        widgets.add(pw.Divider(color: PdfColors.grey400, thickness: 0.5));
      case BlockKind.table:
        widgets.add(pw.Padding(
          padding: const pw.EdgeInsets.only(bottom: 8),
          child: pw.Table(
            border: pw.TableBorder.all(color: PdfColors.grey400, width: 0.5),
            children: [
              for (var r = 0; r < block.rows.length; r++)
                pw.TableRow(children: [
                  for (final cell in _padded(block.rows[r], block.rows)) pw.Padding(padding: const pw.EdgeInsets.all(4), child: pw.RichText(text: spans(cell, size: 10, forceBold: r == 0))),
                ]),
            ],
          ),
        ));
    }
  }
  final doc = pw.Document(theme: theme, compress: true);
  doc.addPage(pw.MultiPage(pageFormat: PdfPageFormat.a4, margin: const pw.EdgeInsets.all(48), build: (_) => widgets));
  return doc.save();
}

/// Every table row gets the same number of cells (a row the AI cut short gets empty ones).
List<String> _padded(List<String> row, List<List<String>> rows) {
  final columns = rows.fold<int>(0, (n, r) => r.length > n ? r.length : n);
  return [...row, for (var i = row.length; i < columns; i++) ''];
}
