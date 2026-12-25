// Small shared pieces. Each animation here has a reduce-motion path (Motion.of).
import 'package:flutter/material.dart';
import 'package:intl/intl.dart';

import 'tokens.dart';

/// A grouped, rounded surface for a list of rows. Never put one inside another.
class Group extends StatelessWidget {
  const Group({super.key, required this.children, this.padding = EdgeInsets.zero});
  final List<Widget> children;
  final EdgeInsets padding;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final rows = <Widget>[];
    for (var i = 0; i < children.length; i++) {
      if (i > 0) rows.add(Divider(indent: Space.lg, color: c.border));
      rows.add(children[i]);
    }
    // Material, not a coloured box: list rows paint their tap ripple on the nearest Material, and a
    // coloured box in between would hide it.
    return Material(
      color: c.surface1,
      borderRadius: BorderRadius.circular(Radii.lg),
      clipBehavior: Clip.antiAlias,
      child: Padding(padding: padding, child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: rows)),
    );
  }
}

/// A [Group] for a list that may be long: a row is built only when it comes near the screen.
class SliverGroup extends StatelessWidget {
  const SliverGroup({super.key, required this.count, required this.row});
  final int count;
  final Widget Function(BuildContext context, int index) row;

  @override
  Widget build(BuildContext context) {
    const round = Radius.circular(Radii.lg);
    return SliverList.builder(
      itemCount: count,
      itemBuilder: (context, i) => Material(
        color: context.colors.surface1,
        borderRadius: BorderRadius.vertical(top: i == 0 ? round : Radius.zero, bottom: i == count - 1 ? round : Radius.zero),
        clipBehavior: Clip.antiAlias,
        child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          if (i > 0) Divider(indent: Space.lg, color: context.colors.border),
          row(context, i),
        ]),
      ),
    );
  }
}

class SectionLabel extends StatelessWidget {
  const SectionLabel(this.text, {super.key, this.trailing});
  final String text;
  final Widget? trailing;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.fromLTRB(Space.xs, Space.xl, Space.xs, Space.sm),
        child: Row(children: [
          Expanded(child: Text(text, style: context.text.labelMedium)),
          ?trailing,
        ]),
      );
}

/// A number that changes digit by digit (the Today countdown). Each digit slides on its own.
class RollingNumber extends StatelessWidget {
  const RollingNumber(this.value, {super.key, required this.style});
  final int value;
  final TextStyle style;

  @override
  Widget build(BuildContext context) {
    final digits = '$value'.split('');
    final duration = Motion.of(context, Motion.slow);
    return Row(mainAxisSize: MainAxisSize.min, children: [
      for (var i = 0; i < digits.length; i++)
        AnimatedSwitcher(
          duration: duration,
          switchInCurve: Motion.ease,
          switchOutCurve: Curves.easeIn,
          transitionBuilder: (child, animation) => ClipRect(
            child: SlideTransition(
              position: Tween(begin: const Offset(0, 0.6), end: Offset.zero).animate(animation),
              child: FadeTransition(opacity: animation, child: child),
            ),
          ),
          child: Text(digits[i], key: ValueKey('${digits.length}-$i-${digits[i]}'), style: style),
        ),
    ]);
  }
}

/// A short check that draws itself once (after saving exams).
class SuccessTick extends StatefulWidget {
  const SuccessTick({super.key, this.size = 56});
  final double size;
  @override
  State<SuccessTick> createState() => _SuccessTickState();
}

class _SuccessTickState extends State<SuccessTick> with SingleTickerProviderStateMixin {
  late final AnimationController _controller = AnimationController(vsync: this, duration: Motion.slow);

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (context.reduceMotion) {
      _controller.value = 1;
    } else if (!_controller.isAnimating && _controller.value == 0) {
      _controller.forward();
    }
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Container(
      width: widget.size,
      height: widget.size,
      decoration: BoxDecoration(color: c.successSubtle, shape: BoxShape.circle),
      child: AnimatedBuilder(
        animation: CurvedAnimation(parent: _controller, curve: Motion.ease),
        builder: (context, _) => CustomPaint(painter: _TickPainter(_controller.value, c.success)),
      ),
    );
  }
}

class _TickPainter extends CustomPainter {
  _TickPainter(this.progress, this.color);
  final double progress;
  final Color color;

  @override
  void paint(Canvas canvas, Size size) {
    final path = Path()
      ..moveTo(size.width * 0.30, size.height * 0.52)
      ..lineTo(size.width * 0.44, size.height * 0.66)
      ..lineTo(size.width * 0.71, size.height * 0.38);
    final metric = path.computeMetrics().first;
    canvas.drawPath(
      metric.extractPath(0, metric.length * progress),
      Paint()
        ..color = color
        ..style = PaintingStyle.stroke
        ..strokeWidth = size.width * 0.07
        ..strokeCap = StrokeCap.round
        ..strokeJoin = StrokeJoin.round,
    );
  }

  @override
  bool shouldRepaint(_TickPainter old) => old.progress != progress;
}

/// Appears with a small rise, [index] places it in a short stagger. Nothing moves with reduce motion.
class Reveal extends StatelessWidget {
  const Reveal({super.key, required this.child, this.index = 0});
  final Widget child;
  final int index;

  @override
  Widget build(BuildContext context) {
    if (context.reduceMotion) return child;
    final delay = Motion.stagger * index.clamp(0, 8);
    final total = Motion.medium + delay;
    return TweenAnimationBuilder<double>(
      tween: Tween(begin: 0, end: 1),
      duration: total,
      curve: Interval(delay.inMilliseconds / total.inMilliseconds, 1, curve: Motion.ease),
      builder: (context, t, child) => Opacity(opacity: t, child: Transform.translate(offset: Offset(0, (1 - t) * 8), child: child)),
      child: child,
    );
  }
}

/// "Mon 15 Mar" / "Monday 15 March"
String shortDate(String date) => DateFormat('EEE d MMM').format(DateTime.parse(date));
String longDate(String date) => DateFormat('EEEE d MMMM').format(DateTime.parse(date));

/// "Today", "Tomorrow", "In 5 days", "3 days ago"
String relativeDays(int days) => switch (days) {
      0 => 'Today',
      1 => 'Tomorrow',
      -1 => 'Yesterday',
      _ when days > 1 => 'In $days days',
      _ => '${-days} days ago',
    };

class EmptyState extends StatelessWidget {
  const EmptyState({super.key, required this.icon, required this.title, required this.body, this.action});
  final IconData icon;
  final String title;
  final String body;
  final Widget? action;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: Space.xxl, vertical: Space.xxl),
      child: Column(mainAxisSize: MainAxisSize.min, children: [
        Icon(icon, size: 36, color: c.textTertiary),
        const SizedBox(height: Space.md),
        Text(title, style: context.text.titleMedium, textAlign: TextAlign.center),
        const SizedBox(height: Space.xs),
        Text(body, style: context.text.bodyMedium, textAlign: TextAlign.center),
        if (action != null) ...[const SizedBox(height: Space.lg), action!],
      ]),
    );
  }
}
