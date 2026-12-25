// The focus timer while Thambi runs. The session itself is one moment kept in the store, so this
// only looks at the clock: nothing has to stay awake, and a session that ended while Thambi was
// closed is found and counted when it opens again.
import 'dart:async';

import '../rules/exam.dart' show dateKey;
import '../rules/study_timer.dart';
import 'notices.dart';
import 'study_store.dart';

/// The number of the notification at the end of a session.
const focusNotice = 910;

class StudyFocus {
  StudyFocus(this._study, this._notices);
  final StudyStore _study;
  final Notices _notices;

  /// Milliseconds that were left at the last look, to notice a clock that was set back.
  int? _left;

  /// Minutes of the session that ended last, until the next one starts or the page is left.
  int? finished;

  FocusSession? get session => _study.focus;
  int secondsLeft() => session?.secondsLeft(_study.now()) ?? 0;

  void start(int minutes) {
    finished = null;
    _left = null;
    final session = FocusSession.starting(_study.now(), minutes);
    _study.setFocus(session);
    unawaited(plan());
  }

  /// Stops before the end. Returns the whole minutes that count.
  int stop() {
    check();
    final session = this.session, now = _study.now();
    if (session == null) return 0;
    final minutes = session.studied(now);
    _left = null;
    _study.endFocus(minutes: minutes, day: dateKey(now));
    unawaited(plan());
    return minutes;
  }

  /// Looks at the clock. A session that is over is counted once, on the day it ended. True when that
  /// happened just now.
  bool check() {
    final session = this.session, now = _study.now();
    if (session == null) {
      _left = null;
      return false;
    }
    final before = _left;
    // Two seconds, so the small corrections a phone makes to its clock do not count.
    if (session.isAheadOf(now) || (before != null && session.millisecondsLeft(now) > before + 2000)) {
      final moved = session.withLeft(before ?? session.millisecondsLeft(now), now);
      _study.setFocus(moved);
      _left = moved.millisecondsLeft(now);
      unawaited(plan());
      return false;
    }
    if (!session.isOver(now)) {
      _left = session.millisecondsLeft(now);
      return false;
    }
    _left = null;
    finished = session.minutes;
    _study.endFocus(minutes: session.minutes, day: dateKey(DateTime.fromMillisecondsSinceEpoch(session.end)));
    return true;
  }

  Future<void> _planning = Future.value();

  /// Plans the notification at the end of the session, or takes it back when there is none. One after
  /// another, so a session stopped at once does not leave its notification behind. Asking Android for
  /// permission is up to the page: the timer itself works without.
  Future<void> plan() => _planning = _planning.then((_) => _plan());

  Future<void> _plan() async {
    final isAllowed = await _notices.isAllowed, session = this.session;
    await _notices.reschedule(const [focusNotice], [
      if (session != null && isAllowed && !session.isOver(_study.now()))
        PlannedNotice(id: focusNotice, at: DateTime.fromMillisecondsSinceEpoch(session.end), title: 'Focus session done', body: '${durationLabel(session.minutes)}. Take a short break.', location: '/focus'),
    ]);
  }

  /// The student signed out or deleted their data: the session goes without being counted.
  void forget() {
    _left = null;
    finished = null;
    if (session != null) _study.endFocus(day: dateKey(_study.now()));
  }
}
