// The rules for marks against the shared table (Tests/fixtures/marks/table.json), which the Mac's
// rules wrote and the tests of the Mac and Windows check too. The phone draws the exact shapes, in
// yellow, on a photo: those rows are read here. A number that differs means that the phone would
// draw a mark somewhere else than the computer.
import 'dart:convert';
import 'dart:io';
import 'dart:ui' show Color, Offset, Rect, Size;

import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/design/tokens.dart';
import 'package:thambi_phone/rules/mark_shape.dart';
import 'package:thambi_phone/rules/mark_tags.dart';

final _table = jsonDecode(File('../Tests/fixtures/marks/table.json').readAsStringSync()) as Map<String, Object?>;

List<Object?> list(Object? value) => value as List<Object?>;
Map<String, Object?> fields(Object? value) => value as Map<String, Object?>;
List<double> numbers(Object? value) => [for (final n in list(value)) (n as num).toDouble()];
MarkKind kindOf(Object? value) => MarkKind.values.byName(value as String);
Size size(Object? value) => switch (numbers(value)) { [final width, final height] => Size(width, height), _ => throw const FormatException('not a size') };

void near(Iterable<double> actual, Iterable<double> expected, String what) {
  expect(actual, hasLength(expected.length), reason: what);
  expect(actual, [for (final n in expected) closeTo(n, 0.0002)], reason: what);
}

List<double> asList(Rect rect) => [rect.left, rect.top, rect.width, rect.height];

double areaOf(List<Offset> outline) {
  var sum = 0.0;
  for (var i = 0; i < outline.length; i++) {
    final before = outline[i == 0 ? outline.length - 1 : i - 1], p = outline[i];
    sum += before.dx * p.dy - p.dx * before.dy;
  }
  return sum.abs() / 2;
}

void main() {
  test('tags are read, refused and taken out as on the computer', () {
    for (final row in list(_table['tags']).map(fields)) {
      final text = row['text'] as String, found = <List<Object?>>[];
      final spoken = takeMarks(text, (tag) {
        found.add([tag.kind.name, tag.numbers, tag.label, tag.screen]);
        return '';
      });
      expect(spoken, row['spoken'], reason: text);
      // [STEP] belongs to the computer's drawings. Here it only disappears.
      expect(found, [
        for (final event in list(row['events']).map(list))
          if (event.first != 'step') [event[0], numbers(event[1]), event[2], event[3]],
      ], reason: text);
    }
  });

  test('a mark goes to the same place', () {
    var checked = 0;
    for (final row in list(_table['places']).whereType<Map<String, Object?>>()) {
      final text = row['tag'] as String;
      MarkTag? tag;
      takeMarks(text, (found) {
        tag = found;
        return '';
      });
      final placed = PlacedMark.of(tag!, picture: const Size(1152, 720), screen: const Size(1440, 900));
      final expected = row['mark'];
      expect(placed.marksSomething, expected != null, reason: text);
      if (expected == null) continue;
      final mark = fields(expected);
      expect((placed.kind, tag!.label), (kindOf(mark['kind']), mark['label']), reason: text);
      near(asList(placed.rect), numbers(mark['rect']), text);
      final arrow = placed.arrow, ends = mark['arrow'];
      expect(arrow == null, ends == null, reason: text);
      // The fifth number is the bend, which needs a look at what lies under the arrow.
      if (arrow != null) near([arrow.$1.dx, arrow.$1.dy, arrow.$2.dx, arrow.$2.dy], numbers(ends).take(4), text);
      checked++;
    }
    expect(checked, greaterThan(20));
  });

  test('the shapes have the same lines', () {
    final drawnHere = <MarkKind>{};
    for (final row in list(_table['shapes']).map(fields)) {
      final kind = kindOf(row['kind']), arrow = row['arrow'] == null ? null : numbers(row['arrow']);
      // Hand-drawn lines, places fitted to the text under them and bent arrows are the computer's.
      if (row['style'] != 'clean' || row['fits'] == true || (arrow != null && arrow[4] != 0)) continue;
      drawnHere.add(kind);
      final [left, top, width, height] = numbers(row['rect']);
      final what = '${kind.name} $left $top $width $height';
      final shape = MarkShape(PlacedMark(
        kind: kind,
        rect: Rect.fromLTWH(left, top, width, height),
        screen: size(row['screen']),
        arrow: arrow == null ? null : (Offset(arrow[0], arrow[1]), Offset(arrow[2], arrow[3])),
      ));
      near([for (final line in shape.strokes) line.length.toDouble()], numbers(row['points']), '$what, points');
      near([shape.length], [(row['length'] as num).toDouble()], '$what, length');
      near(asList(shape.bounds), numbers(row['bounds']), '$what, bounds');
      final start = shape.penTip(0);
      near([start.dx, start.dy], numbers(row['start']), '$what, start');
      for (final [part, x, y, count] in list(row['tips']).map(numbers)) {
        final tip = shape.penTip(part);
        near([tip.dx, tip.dy, shape.drawn(part).fold(0, (sum, line) => sum + line.length)], [x, y, count], '$what, drawn to $part');
      }
      for (final [part, count, area] in list(row['fills']).map(numbers)) {
        final fill = shape.fill(part);
        near([fill.length.toDouble(), areaOf(fill)], [count, area], '$what, filled to $part');
      }
      near(asList(shape.labelRect(const Size(90, 20))), numbers(row['label']), '$what, label');
    }
    expect(drawnHere, MarkKind.values.toSet());
  });

  test('a line takes the same time, with the same gentle start and end', () {
    for (final [length, seconds] in list(_table['draw_duration']).map(numbers)) {
      expect(drawSeconds(length), closeTo(seconds, 0.0002), reason: '$length');
    }
    for (final [time, _, both] in list(_table['curves']).map(numbers)) {
      expect(penAt(time), closeTo(both, 0.0002), reason: '$time');
    }
  });

  test('widths and colours are the ones for a dark place', () {
    String hex(Color color) => '#${color.toARGB32().toRadixString(16).substring(2).toUpperCase()}';
    final seen = <MarkKind>{};
    for (final row in list(_table['inks']).map(fields)) {
      if (row['color'] != 'yellow' || row['line'] != 'normal' || row['on_light'] == true || row['contrast'] == true) continue;
      final kind = kindOf(row['kind']), ink = MarkInk(kind);
      final [color, line, edge, edgeOpacity, fill, _, penTip] = list(row['ink']);
      seen.add(kind);
      expect(hex(switch (kind) { MarkKind.tick => MarkColors.tick, MarkKind.cross => MarkColors.cross, _ => MarkColors.yellow }), color, reason: kind.name);
      expect([ink.line, ink.edge, MarkInk.edgeOpacity, ink.fill, ink.penTip], [line, edge, edgeOpacity, fill, penTip], reason: kind.name);
    }
    expect(seen, MarkKind.values.toSet());
  });
}
