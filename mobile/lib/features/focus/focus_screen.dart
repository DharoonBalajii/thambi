// The focus timer: a quiet stretch of study. Its minutes count toward the day and the streak. The
// time is worked out from the moment the session ends, so it is right after the phone slept or
// Thambi was closed.
import 'dart:async';
import 'dart:math';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/app_controller.dart';
import '../../core/phone_parts.dart';
import '../../core/study_focus.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/study_timer.dart';
import '../practice/practice_parts.dart' show BottomActions, streakText;

class FocusScreen extends ConsumerStatefulWidget {
  const FocusScreen({super.key});

  @override
  ConsumerState<FocusScreen> createState() => _FocusScreenState();
}

class _FocusScreenState extends ConsumerState<FocusScreen> {
  late final AppController _app;
  Timer? _timer;

  /// Null until Android has answered.
  bool? _canNotify;

  /// Minutes counted when the student stopped early.
  int? _stopped;

  StudyFocus get _focus => _app.focus;

  @override
  void initState() {
    super.initState();
    _app = ref.read(appProvider);
    // After the first frame: counting a session that ended meanwhile tells the store's listeners.
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) _tick();
    });
    unawaited(_learnNotifications());
  }

  @override
  void dispose() {
    _timer?.cancel();
    // What the last session said is read. The next visit starts fresh.
    _focus.finished = null;
    super.dispose();
  }

  Future<void> _learnNotifications() async {
    final can = await _app.notices.isAllowed;
    if (mounted) setState(() => _canNotify = can);
  }

  void _tick() {
    _focus.check();
    if (_focus.session == null) {
      _timer?.cancel();
      _timer = null;
    } else {
      _timer ??= Timer.periodic(const Duration(seconds: 1), (_) => _tick());
    }
    setState(() {});
  }

  void _start(int minutes) {
    _stopped = null;
    _focus.start(minutes);
    _tick();
  }

  void _stop() {
    final minutes = _focus.stop();
    // It may have ended by itself in the very moment of the press.
    _stopped = _focus.finished == null ? minutes : null;
    _tick();
  }

  Future<void> _allow() async {
    final messenger = ScaffoldMessenger.of(context);
    final can = await _app.notices.askPermission();
    if (can) {
      await _focus.plan();
    } else {
      // Without `persist: false` a message with a button stays until it is pressed.
      messenger.showSnackBar(const SnackBar(persist: false, content: Text('Android does not let Thambi show notifications.'), action: SnackBarAction(label: 'Open settings', onPressed: PhoneApp.openSettings)));
    }
    if (mounted) setState(() => _canNotify = can);
  }

  @override
  Widget build(BuildContext context) {
    ref.watch(storeProvider);
    final session = _focus.session;
    return Scaffold(
      appBar: AppBar(title: const Text('Focus')),
      body: Column(children: [
        Expanded(
          child: Center(
            child: SingleChildScrollView(
              padding: const EdgeInsets.all(Space.xl),
              child: session == null ? _before(context) : _Ring(session: session, seconds: _focus.secondsLeft()),
            ),
          ),
        ),
        BottomActions(children: [
          if (_canNotify == false)
            Wrap(alignment: WrapAlignment.center, crossAxisAlignment: WrapCrossAlignment.center, spacing: Space.sm, children: [
              Text('Thambi can tell you when the time is up.', style: context.text.bodyMedium),
              TextButton(onPressed: _allow, style: TextButton.styleFrom(minimumSize: const Size(48, 48)), child: const Text('Allow')),
            ]),
          if (session == null)
            FilledButton(onPressed: () => _start(_app.settings.focusMinutes), child: const Text('Start'))
          else
            OutlinedButton(onPressed: _stop, child: const Text('Stop')),
        ]),
      ]),
    );
  }

  /// Before a session, and right after one.
  Widget _before(BuildContext context) {
    final settings = ref.watch(settingsProvider), totals = _app.study.totals(), finished = _focus.finished, stopped = _stopped;
    final chosen = settings.focusMinutes, streak = streakText(totals.streak);
    return Column(mainAxisSize: MainAxisSize.min, children: [
      if (finished != null) ...[
        const SuccessTick(),
        const SizedBox(height: Space.lg),
        Semantics(liveRegion: true, child: Text('$finished minutes done. Take a short break.', style: context.text.titleLarge, textAlign: TextAlign.center)),
        const SizedBox(height: Space.xxl),
      ] else if (stopped != null) ...[
        Semantics(
          liveRegion: true,
          child: Text(
            stopped == 0 ? 'Stopped before a whole minute was over.' : '$stopped ${stopped == 1 ? 'minute' : 'minutes'} counted.',
            style: context.text.titleLarge,
            textAlign: TextAlign.center,
          ),
        ),
        const SizedBox(height: Space.xxl),
      ],
      Text('How long?', style: context.text.bodyLarge),
      const SizedBox(height: Space.md),
      Wrap(alignment: WrapAlignment.center, spacing: Space.sm, runSpacing: Space.sm, children: [
        // A length kept from an older version of the app is offered too.
        for (final minutes in ({...focusChoices, chosen}.toList()..sort()))
          ChoiceChip(
            label: Text(durationLabel(minutes), style: const TextStyle(fontFamily: monoFamily)),
            selected: minutes == chosen,
            selectedColor: context.colors.accentSubtle,
            onSelected: (_) => settings.focusMinutes = minutes,
          ),
      ]),
      if (totals.minutesToday > 0 || streak != null) ...[
        const SizedBox(height: Space.xxl),
        Text([if (totals.minutesToday > 0) '${durationLabel(totals.minutesToday)} today', ?streak].join(', '), style: context.text.bodyMedium, textAlign: TextAlign.center),
      ],
    ]);
  }
}

/// The time left, in a ring that empties.
class _Ring extends StatelessWidget {
  const _Ring({required this.session, required this.seconds});
  final FocusSession session;
  final int seconds;

  @override
  Widget build(BuildContext context) {
    final c = context.colors, minutes = (seconds / 60).ceil();
    return Semantics(
      // Read once, not with every second that passes.
      label: '$minutes ${minutes == 1 ? 'minute' : 'minutes'} left',
      excludeSemantics: true,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 280),
        child: AspectRatio(
          aspectRatio: 1,
          child: CustomPaint(
            painter: _RingPainter(part: seconds / (session.minutes * 60), color: c.accent, track: c.surface3),
            child: Padding(
              padding: const EdgeInsets.all(Space.xxl + Space.md),
              // Large text shrinks to fit the ring instead of leaving it.
              child: FittedBox(
                fit: BoxFit.scaleDown,
                child: Text(clockLabel(seconds), style: TextStyle(fontFamily: monoFamily, fontSize: 48, fontWeight: FontWeight.w600, color: c.textPrimary)),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _RingPainter extends CustomPainter {
  const _RingPainter({required this.part, required this.color, required this.track});
  final double part;
  final Color color;
  final Color track;

  @override
  void paint(Canvas canvas, Size size) {
    const width = 10.0;
    final area = (Offset.zero & size).deflate(width / 2);
    final line = Paint()
      ..style = PaintingStyle.stroke
      ..strokeWidth = width
      ..strokeCap = StrokeCap.round;
    canvas.drawArc(area, 0, 2 * pi, false, line..color = track);
    if (part > 0) canvas.drawArc(area, -pi / 2, 2 * pi * part.clamp(0, 1), false, line..color = color);
  }

  @override
  bool shouldRepaint(_RingPainter old) => old.part != part || old.color != color || old.track != track;
}
