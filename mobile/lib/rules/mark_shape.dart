// The shapes Thambi marks a photo with, worked out as plain points: where a mark goes on the photo
// as it is shown, its line, how much of the line is there while it is drawn, and where its label
// stands. The exact shapes and sizes of the computer (MarkShape.swift, Core/Marks/MarkShape.cs),
// tested against the same table (Tests/fixtures/marks/table.json). Nothing here draws.
//
// Places and sizes are in points, the unit of the computer's screen. The page that draws them says
// how large one point is on the phone.
import 'dart:math';
import 'dart:ui' show Offset, Rect, Size;

import 'mark_tags.dart';

/// Where [picture] lies in [box] when all of it is shown: in the middle, as large as it fits.
Rect shownPicture(Size picture, Size box) {
  if (picture.isEmpty || box.isEmpty) return Rect.zero;
  final shown = picture * min(box.width / picture.width, box.height / picture.height);
  return Offset((box.width - shown.width) / 2, (box.height - shown.height) / 2) & shown;
}

/// A mark on a photo that is shown [screen] points large.
class PlacedMark {
  const PlacedMark({required this.kind, required this.rect, required this.screen, this.arrow});
  final MarkKind kind;

  /// The region it marks. An underline has no height and lies at its lower end; a circle's is the
  /// square around it; a number, a tick and a cross have no size; an arrow's holds both its ends.
  final Rect rect;
  final Size screen;
  final (Offset from, Offset to)? arrow;

  /// A place off the picture is moved to its edge.
  factory PlacedMark.of(MarkTag tag, {required Size picture, required Size screen}) {
    final scaleX = screen.width / picture.width, scaleY = screen.height / picture.height, n = tag.numbers;
    Offset point(int i) => Offset(min(n[i], picture.width) * scaleX, min(n[i + 1], picture.height) * scaleY);
    final first = point(0);
    switch (tag.kind) {
      case MarkKind.number || MarkKind.tick || MarkKind.cross:
        return PlacedMark(kind: tag.kind, rect: first & Size.zero, screen: screen);
      case MarkKind.circle:
        return PlacedMark(kind: tag.kind, rect: Rect.fromCircle(center: first, radius: min(max(8.0, n[2] * scaleX), 400.0)), screen: screen);
      case MarkKind.arrow:
        final to = point(2);
        return PlacedMark(kind: tag.kind, rect: Rect.fromPoints(first, to), screen: screen, arrow: (first, to));
      case MarkKind.underline:
        final rect = Rect.fromPoints(first, point(2));
        return PlacedMark(kind: tag.kind, rect: Rect.fromLTRB(rect.left, rect.bottom, rect.right, rect.bottom), screen: screen);
      case MarkKind.box || MarkKind.highlight || MarkKind.bracket || MarkKind.spotlight:
        return PlacedMark(kind: tag.kind, rect: Rect.fromPoints(first, point(2)), screen: screen);
    }
  }

  static const _smallest = 4.0, _shortestArrow = 12.0;

  /// False when it is too small to mark anything.
  bool get marksSomething => switch (kind) {
        MarkKind.number || MarkKind.tick || MarkKind.cross || MarkKind.circle => true,
        MarkKind.arrow => (rect.bottomRight - rect.topLeft).distance >= _shortestArrow,
        // It stands beside its lines, so its height is what counts.
        MarkKind.bracket => rect.height >= _smallest,
        MarkKind.box || MarkKind.highlight || MarkKind.underline => rect.width >= _smallest,
        MarkKind.spotlight => rect.width >= _smallest && rect.height >= _smallest,
      };
}

/// The line of a mark, its filled part and its label's place.
class MarkShape {
  const MarkShape._(this.kind, this.screen, this.strokes, this.bandTop, this.bandBottom, this.length, this.bounds);

  factory MarkShape(PlacedMark mark) {
    final rect = mark.rect, screen = mark.screen;
    var top = const <Offset>[], bottom = const <Offset>[];
    final List<List<Offset>> strokes;
    switch (mark.kind) {
      case MarkKind.box:
        strokes = [_roundedBox(_keptInside(rect.inflate(_boxAir), screen))];
      case MarkKind.spotlight:
        strokes = [_roundedBox(_keptInside(rect.inflate(_spotlightAir), screen))];
      case MarkKind.circle:
        strokes = [_ellipse(rect.inflate(_circleAir))];
      case MarkKind.underline:
        final y = min(rect.bottom + _underlineDrop, screen.height - _edge);
        strokes = [[Offset(rect.left, y), Offset(rect.right, y)]];
      case MarkKind.highlight:
        final band = _keptInside(rect.inflate(_bandAir), screen);
        (top, bottom) = _band(band);
        // Its edge line runs along the bottom, between the rounded corners.
        final corner = min(_bandCorner, band.width / 2);
        final line = [for (final p in bottom) if (p.dx >= band.left + corner - 0.001 && p.dx <= band.right - corner + 0.001) p];
        strokes = [line.length > 1 ? line : [bottom.first, bottom.last]];
      case MarkKind.arrow:
        final (from, to) = mark.arrow ?? (rect.topLeft, rect.bottomRight);
        strokes = _arrow(from, to);
      case MarkKind.number:
        strokes = [_ellipse(Rect.fromCircle(center: _keptIn(rect.topLeft, screen, _badgeRadius + _edge), radius: _badgeRadius))];
      case MarkKind.bracket:
        strokes = [_bracket(rect, screen)];
      case MarkKind.tick:
        final center = _keptIn(rect.topLeft, screen, 9 + _edge);
        strokes = [[center + const Offset(-9, 1), center + const Offset(-3, 7), center + const Offset(9, -7)]];
      case MarkKind.cross:
        final center = _keptIn(rect.topLeft, screen, 7 + _edge);
        strokes = [
          [center + const Offset(-7, -7), center + const Offset(7, 7)],
          [center + const Offset(7, -7), center + const Offset(-7, 7)],
        ];
    }
    return MarkShape._(mark.kind, screen, strokes, top, bottom, strokes.fold(0, (sum, line) => sum + _lengthOf(line)), _around([...strokes.expand((line) => line), ...top, ...bottom]));
  }

  // Sizes, in points. Air is what lies between a region and the line around it.
  static const _boxAir = 5.0, _circleAir = 6.0, _spotlightAir = 6.0, _bandAir = 2.0;
  static const _boxCorner = 8.0, _bandCorner = 4.0;

  /// How far below the words an underline lies.
  static const _underlineDrop = 3.0;

  /// From a bracket's lines to the ends of its arms, and the length of the arms.
  static const _bracketGap = 4.0, _bracketArm = 8.0, _bracketCorner = 4.0;
  static const _badgeRadius = 13.0;

  /// An arrow's head: how long its two lines are, and how wide they open from the shaft.
  static const _headLength = 16.0, _headAngle = pi / 6;

  /// Lines stay this far inside the photo, so a mark at the very edge can still be seen.
  static const _edge = 4.0;

  /// Between a shape and its label.
  static const _labelGap = 6.0;

  final MarkKind kind;
  final Size screen;

  /// The strokes of the pen, in the order they are drawn. Each has at least two points.
  final List<List<Offset>> strokes;

  /// The marker-pen band: the lines along its top and its bottom, both from left to right and as
  /// many points in one as in the other. Empty for every other kind.
  final List<Offset> bandTop, bandBottom;

  /// All strokes together. [drawSeconds] turns it into a time.
  final double length;

  /// The box around every point. The width of the line comes on top.
  final Rect bounds;

  // ---- the shape so far

  /// The strokes up to a part of the whole length: what the pen has drawn by then.
  List<List<Offset>> drawn(double part) {
    if (!(part > 0)) return const [];
    if (part >= 1) return strokes;
    var left = length * part;
    final result = <List<Offset>>[];
    for (final stroke in strokes) {
      final piece = [stroke.first];
      result.add(piece);
      for (var i = 1; i < stroke.length; i++) {
        final step = (stroke[i] - stroke[i - 1]).distance;
        if (step >= left) {
          // The pen is on this bit.
          piece.add(Offset.lerp(stroke[i - 1], stroke[i], step > 0 ? left / step : 0)!);
          return result;
        }
        piece.add(stroke[i]);
        left -= step;
      }
    }
    return result;
  }

  /// Where the tip of the pen is. A band is drawn with a broad pen, so its tip is in the middle.
  Offset penTip(double part) {
    if (kind == MarkKind.highlight) {
      final x = _across(part);
      return Offset(x, (_heightAt(bandTop, x) + _heightAt(bandBottom, x)) / 2);
    }
    final lines = drawn(part);
    return lines.isEmpty ? strokes.first.first : lines.last.last;
  }

  /// The filled area so far, as one closed outline: the band as far as the pen has got, or the
  /// badge growing from its middle. Empty for shapes that are only a line.
  List<Offset> fill(double part) {
    if (!(part > 0)) return const [];
    switch (kind) {
      case MarkKind.highlight:
        final x = _across(part);
        return [..._cut(bandTop, x), ..._cut(bandBottom, x).reversed];
      case MarkKind.number:
        return [for (final p in strokes.first) Offset.lerp(bounds.center, p, min(part, 1.0))!];
      default:
        return const [];
    }
  }

  double _across(double part) => bandTop.first.dx + (bandTop.last.dx - bandTop.first.dx) * min(max(part, 0.0), 1.0);

  // ---- its label

  /// Where a label of this size goes: beside the shape, not over the region, and always on the
  /// photo. With no room outside (a box around the whole photo) it goes inside, at the top.
  Rect labelRect(Size size) {
    for (final place in _labelPlaces(size)) {
      if (place.left >= _edge - 0.5 && place.top >= _edge - 0.5 && place.right <= screen.width - _edge + 0.5 && place.bottom <= screen.height - _edge + 0.5) return place;
    }
    return Offset(_kept(bounds.left + _labelGap, size.width, screen.width), _kept(bounds.top + _labelGap, size.height, screen.height)) & size;
  }

  /// The places a label can go, the usual one first. Above the shape or below it; to the side of a
  /// badge, a tick and a cross; outside a bracket; at the middle of an arrow, on either side.
  List<Rect> _labelPlaces(Size size) {
    // Sliding along the shape does no harm, so only the other direction has to have room.
    final x = _kept(bounds.left, size.width, screen.width), y = _kept(bounds.center.dy - size.height / 2, size.height, screen.height);
    final above = Offset(x, bounds.top - _labelGap - size.height) & size, below = Offset(x, bounds.bottom + _labelGap) & size;
    final onTheLeft = Offset(bounds.left - _labelGap - size.width, y) & size, onTheRight = Offset(bounds.right + _labelGap, y) & size;
    switch (kind) {
      case MarkKind.number || MarkKind.tick || MarkKind.cross:
        return [onTheRight, onTheLeft, above, below];
      case MarkKind.bracket:
        // The side its arms do not point to.
        return [strokes.first.first.dx > bounds.center.dx ? onTheLeft : onTheRight, above, below];
      case MarkKind.arrow:
        final tail = strokes.first.first, head = strokes.first.last, way = head - tail;
        final long = max(way.distance, 0.001);
        // Straight out from the shaft, far enough that the whole label is clear of it: above a
        // level arrow first.
        final out = Offset(way.dy / long, -way.dx / long);
        final far = out.dx.abs() * size.width / 2 + out.dy.abs() * size.height / 2 + _labelGap;
        final first = out * (out.dy > 0 ? -far : far), middle = Offset.lerp(tail, head, 0.5)!;
        Rect beside(Offset away) => Rect.fromCenter(center: middle + away, width: size.width, height: size.height);
        return [beside(first), beside(-first), above, below];
      case MarkKind.box || MarkKind.underline || MarkKind.circle || MarkKind.highlight || MarkKind.spotlight:
        return [above, below];
    }
  }

  /// The start of something this long, moved so that it lies inside the photo.
  static double _kept(double start, double long, double screen) => max(_edge, min(start, screen - _edge - long));

  // ---- the exact shapes

  /// Clockwise from the end of the top left corner, back to where it began.
  static List<Offset> _roundedBox(Rect rect) {
    final radius = min(_boxCorner, min(rect.width / 2, rect.height / 2));
    final corners = [
      (Offset(rect.right - radius, rect.top + radius), -90),
      (Offset(rect.right - radius, rect.bottom - radius), 0),
      (Offset(rect.left + radius, rect.bottom - radius), 90),
      (Offset(rect.left + radius, rect.top + radius), 180),
    ];
    return [
      Offset(rect.left + radius, rect.top),
      for (final (center, start) in corners)
        for (var step = 0; step <= 5; step++) center + Offset.fromDirection((start + step * 18) * pi / 180, radius),
    ];
  }

  /// Clockwise from the top, a point every five degrees.
  static List<Offset> _ellipse(Rect rect) => [
        for (var step = 0; step <= 72; step++)
          rect.center + Offset(rect.width / 2 * cos((step * 5 - 90) * pi / 180), rect.height / 2 * sin((step * 5 - 90) * pi / 180)),
      ];

  /// The shaft, then the head as one stroke through the tip. A short arrow gets a short head.
  static List<List<Offset>> _arrow(Offset from, Offset to) {
    final angle = (to - from).direction, side = min(_headLength, max(8.0, (to - from).distance * 0.35));
    return [
      [from, to],
      [to - Offset.fromDirection(angle - _headAngle, side), to, to - Offset.fromDirection(angle + _headAngle, side)],
    ];
  }

  /// Like a square bracket, its arms toward the lines it holds together. On the left of them, on
  /// the right when there is no room there, and along the very edge when there is no room at all.
  static List<Offset> _bracket(Rect rect, Size screen) {
    const reach = _bracketGap + _bracketArm;
    final top = max(_edge, rect.top - 2), bottom = min(rect.bottom + 2, screen.height - _edge);
    var spine = rect.left - reach, side = 1.0;
    if (spine < _edge) {
      if (rect.right + reach <= screen.width - _edge) {
        spine = rect.right + reach;
        side = -1;
      } else {
        spine = _edge;
      }
    }
    final radius = min(_bracketCorner, max(0.0, bottom - top) / 2);
    // Two rounded corners, each in a few short steps.
    final turns = [for (var step = 0; step <= 4; step++) step * 22.5 * pi / 180];
    return [
      Offset(spine + side * _bracketArm, top),
      for (final a in turns) Offset(spine + side * radius * (1 - sin(a)), top + radius * (1 - cos(a))),
      for (final a in turns) Offset(spine + side * radius * (1 - cos(a)), bottom - radius * (1 - sin(a))),
      Offset(spine + side * _bracketArm, bottom),
    ];
  }

  /// The top and bottom lines of a band with rounded corners.
  static (List<Offset>, List<Offset>) _band(Rect rect) {
    final radius = min(_bandCorner, min(rect.width / 2, rect.height / 2));
    final places = [for (final part in const [0.0, 0.1, 0.35, 1.0]) part * radius, for (final part in const [1.0, 0.35, 0.1, 0.0]) rect.width - part * radius];
    final top = <Offset>[], bottom = <Offset>[];
    for (final place in places) {
      // How far the rounded corner has come in at this place.
      final near = max(0.0, radius - min(place, rect.width - place));
      final inward = radius - sqrt(max(0.0, radius * radius - near * near));
      top.add(Offset(rect.left + place, rect.top + inward));
      bottom.add(Offset(rect.left + place, rect.bottom - inward));
    }
    return (top, bottom);
  }

  // ---- small helpers

  static double _lengthOf(List<Offset> line) {
    var length = 0.0;
    for (var i = 1; i < line.length; i++) {
      length += (line[i] - line[i - 1]).distance;
    }
    return length;
  }

  static Rect _around(List<Offset> points) {
    var left = points.first.dx, right = left, top = points.first.dy, bottom = top;
    for (final p in points) {
      left = min(left, p.dx);
      right = max(right, p.dx);
      top = min(top, p.dy);
      bottom = max(bottom, p.dy);
    }
    return Rect.fromLTRB(left, top, right, bottom);
  }

  /// Pulls a region's edges just inside the photo.
  static Rect _keptInside(Rect rect, Size screen) {
    final left = min(max(rect.left, _edge), screen.width - _edge), top = min(max(rect.top, _edge), screen.height - _edge);
    return Rect.fromLTRB(left, top, max(min(rect.right, screen.width - _edge), left), max(min(rect.bottom, screen.height - _edge), top));
  }

  static Offset _keptIn(Offset point, Size screen, double margin) => screen.width <= margin * 2 || screen.height <= margin * 2
      ? point
      : Offset(min(max(point.dx, margin), screen.width - margin), min(max(point.dy, margin), screen.height - margin));

  /// A line that runs from left to right, up to a place across it.
  static List<Offset> _cut(List<Offset> line, double x) => [for (final p in line) if (p.dx < x) p, Offset(x, _heightAt(line, x))];

  static double _heightAt(List<Offset> line, double x) {
    final next = line.indexWhere((p) => p.dx >= x);
    if (next < 0) return line.last.dy;
    if (next == 0 || line[next].dx <= line[next - 1].dx) return line[next].dy;
    final before = line[next - 1], after = line[next];
    return before.dy + (after.dy - before.dy) * (x - before.dx) / (after.dx - before.dx);
  }
}

// ---- how it moves

/// A long box takes longer than a short underline, but nobody waits a second for either.
double drawSeconds(double length) => length > 0 ? min(max(0.25 + length / 1400, 0.3), 0.9) : 0.3;

/// For a line being drawn: gentle at both ends.
double penAt(double time) {
  final part = min(max(time, 0.0), 1.0);
  return part < 0.5 ? 2 * part * part : 1 - (2 - 2 * part) * (2 - 2 * part) / 2;
}

/// What a mark is drawn with, in points: a line of its colour over a wider near-black edge, so that
/// it shows on any photo.
class MarkInk {
  const MarkInk._(this.line, this.edge, this.fill);

  factory MarkInk(MarkKind kind) => switch (kind) {
        // The marker-pen band is only its fill and a thin edge line along the bottom.
        MarkKind.highlight => const MarkInk._(0, 1.5, 0.45),
        MarkKind.number => const MarkInk._(3, 6, 1),
        MarkKind.spotlight => const MarkInk._(2, 4, 0),
        MarkKind.box || MarkKind.underline || MarkKind.circle || MarkKind.arrow || MarkKind.bracket || MarkKind.tick || MarkKind.cross => const MarkInk._(4, 7, 0),
      };

  final double line, edge;

  /// How strong the fill is, 0 when nothing is filled.
  final double fill;

  static const edgeOpacity = 0.65;

  /// Across the dot that leads the line while it is drawn.
  double get penTip => (line > 0 ? line : 4.0) + 3;
}
