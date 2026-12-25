// What reviewing cards and the quick quiz share: the card with its turn, the row of answers under it,
// and a page that looks at the clock once a minute.
import 'dart:async';
import 'dart:math';

import 'package:flutter/material.dart';

import '../../design/components.dart';
import '../../design/tokens.dart';
import '../notes/notes_screen.dart' show BlockView;

/// Builds again every minute while it is on the screen: cards become due and days end while a page
/// is open.
class EveryMinute extends StatefulWidget {
  const EveryMinute({super.key, required this.builder});
  final Widget Function(BuildContext context, DateTime now) builder;

  @override
  State<EveryMinute> createState() => _EveryMinuteState();
}

class _EveryMinuteState extends State<EveryMinute> {
  Timer? _timer;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    // Off while another tab or page is in front. Coming back builds again by itself.
    final isVisible = TickerMode.valuesOf(context).enabled;
    if (isVisible == (_timer != null)) return;
    _timer?.cancel();
    _timer = isVisible ? Timer.periodic(const Duration(minutes: 1), (_) => setState(() {})) : null;
  }

  @override
  void dispose() {
    _timer?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => widget.builder(context, DateTime.now());
}

/// A question, and its answer once it is shown. It turns over once, unless animations are off.
class TurningCard extends StatelessWidget {
  const TurningCard({super.key, required this.id, required this.question, required this.answer, required this.isAnswerShown, required this.label, this.source, required this.onShow});

  /// Another id is another card.
  final String id;
  final String question;
  final String answer;
  final bool isAnswerShown;

  /// The subject, above the question.
  final String label;

  /// Where it came from, under the answer.
  final String? source;
  final VoidCallback onShow;

  @override
  Widget build(BuildContext context) => LayoutBuilder(
        builder: (context, box) => SingleChildScrollView(
          // Another card starts at its top.
          key: ValueKey(id),
          padding: const EdgeInsets.symmetric(horizontal: Space.xl, vertical: Space.md),
          child: ConstrainedBox(
            constraints: BoxConstraints(minHeight: max(0, box.maxHeight - 2 * Space.md)),
            child: Center(
              child: AnimatedSwitcher(
                duration: Motion.of(context, Motion.slow),
                // First the one side goes, then the other comes: never both at once.
                switchInCurve: const Interval(0.5, 1, curve: Motion.ease),
                switchOutCurve: const Interval(0.5, 1, curve: Motion.ease),
                transitionBuilder: (child, animation) => AnimatedBuilder(
                  animation: animation,
                  builder: (context, child) => Transform(
                    alignment: Alignment.center,
                    transform: Matrix4.identity()
                      ..setEntry(3, 2, 0.001)
                      ..rotateY((1 - animation.value) * pi / 2),
                    child: child,
                  ),
                  child: child,
                ),
                child: KeyedSubtree(key: ValueKey(isAnswerShown), child: _face(context)),
              ),
            ),
          ),
        ),
      );

  Widget _face(BuildContext context) {
    final c = context.colors, source = this.source;
    return Material(
      color: c.surface1,
      borderRadius: BorderRadius.circular(Radii.lg),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: isAnswerShown ? null : onShow,
        // The button under the card does the same and says so.
        excludeFromSemantics: true,
        child: Padding(
          padding: const EdgeInsets.all(Space.xl),
          child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            if (label.isNotEmpty) ...[
              Text(label, style: context.text.labelMedium, maxLines: 2, overflow: TextOverflow.ellipsis),
              const SizedBox(height: Space.sm),
            ],
            Text.rich(BlockView.spans(context, question, context.text.titleLarge!)),
            if (isAnswerShown) ...[
              const SizedBox(height: Space.lg),
              Divider(color: c.border),
              const SizedBox(height: Space.lg),
              Semantics(liveRegion: true, child: Text.rich(BlockView.spans(context, answer, context.text.bodyLarge!))),
              if (source != null) ...[
                const SizedBox(height: Space.lg),
                Text(source, style: context.text.labelMedium),
              ],
            ],
          ]),
        ),
      ),
    );
  }
}

/// One answer the student can give about their own memory.
class AnswerChoice {
  const AnswerChoice(this.title, this.onPressed, {this.interval});
  final String title;
  final VoidCallback onPressed;

  /// When the card comes back: "4 days".
  final String? interval;
}

/// The answers side by side. With large text there is no room for that: then two by two, or one
/// under the other.
class AnswerRow extends StatelessWidget {
  const AnswerRow({super.key, required this.choices});
  final List<AnswerChoice> choices;

  @override
  Widget build(BuildContext context) {
    final isLarge = MediaQuery.textScalerOf(context).scale(16) > 21;
    final perRow = !isLarge ? choices.length : (choices.length.isEven ? 2 : 1);
    return Column(mainAxisSize: MainAxisSize.min, children: [
      for (var i = 0; i < choices.length; i += perRow)
        Padding(
          padding: EdgeInsets.only(top: i == 0 ? 0 : Space.sm),
          child: Row(children: [
            for (final (place, choice) in choices.skip(i).take(perRow).indexed) ...[
              if (place > 0) const SizedBox(width: Space.sm),
              Expanded(child: _button(context, choice)),
            ],
          ]),
        ),
    ]);
  }

  Widget _button(BuildContext context, AnswerChoice choice) {
    final c = context.colors, interval = choice.interval;
    return OutlinedButton(
      style: OutlinedButton.styleFrom(
        backgroundColor: c.surface1,
        minimumSize: const Size(48, 60),
        padding: const EdgeInsets.symmetric(horizontal: Space.xs, vertical: Space.sm),
      ),
      onPressed: choice.onPressed,
      child: Column(mainAxisSize: MainAxisSize.min, children: [
        Text(choice.title, textAlign: TextAlign.center, style: const TextStyle(fontSize: 16, fontWeight: FontWeight.w600)),
        if (interval != null) Text(interval, textAlign: TextAlign.center, style: TextStyle(fontFamily: monoFamily, fontSize: 12, color: c.textSecondary)),
      ]),
    );
  }
}

/// What the student does next, at the bottom of the page where one thumb reaches it. It scrolls by
/// itself when large text on a phone held sideways leaves too little room.
class BottomActions extends StatelessWidget {
  const BottomActions({super.key, required this.children});
  final List<Widget> children;

  @override
  Widget build(BuildContext context) => SafeArea(
        top: false,
        child: ConstrainedBox(
          constraints: BoxConstraints(maxHeight: MediaQuery.sizeOf(context).height * 0.6),
          child: SingleChildScrollView(
            primary: false,
            padding: const EdgeInsets.fromLTRB(Space.xl, Space.sm, Space.xl, Space.lg),
            child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: children),
          ),
        ),
      );
}

/// "5 days in a row". Nothing for less than two: a lost streak is not mentioned.
String? streakText(int days) => days < 2 ? null : '$days days in a row';

/// A large number with a word under it. A screen reader says them together.
class BigNumber extends StatelessWidget {
  const BigNumber(this.value, this.label, {super.key});
  final int value;
  final String label;

  @override
  Widget build(BuildContext context) => Semantics(
        container: true,
        label: '$value $label',
        excludeSemantics: true,
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          RollingNumber(value, style: TextStyle(fontFamily: monoFamily, fontSize: 56, fontWeight: FontWeight.w600, color: context.colors.textPrimary, height: 1.1)),
          Text(label, style: context.text.bodyLarge?.copyWith(color: context.colors.textSecondary)),
        ]),
      );
}
