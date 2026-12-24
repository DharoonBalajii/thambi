// When the app lock asks: at a cold start, and after Thambi was off the screen for more than a
// minute. Times go in, yes or no comes out, so every case has a test. Asking Android happens in
// core/app_lock.dart, covering the pages in features/lock/app_lock_gate.dart.

class LockRule {
  LockRule({required bool on})
      : _on = on,
        _locked = on,
        _askNow = on;

  /// The notification shade and permission questions never take Thambi off the screen. The camera
  /// and Android's own lock screen do, but seldom for longer than this.
  static const grace = Duration(minutes: 1);

  bool _on;
  bool _locked;
  bool _askNow;

  /// The student just closed Android's lock screen without unlocking.
  bool _justClosed = false;
  DateTime? _leftAt;

  bool get on => _on;
  bool get locked => _locked;

  /// Thambi went off the screen. Android says so more than once on the way out: the first counts.
  void left(DateTime now) {
    if (_leftAt != null) return;
    _leftAt = now;
    _justClosed = false;
  }

  /// Thambi is about to be on the screen again.
  void back(DateTime now) {
    final leftAt = _leftAt;
    _leftAt = null;
    if (!_on || leftAt == null) return;
    final away = now.difference(leftAt);
    // A clock that was set back says nothing about how long it was, so that locks too.
    if (!away.isNegative && away <= grace) return;
    _locked = true;
    // Someone who took a while and then closed Android's lock screen is not shown it again at
    // once: the "Unlock" button does that.
    _askNow = !_justClosed;
    _justClosed = false;
  }

  /// Whether to show Android's lock screen without being asked to: once each time Thambi locks.
  bool takeAsk() {
    final ask = _locked && _askNow;
    _askNow = false;
    return ask;
  }

  /// Android's lock screen is done.
  void answered({required bool yes}) {
    if (yes) {
      _locked = false;
      _leftAt = null;
    } else {
      _justClosed = true;
      // The answer can come before or after [back]: either way it is not asked again at once.
      _askNow = false;
    }
  }

  /// The switch in Settings changed. Turning it on does not lock at once: the student has just
  /// shown Android that it is them.
  void turn({required bool on}) {
    _on = on;
    _locked = false;
    _askNow = false;
    _leftAt = null;
  }
}
