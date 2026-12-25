// The photo of a question with what Thambi marked on it: under the answer, where the marks are drawn
// one after another as the words arrive, and large, to look closely.
import 'dart:math';

import 'package:flutter/material.dart';

import '../../design/tokens.dart';
import '../../rules/mark_shape.dart';
import '../../rules/mark_tags.dart' show MarkKind;
import '../../rules/photo_marks.dart';
import 'ask_answer.dart' show AnswerActions;
import 'ask_conversation.dart';

/// How large one point of a mark is on the phone. A photo is small here, so its marks are drawn
/// smaller than on a computer's screen. Large letters make the marks and their numbers larger too.
double _pointOn(BuildContext context) => 0.7 * min(max(MediaQuery.textScalerOf(context).scale(10) / 10, 1.0), 1.5);

class MarkedPhoto extends StatefulWidget {
  const MarkedPhoto({super.key, required this.entry, required this.picture, required this.actions});
  final AskEntry entry;

  /// Which of the pictures Thambi saw.
  final int picture;
  final AnswerActions actions;

  @override
  State<MarkedPhoto> createState() => _MarkedPhotoState();
}

class _MarkedPhotoState extends State<MarkedPhoto> with SingleTickerProviderStateMixin {
  /// The line of the mark being drawn, from 0 to 1.
  late final AnimationController _line = AnimationController(vsync: this)..addStatusListener(_onLine);

  int get _drawn => widget.entry.marksDrawn[widget.picture] ?? 0;
  set _drawn(int count) => widget.entry.marksDrawn[widget.picture] = count;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _drawNext();
  }

  @override
  void didUpdateWidget(MarkedPhoto oldWidget) {
    super.didUpdateWidget(oldWidget);
    _drawNext();
  }

  @override
  void dispose() {
    _line.dispose();
    super.dispose();
  }

  /// The next mark waits until the one before it is finished.
  void _drawNext() {
    final marks = widget.entry.marksOn(widget.picture);
    if (_line.isAnimating || _drawn >= marks.length) return;
    if (context.reduceMotion || widget.entry.hidesMarks) {
      _drawn = marks.length;
      return;
    }
    // The time comes from the length of the line on a photo of an ordinary width.
    final size = widget.entry.seen[widget.picture].size, screen = size * (480 / size.width);
    final length = MarkShape(PlacedMark.of(marks[_drawn].tag, picture: size, screen: screen)).length;
    _line
      ..duration = Duration(milliseconds: (drawSeconds(length) * 1000).round())
      ..forward(from: 0);
  }

  void _onLine(AnimationStatus status) {
    if (status != AnimationStatus.completed) return;
    setState(() => _drawn++);
    _drawNext();
  }

  @override
  Widget build(BuildContext context) {
    final entry = widget.entry, photo = entry.seen[widget.picture], marks = entry.marksOn(widget.picture);
    final isShown = !entry.hidesMarks;
    return Padding(
      padding: const EdgeInsets.only(top: Space.xs, bottom: Space.sm),
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        ConstrainedBox(
          // A very wide or very tall photo still leaves room for a finger.
          constraints: const BoxConstraints(minWidth: 48, minHeight: 48, maxHeight: 340),
          child: AspectRatio(
            aspectRatio: photo.size.aspectRatio,
            child: ClipRRect(
              borderRadius: BorderRadius.circular(Radii.md),
              child: PhotoWithMarks(
                photo: photo,
                marks: isShown ? marks : const [],
                label: isShown ? marksInWords(marks) : photoWithoutMarks,
                point: _pointOn(context),
                drawn: _drawn,
                line: _line,
                onTap: () => widget.actions.openPhoto(entry, widget.picture),
              ),
            ),
          ),
        ),
        TextButton(onPressed: () => widget.actions.showMarks(entry, shown: !isShown), child: Text(isShown ? hideMarksTitle : showMarksTitle)),
      ]),
    );
  }
}

const photoWithoutMarks = 'The photo, with its marks hidden';
const hideMarksTitle = 'Hide the marks';
const showMarksTitle = 'Show the marks';

/// The photo as large as the room it gets, and its marks over it.
class PhotoWithMarks extends StatelessWidget {
  const PhotoWithMarks({super.key, required this.photo, required this.marks, required this.label, required this.point, this.drawn, this.line, this.zoom, this.onTap});
  final SentPicture photo;
  final List<PhotoMark> marks;

  /// What a screen reader says.
  final String label;

  /// How large one point of a mark is.
  final double point;

  /// This many marks are finished, all of them when null. [line] draws the one after them.
  final int? drawn;
  final Animation<double>? line;

  /// While the photo is enlarged its marks stay as thin as they were.
  final TransformationController? zoom;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final zoom = this.zoom;
    CustomPaint paint(double point) => CustomPaint(painter: PhotoMarksPainter(marks: marks, picture: photo.size, point: point, drawn: drawn ?? marks.length, line: line, withLabels: zoom != null));
    return Semantics(
      container: true,
      image: true,
      button: onTap != null,
      label: label,
      onTap: onTap,
      onTapHint: onTap == null ? null : 'see it large',
      excludeSemantics: true,
      child: Stack(fit: StackFit.expand, children: [
        Image.memory(
          photo.jpeg,
          fit: BoxFit.contain,
          gaplessPlayback: true,
          errorBuilder: (context, _, _) => ColoredBox(color: context.colors.surface3, child: const Icon(Icons.image_outlined)),
        ),
        // Drawn by itself: the photo and the words around it are not drawn again for every step.
        RepaintBoundary(child: zoom == null ? paint(point) : ListenableBuilder(listenable: zoom, builder: (_, _) => paint(point / zoom.value.getMaxScaleOnAxis()))),
        if (onTap != null) Material(type: MaterialType.transparency, child: InkWell(onTap: onTap)),
      ]),
    );
  }
}

/// Shows a photo of [entry] over the whole screen.
Future<void> openPhoto(BuildContext context, {required AskConversation talk, required AskEntry entry, required int picture}) =>
    Navigator.of(context, rootNavigator: true).push<void>(MaterialPageRoute(builder: (_) => PhotoPage(talk: talk, entry: entry, picture: picture), fullscreenDialog: true));

class PhotoPage extends StatefulWidget {
  const PhotoPage({super.key, required this.talk, required this.entry, required this.picture});

  /// Told when the answer goes on: a new mark appears here too.
  final AskConversation talk;
  final AskEntry entry;
  final int picture;

  @override
  State<PhotoPage> createState() => _PhotoPageState();
}

class _PhotoPageState extends State<PhotoPage> {
  final _zoom = TransformationController();

  @override
  void dispose() {
    _zoom.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(
        listenable: widget.talk,
        builder: (context, _) {
          final entry = widget.entry, isShown = !entry.hidesMarks, marks = entry.marksOn(widget.picture);
          return Scaffold(
            appBar: AppBar(title: const Text('Photo'), actions: [
              IconButton(
                icon: Icon(isShown ? Icons.visibility_off_outlined : Icons.visibility_outlined),
                tooltip: isShown ? hideMarksTitle : showMarksTitle,
                onPressed: () => widget.talk.showMarks(entry, shown: !isShown),
              ),
            ]),
            body: SafeArea(
              child: InteractiveViewer(
                transformationController: _zoom,
                minScale: 1,
                maxScale: 6,
                child: PhotoWithMarks(photo: entry.seen[widget.picture], marks: isShown ? marks : const [], label: isShown ? marksInWords(marks) : photoWithoutMarks, point: _pointOn(context), zoom: _zoom),
              ),
            ),
          );
        },
      );
}

/// Draws marks over a photo that is shown whole inside whatever room there is.
class PhotoMarksPainter extends CustomPainter {
  PhotoMarksPainter({required this.marks, required this.picture, required this.point, required this.drawn, this.line, this.withLabels = false}) : super(repaint: line);
  final List<PhotoMark> marks;
  final Size picture;
  final double point;
  final int drawn;
  final Animation<double>? line;

  /// Under an answer the words say what is marked. On the large photo there are no words.
  final bool withLabels;

  @override
  void paint(Canvas canvas, Size size) {
    final place = shownPicture(picture, size);
    if (place.isEmpty) return;
    canvas
      ..save()
      ..translate(place.left, place.top)
      ..scale(point);
    for (var i = 0; i < marks.length && i <= drawn; i++) {
      final part = i < drawn ? 1.0 : penAt(line?.value ?? 0);
      if (part > 0) _draw(canvas, marks[i], MarkShape(PlacedMark.of(marks[i].tag, picture: picture, screen: place.size / point)), part);
    }
    canvas.restore();
  }

  void _draw(Canvas canvas, PhotoMark mark, MarkShape shape, double part) {
    final kind = mark.tag.kind, ink = MarkInk(kind);
    final color = switch (kind) { MarkKind.tick => MarkColors.tick, MarkKind.cross => MarkColors.cross, _ => MarkColors.yellow };
    final under = MarkColors.edge.withValues(alpha: MarkInk.edgeOpacity);
    // One path, so that where two strokes meet the see-through edge is not laid on twice.
    final path = Path();
    for (final piece in shape.drawn(part)) {
      path.addPolygon(piece, false);
    }
    void stroke(Color color, double width) => canvas.drawPath(
        path,
        Paint()
          ..style = PaintingStyle.stroke
          ..strokeCap = StrokeCap.round
          ..strokeJoin = StrokeJoin.round
          ..strokeWidth = width
          ..color = color);
    void fill() => canvas.drawPath(Path()..addPolygon(shape.fill(part), true), Paint()..color = color.withValues(alpha: ink.fill));

    // The edge lies on top of the see-through band, and under a badge, so only its outer half shows.
    if (kind == MarkKind.highlight) fill();
    stroke(under, ink.edge);
    if (kind == MarkKind.number) fill();
    if (ink.line > 0) stroke(color, ink.line);
    if (part < 1) {
      final tip = shape.penTip(part);
      canvas
        ..drawCircle(tip, (ink.penTip + 3) / 2, Paint()..color = under)
        ..drawCircle(tip, ink.penTip / 2, Paint()..color = color);
    }
    if (mark.number != null) {
      final number = _words('${mark.number}', 15, part);
      number
        ..paint(canvas, shape.bounds.center - number.size.center(Offset.zero))
        ..dispose();
    }
    if (withLabels && mark.tag.label.isNotEmpty) _label(canvas, mark.tag.label, shape, color, under);
  }

  void _label(Canvas canvas, String label, MarkShape shape, Color color, Color under) {
    final words = _words(label, 12, 1, maxWidth: max(shape.screen.width - 24, 0));
    final place = shape.labelRect(Size(words.width + 14, max(21, words.height + 4)));
    canvas
      ..drawRRect(RRect.fromRectAndRadius(place.inflate(1), const Radius.circular(6)), Paint()..color = under)
      ..drawRRect(RRect.fromRectAndRadius(place, const Radius.circular(5)), Paint()..color = color);
    words
      ..paint(canvas, place.center - words.size.center(Offset.zero))
      ..dispose();
  }

  static TextPainter _words(String text, double size, double opacity, {double maxWidth = double.infinity}) => TextPainter(
        text: TextSpan(text: text, style: TextStyle(fontSize: size, fontWeight: FontWeight.w700, color: MarkColors.edge.withValues(alpha: opacity))),
        textDirection: TextDirection.ltr,
        maxLines: 1,
        ellipsis: '…',
      )..layout(maxWidth: maxWidth);

  @override
  bool shouldRepaint(PhotoMarksPainter oldDelegate) =>
      !identical(oldDelegate.marks, marks) || oldDelegate.picture != picture || oldDelegate.point != point || oldDelegate.drawn != drawn || oldDelegate.line != line || oldDelegate.withLabels != withLabels;
}
