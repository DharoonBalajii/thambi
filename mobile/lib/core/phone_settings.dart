// Choices the student makes on this phone. They stay on this phone, in the same file as its copy
// of the data, and signing out clears them with everything else.
import 'package:flutter/foundation.dart';

import 'local_store.dart';

class PhoneSettings extends ChangeNotifier {
  PhoneSettings(this._store);
  final LocalStore _store;

  String? _read(String key) => _store.meta('set.$key');

  void _write(String key, String value) {
    if (_read(key) == value) return;
    _store.setMeta('set.$key', value);
    notifyListeners();
  }

  /// Signing out emptied the store: readers look again.
  void cleared({required bool welcomeDone}) {
    if (welcomeDone) _store.setMeta('set.welcome', '1');
    notifyListeners();
  }

  bool _flag(String key, {required bool fallback}) => switch (_read(key)) { '1' => true, '0' => false, _ => fallback };
  void _setFlag(String key, bool value) => _write(key, value ? '1' : '0');

  /// The three welcome pages were shown.
  bool get welcomeDone => _flag('welcome', fallback: false);
  set welcomeDone(bool v) => _setFlag('welcome', v);

  /// The version of the privacy policy the student agreed to on this phone. 0: none yet.
  int get agreedPolicy => int.tryParse(_read('policy') ?? '') ?? 0;
  set agreedPolicy(int version) => _write('policy', '$version');

  /// Sync with Thambi Cloud. Off: the app works from its own copy and sends nothing.
  bool get syncOn => _flag('sync', fallback: true);
  set syncOn(bool v) => _setFlag('sync', v);

  /// Exam reminders on this phone. Off: Thambi Cloud does not know where to send them.
  bool get examReminders => _flag('examReminders', fallback: true);
  set examReminders(bool v) => _setFlag('examReminders', v);

  /// Show the subject in reminders on the lock screen. Off: "An exam is close".
  bool get subjectInReminders => _flag('subjectInReminders', fallback: false);
  set subjectInReminders(bool v) => _setFlag('subjectInReminders', v);

  /// Ask for the phone's fingerprint or PIN when Thambi opens.
  bool get appLock => _flag('lock', fallback: false);
  set appLock(bool v) => _setFlag('lock', v);

  /// Crash reports: the kind of error and the place in the code, nothing else. They start only
  /// once the policy is agreed to.
  bool get crashReports => _flag('crashes', fallback: true);
  set crashReports(bool v) => _setFlag('crashes', v);

  /// Asking out loud through the phone's speech service, on phones that cannot do it by themselves.
  bool get speechServiceAllowed => _flag('speechService', fallback: false);
  set speechServiceAllowed(bool v) => _setFlag('speechService', v);

  /// A question asked out loud goes as soon as the student lets go of the microphone.
  bool get sendOnRelease => _flag('sendOnRelease', fallback: false);
  set sendOnRelease(bool v) => _setFlag('sendOnRelease', v);

  /// The student has read what happens to a picture that goes with a question.
  bool get pictureExplained => _flag('pictureExplained', fallback: false);
  set pictureExplained(bool v) => _setFlag('pictureExplained', v);

  /// The student has read what the computer needs for scanned pages to arrive.
  bool get scanExplained => _flag('scanExplained', fallback: false);
  set scanExplained(bool v) => _setFlag('scanExplained', v);

  /// Answer language and marks format: the same words the Mac and Windows apps save.
  String get answerLanguage => _read('answerLanguage') ?? '';
  set answerLanguage(String v) => _write('answerLanguage', v);
  String get answerFormat => _read('answerFormat') ?? '';
  set answerFormat(String v) => _write('answerFormat', v);

  /// When the daily "cards due" reminder comes, as "HH:mm". Empty: off.
  String get studyReminder => _read('studyReminder') ?? '';
  set studyReminder(String v) => _write('studyReminder', v);

  /// Length of one focus session in minutes.
  int get focusMinutes => (int.tryParse(_read('focusMinutes') ?? '') ?? 25).clamp(5, 120);
  set focusMinutes(int v) => _write('focusMinutes', '${v.clamp(5, 120)}');
}
