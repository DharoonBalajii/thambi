import 'dart:convert';

import 'package:archive/archive.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/doc_export.dart';
import 'package:thambi_phone/rules/exam.dart';
import 'package:thambi_phone/rules/markdown_blocks.dart';
import 'package:thambi_phone/rules/writer.dart';

void main() {
  final today = DateTime(2027, 3, 1);
  var counter = 0;
  String newId() => 'e${counter++}';

  group('exam schedule reading', () {
    test('reads a fenced JSON reply and sorts by date', () {
      const reply = '''Here you go:
```json
[{"subject":"Chemistry","date":"2027-03-20","start":"14:00","end":"17:00","venue":"Hall A","confidence":0.95},
 {"subject":"Physics","code":"PH101","date":"2027-03-15","start":"9:30","confidence":0.9}]
```''';
      final exams = examsFromReply(reply, today: today, newId: newId);
      expect(exams.map((e) => e.subject), ['Physics', 'Chemistry']);
      expect(exams.first.start, '09:30');
      expect(exams.first.code, 'PH101');
      expect(exams.every((e) => e.flags.isEmpty), isTrue);
      expect(canSaveAll(exams), isTrue);
    });

    test('overlapping screenshots: the same exam once, keeping what either copy knew', () {
      const reply = '[{"subject":"Maths II","date":"2027-03-18","confidence":0.5},'
          '{"subject":"maths ii","date":"2027-03-18","start":"10:00","venue":"B2","confidence":0.9}]';
      final exams = examsFromReply(reply, today: today, newId: newId);
      expect(exams.length, 1);
      expect(exams.single.start, '10:00');
      expect(exams.single.venue, 'B2');
      expect(exams.single.flags, isEmpty); // one copy was sure
    });

    test('two subjects in Tamil or Hindi on one day stay two exams', () {
      const reply = '[{"subject":"இயற்பியல்","date":"2027-03-18","start":"09:30"},{"subject":"வேதியியல்","date":"2027-03-18","start":"14:00"},'
          '{"subject":"इतिहास","date":"2027-03-18","start":"17:00"},{"subject":"இயற்பியல் ","date":"2027-03-18","venue":"B2"}]';
      final exams = examsFromReply(reply, today: today, newId: newId);
      expect(exams.map((e) => e.subject), ['இயற்பியல்', 'வேதியியல்', 'इतिहास']);
      expect(exams.first.venue, 'B2', reason: 'the same one twice is still one');
    });

    test('C, C++ and C# on one day stay three exams', () {
      const reply = '[{"subject":"C","date":"2027-03-18","start":"09:30"},{"subject":"C++","date":"2027-03-18","start":"14:00"},'
          '{"subject":"C#","date":"2027-03-18","start":"17:00"},{"subject":"c","date":"2027-03-18","venue":"B2"}]';
      final exams = examsFromReply(reply, today: today, newId: newId);
      expect(exams.map((e) => e.subject), ['C', 'C++', 'C#']);
      expect(exams.first.venue, 'B2');
    });

    test('flags rows to check, and puts them first', () {
      const reply = '[{"subject":"Biology","date":"2027-03-10","start":"10:00","confidence":0.9},'
          '{"subject":"English","date":null,"confidence":0.9},'
          '{"subject":"History","date":"2027-02-01","confidence":0.9},'
          '{"subject":"Geography","date":"2027-03-10","start":"10:30","confidence":0.9},'
          '{"subject":"Art","date":"2027-04-02","year_guessed":true,"confidence":0.4}]';
      final exams = examsFromReply(reply, today: today, newId: newId);
      final bySubject = {for (final e in exams) e.subject: e.flags};
      expect(bySubject['English'], {ExamFlag.missingDate});
      expect(bySubject['History'], {ExamFlag.pastDate});
      expect(bySubject['Biology'], {ExamFlag.clash});
      expect(bySubject['Geography'], {ExamFlag.clash});
      expect(bySubject['Art'], {ExamFlag.yearGuessed, ExamFlag.unsure});
      expect(exams.every((e) => e.flags.isNotEmpty), isTrue);
      expect(canSaveAll(exams), isFalse); // English has no date yet
    });

    test('nonsense is dropped, not invented', () {
      expect(examsFromReply('I could not read it.', today: today, newId: newId), isEmpty);
      final exams = examsFromReply('[{"subject":"","date":"2027-03-10"},{"subject":"X","date":"2027-02-30"},5]', today: today, newId: newId);
      expect(exams.single.flags, {ExamFlag.missingDate});
    });

    test('times: end before start is dropped, odd times are ignored', () {
      final exams = examsFromReply('[{"subject":"A","date":"2027-03-10","start":"10:00","end":"09:00"},{"subject":"B","date":"2027-03-11","start":"25:00"}]', today: today, newId: newId);
      expect(exams[0].end, isNull);
      expect(exams[1].start, isNull);
    });

    test('stored JSON matches what the server accepts', () {
      final exam = Exam(id: 'x', subject: 'Physics', date: '2027-03-15', start: '10:00', end: '13:00', venue: 'Hall B', reminders: ['d1', 'day']);
      final round = Exam.fromStored('x', jsonEncode(exam.toJson()))!;
      expect(round.toJson(), exam.toJson());
      expect(Exam.fromStored('x', '{"subject":"P","date":"bad"}'), isNull);
    });

    test('days until', () {
      expect(daysUntil('2027-03-01', today), 0);
      expect(daysUntil('2027-03-15', today), 14);
      expect(daysUntil('2027-02-27', today), -2);
    });

    test('control and direction characters never reach storage', () {
      expect(cleanText('Phy\u202esics\n 101', 80), 'Phy sics 101');
    });
  });

  group('markdown blocks', () {
    const note = '''# Cell biology

The **cell** is the basic unit of *life*.

## Parts
- Nucleus
  - Nucleolus
1. Membrane
2) Cytoplasm

> Remember: mitochondria make ATP.

| Part | Job |
|---|---|
| Nucleus | Holds DNA |
| Ribosome |

```
ATP -> ADP + P
```
---
''';

    test('splits into the same kinds as the Mac', () {
      final kinds = parseBlocks(note).map((b) => b.kind).toList();
      expect(kinds, [
        BlockKind.heading, BlockKind.paragraph, BlockKind.heading, BlockKind.bullet, BlockKind.bullet,
        BlockKind.numbered, BlockKind.numbered, BlockKind.quote, BlockKind.table, BlockKind.code, BlockKind.divider,
      ]);
      final blocks = parseBlocks(note);
      expect(blocks[4].level, 1);
      expect(blocks[6].number, 2);
      expect(blocks[8].rows, [['Part', 'Job'], ['Nucleus', 'Holds DNA'], ['Ribosome']]);
    });

    test('inline styles and titles', () {
      expect(parseRuns('The **cell** is `code` and *life* [link](http://x)'), [
        const Run('The '), const Run('cell', bold: true), const Run(' is '), const Run('code', code: true),
        const Run(' and '), const Run('life', italic: true), const Run(' '), const Run('link'),
      ]);
      expect(parseRuns('**[Cells](http://x)** and _so on_'), [const Run('Cells', bold: true), const Run(' and '), const Run('so on', italic: true)]);
      expect(titleOf(note), 'Cell biology');
      expect(titleOf('Just some words here'), 'Just some words here');
      expect(wordCount('One two, three.'), 3);
    });

    test('stars and underscores inside words and sums stay as typed', () {
      for (final plain in ['student_id and course_id', 'Volume = 2*3*4 = 24', 'a * b * c', 'snake_case_name', 'மாணவர்_எண் மற்றும் பாட_எண்']) {
        expect(parseRuns(plain), [Run(plain)], reason: plain);
      }
      expect(parseRuns('`handlers[i](event)`'), [const Run('handlers[i](event)', code: true)]);
      expect(parseRuns(r'so $E = mc^2$ holds'), [const Run('so '), const Run('E = mc^2', code: true), const Run(' holds')]);
      expect(plainText('(*important*), _this_'), '(important), this');
    });
  });

  group('export', () {
    const note = '# Cells\n\nThe **cell** & its <parts>.\n\n| A | B |\n|---|---|\n| 1 |\n';

    test('Word file is a valid zip with escaped text', () {
      final bytes = buildDocx(note);
      final archive = ZipDecoder().decodeBytes(bytes);
      final names = archive.files.map((f) => f.name).toSet();
      expect(names, containsAll(['[Content_Types].xml', '_rels/.rels', 'word/document.xml', 'word/styles.xml']));
      final document = utf8.decode(archive.findFile('word/document.xml')!.content as List<int>);
      expect(document, contains('&amp; its &lt;parts&gt;'));
      expect(document, contains('Heading1'));
      expect(document, contains('<w:tbl>'));
    });

    test('PDF builds, and the smaller file is offered first', () async {
      final pdf = await buildPdf(note);
      expect(String.fromCharCodes(pdf.take(5)), '%PDF-');
      final docx = buildDocx(note);
      final a = ExportedFile(ExportFormat.pdf, pdf, 'a.pdf');
      final b = ExportedFile(ExportFormat.docx, docx, 'a.docx');
      final order = smallerFirst(a, b);
      expect(order.first.bytes.length <= order.last.bytes.length, isTrue);
    });

    test('file names are safe', () {
      expect(fileNameFor('../../etc/passwd: notes?', ExportFormat.pdf), 'etcpasswd notes.pdf');
      expect(fileNameFor('', ExportFormat.docx), 'Thambi note.docx');
    });
  });

  group('writer', () {
    test('outline from ## lines, numbered lists, or nothing', () {
      final a = parseOutline('# Photosynthesis\n## 1. Light reactions\n## Calvin cycle\n', 'photo');
      expect(a.title, 'Photosynthesis');
      expect(a.sections, ['Light reactions', 'Calvin cycle']);
      final b = parseOutline('1. Intro\n2. Causes\n- Effects', 'World War I', max: 2);
      expect(b.title, 'World War I');
      expect(b.sections, ['Intro', 'Causes']);
      expect(parseOutline('', 'x').sections, ['Overview']);
    });

    test('server-sent events become text; errors are raised', () {
      final reader = SseTextReader();
      final parts = <String>[];
      parts.addAll(reader.add('event: content_block_delta\ndata: {"type":"content_block_delta","delta":{"type":"text_delta","text":"Hel'));
      expect(parts, isEmpty); // half a line waits
      parts.addAll(reader.add('lo "}}\n\ndata: {"type":"content_block_delta","delta":{"type":"text_delta","text":"world"}}\n'));
      parts.addAll(reader.add('data: {"type":"message_delta","delta":{"stop_reason":"end_turn"}}\n'));
      expect(parts.join(), 'Hello world');
      expect(reader.stopReason, 'end_turn');
      expect(() => SseTextReader().add('data: {"type":"error","error":{"message":"overloaded"}}\n'), throwsA(isA<StreamError>()));
    });

    test('words are released whole, with their line breaks', () {
      final (words, rest) = splitWords('\n\n## Light reac');
      expect(words, ['\n\n## ', 'Light ']);
      expect(rest, 'reac');
      expect(splitWords('abc').$1, isEmpty);
    });

    test('section length stays under the server cap', () {
      for (final l in DocLength.values) {
        expect(l.maxTokens <= 1500, isTrue);
      }
    });
  });
}
