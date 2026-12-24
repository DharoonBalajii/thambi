// The app lock while Thambi runs: when it is locked (rules/lock_rule.dart), asking Android, and
// turning it on and off. The pages are covered by features/lock/app_lock_gate.dart.
import 'dart:async';

import 'package:flutter/foundation.dart';

import '../rules/lock_rule.dart';
import 'phone_parts.dart';
import 'phone_settings.dart';

enum LockChange {
  done,

  /// This phone has no PIN, pattern or fingerprint of its own to ask for.
  noScreenLock,

  /// Android's lock screen was closed without unlocking.
  notConfirmed,
}

class AppLock extends ChangeNotifier {
  AppLock(this._settings) : _rule = LockRule(on: _settings.appLock) {
    _settings.addListener(_follow);
  }

  final PhoneSettings _settings;
  final LockRule _rule;
  bool _asking = false;
  bool _wasTurnedOff = false;

  @visibleForTesting
  DateTime Function() now = DateTime.now;

  bool get locked => _rule.locked;

  /// The phone's screen lock was removed, so Thambi opened without asking and turned the switch
  /// off. True until the student has read it.
  bool get wasTurnedOff => _wasTurnedOff;

  void noticeRead() {
    _wasTurnedOff = false;
    notifyListeners();
  }

  /// Called when the first page is drawn.
  void start() {
    unawaited(PhoneLock.hideInRecents(_rule.on));
    resumed();
  }

  /// Thambi went off the screen.
  void left() => _rule.left(now());

  /// Thambi is about to be on the screen again.
  void back() {
    final before = locked;
    _rule.back(now());
    if (locked != before) notifyListeners();
  }

  /// Thambi is on the screen and can show Android's lock screen.
  void resumed() {
    if (_rule.takeAsk()) unawaited(unlock());
  }

  Future<void> unlock() async {
    if (_asking || !locked) return;
    _asking = true;
    try {
      if (await PhoneLock.canConfirm()) {
        await _confirm('Unlock Thambi');
      } else {
        // The screen lock was removed after the switch was turned on: there is nothing left to
        // ask for, and staying locked would shut the student out of their own notes.
        _wasTurnedOff = true;
        _settings.appLock = false;
      }
    } finally {
      _asking = false;
      notifyListeners();
    }
  }

  Future<LockChange> turnOn() => _turn(on: true);
  Future<LockChange> turnOff() => _turn(on: false);

  /// Both ways it asks once, so nobody else changes it on a phone that lies open.
  Future<LockChange> _turn({required bool on}) async {
    if (_asking) return LockChange.notConfirmed;
    _asking = true;
    try {
      if (!await PhoneLock.canConfirm()) {
        if (on) return LockChange.noScreenLock;
      } else if (!await _confirm(on ? 'Turn on the app lock' : 'Turn off the app lock')) {
        return LockChange.notConfirmed;
      }
      _settings.appLock = on;
      return LockChange.done;
    } finally {
      _asking = false;
    }
  }

  Future<bool> _confirm(String title) async {
    final yes = await PhoneLock.confirm(title: title, text: 'Use your fingerprint, face or PIN.');
    final before = locked;
    _rule.answered(yes: yes);
    if (locked != before) notifyListeners();
    return yes;
  }

  /// The switch changed here, or signing out cleared it.
  void _follow() {
    final on = _settings.appLock;
    if (on == _rule.on) return;
    _rule.turn(on: on);
    unawaited(PhoneLock.hideInRecents(on));
    notifyListeners();
  }

  @override
  void dispose() {
    _settings.removeListener(_follow);
    super.dispose();
  }
}
