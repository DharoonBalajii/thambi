// Keeps what Android shows for Thambi right: the planned study reminders and the home screen widget.
// It looks again a few seconds after the last change, when Thambi comes back, and when the time of
// the reminder changes. It also finds a focus session that ended while Thambi was closed.
import 'dart:async';

import 'app_controller.dart';
import 'notices.dart';
import 'phone_parts.dart';
import 'study_reminder.dart';
import 'study_widget.dart';

class StudyUpkeep {
  StudyUpkeep(this._app, {Notices? notices}) : _notices = notices ?? _app.notices;
  final AppController _app;
  final Notices _notices;

  /// Reviewing changes a card every few seconds: planning waits until that is over.
  static const wait = Duration(seconds: 3);

  Timer? _timer;
  Future<void> _running = Future.value();
  String? _time;
  bool? _isHere, _hidesSubject;

  /// What was planned and shown last. The same thing is not sent to Android twice.
  String? _planned, _shown;

  void start() {
    _app.store.addListener(_soon);
    _app.addListener(_onApp);
    _onApp();
  }

  void dispose() {
    _app.store.removeListener(_soon);
    _app.removeListener(_onApp);
    _timer?.cancel();
  }

  /// Thambi is on the screen again. Days went by, or Android lost what was planned.
  void back() {
    _planned = null;
    _shown = null;
    if (!_app.ready) return;
    _app.focus.check();
    unawaited(run());
  }

  /// Thambi leaves the screen, and Android may end it any moment: a change that still waits is
  /// looked at now.
  void left() {
    if (_timer != null) unawaited(run());
  }

  /// Signed in and agreed. A locked app counts too: a reminder says nothing about the student.
  bool get _isInUse => _app.signedIn && _app.hasAgreed;

  void _onApp() {
    if (!_app.ready) return;
    final isHere = _isInUse, time = _app.settings.studyReminder, hidesSubject = _app.settings.appLock;
    if (isHere == _isHere && time == _time && hidesSubject == _hidesSubject) return;
    final isStart = _isHere == null;
    _isHere = isHere;
    _time = time;
    _hidesSubject = hidesSubject;
    // Counting a session tells the store's listeners, and this may be called by one of them.
    if (isStart) scheduleMicrotask(_app.focus.check);
    unawaited(run());
  }

  void _soon() {
    _timer?.cancel();
    _timer = Timer(wait, () => unawaited(run()));
  }

  /// One after another, so an older plan never ends up on top of a newer one.
  Future<void> run() {
    _timer?.cancel();
    _timer = null;
    return _running = _running.then((_) => _look(), onError: (Object _) => _look());
  }

  Future<void> _look() async {
    if (!_app.ready) return;
    final isHere = _isInUse;
    final reminders = isHere ? plannedReminders(_app.study, time: _app.settings.studyReminder) : const <PlannedNotice>[];
    final planned = [isHere, for (final reminder in reminders) '${reminder.at.millisecondsSinceEpoch} ${reminder.body}'].join('\n');
    if (planned != _planned) {
      _planned = planned;
      await _notices.reschedule(isHere ? reminderNotices : studyNotices, reminders);
    }
    // Signing out empties the widget itself.
    if (!isHere || !_isInUse) return;
    final facts = widgetFacts(_app.store, _app.study, hideSubject: _app.settings.appLock);
    final shown = [facts.exam, facts.examDay, for (final due in facts.due) due.millisecondsSinceEpoch].join('\n');
    if (shown == _shown) return;
    _shown = shown;
    await PhoneWidget.update(exam: facts.exam, examDay: facts.examDay, due: facts.due);
  }
}
