// What the app asks Android for, one small class for each Kotlin part in android/app: the app
// lock, the phone's own voice and hearing, things shared into Thambi, the home screen widget, the
// calendar, and what Android knows about Thambi itself.
// Where a part is missing (tests, another system) every call answers "not available".
import 'dart:async';

import 'package:flutter/services.dart';

import '../rules/calendar_event.dart';

Future<T?> _ask<T>(MethodChannel channel, String method, [Map<String, Object?>? arguments]) async {
  try {
    return await channel.invokeMethod<T>(method, arguments);
  } on MissingPluginException {
    return null;
  } on PlatformException {
    return null;
  }
}

/// The phone's own fingerprint, face or PIN check. Thambi only learns yes or no.
class PhoneLock {
  static const _channel = MethodChannel('thambi/lock');

  /// Whether this phone has a screen lock at all.
  static Future<bool> canConfirm() async => await _ask<bool>(_channel, 'canConfirm') ?? false;
  static Future<bool> confirm({required String title, required String text}) async => await _ask<bool>(_channel, 'confirm', {'title': title, 'text': text}) ?? false;

  /// Hides the app's contents in the recent-apps view.
  static Future<void> hideInRecents(bool on) => _ask<void>(_channel, 'hideInRecents', {'on': on});

  /// Puts Thambi in the background, as the back button does on its first page.
  static Future<void> goAway() => _ask<void>(_channel, 'goAway');
}

/// How this phone can turn speech into text.
enum Hearing {
  /// On the phone itself: no sound leaves it.
  onPhone,

  /// Only through the phone's speech service, which may send sound to its maker.
  throughService,
  none,
}

sealed class VoiceEvent {
  const VoiceEvent();
}

/// Reading aloud reached part [index].
class SpeakingPart extends VoiceEvent {
  const SpeakingPart(this.index);
  final int index;
}

/// Reading aloud finished.
class SpokenAll extends VoiceEvent {
  const SpokenAll();
}

/// [reason]: noVoice, noLanguage or error.
class SpeakFailed extends VoiceEvent {
  const SpeakFailed(this.reason);
  final String reason;
}

/// The microphone is open.
class ListeningStarted extends VoiceEvent {
  const ListeningStarted();
}

/// Words so far, or all of them when [isFinal].
class HeardText extends VoiceEvent {
  const HeardText(this.text, {required this.isFinal});
  final String text;
  final bool isFinal;
}

/// [reason]: none, noPermission, noLanguage, nothingHeard, network or error.
class ListenFailed extends VoiceEvent {
  const ListenFailed(this.reason);
  final String reason;
}

class PhoneVoice {
  PhoneVoice._() {
    _channel.setMethodCallHandler(_heard);
  }
  static final PhoneVoice instance = PhoneVoice._();
  static const _channel = MethodChannel('thambi/voice');

  final _events = StreamController<VoiceEvent>.broadcast();
  Stream<VoiceEvent> get events => _events.stream;

  Future<Object?> _heard(MethodCall call) async {
    final value = call.arguments;
    switch (call.method) {
      case 'speaking' when value is int:
        _events.add(SpeakingPart(value));
      case 'spoken':
        _events.add(const SpokenAll());
      case 'speakFailed':
        _events.add(SpeakFailed(value is String ? value : 'error'));
      case 'listening':
        _events.add(const ListeningStarted());
      case 'heard' when value is Map:
        final text = value['text'];
        _events.add(HeardText(text is String ? text : '', isFinal: value['final'] == true));
      case 'listenFailed':
        _events.add(ListenFailed(value is String ? value : 'error'));
    }
    return null;
  }

  /// Reads [parts] one after another. [language] is a tag such as "ta-IN"; empty means the phone's own.
  Future<void> speak(List<String> parts, {double rate = 1, String language = ''}) => _ask<void>(_channel, 'speak', {'parts': parts, 'rate': rate, 'language': language});
  Future<void> stopSpeaking() => _ask<void>(_channel, 'stopSpeaking');

  Future<Hearing> hearing() async => switch (await _ask<String>(_channel, 'hearing')) {
        'phone' => Hearing.onPhone,
        'service' => Hearing.throughService,
        _ => Hearing.none,
      };

  /// Starts listening; words arrive in [events]. Android asks for the microphone the first time.
  Future<void> listen({String language = '', required bool allowService}) => _ask<void>(_channel, 'listen', {'language': language, 'allowService': allowService});

  /// The student stopped talking: the last words still arrive.
  Future<void> stopListening() => _ask<void>(_channel, 'stopListening');
  Future<void> cancelListening() => _ask<void>(_channel, 'cancelListening');
}

sealed class SharedItem {
  const SharedItem();
}

/// Text another app shared, or selected text with "Explain with Thambi" ([explain]).
class SharedText extends SharedItem {
  const SharedText(this.text, {required this.explain});
  final String text;
  final bool explain;
}

/// Pictures, as files in the app's own cache.
class SharedPictures extends SharedItem {
  const SharedPictures(this.paths);
  final List<String> paths;
}

/// A PDF, as a file in the app's own cache. [pages] is 0 when it cannot be opened.
class SharedPdf extends SharedItem {
  const SharedPdf(this.path, this.pages);
  final String path;
  final int pages;
}

class SharedUnreadable extends SharedItem {
  const SharedUnreadable();
}

class PhoneShare {
  PhoneShare._() {
    _channel.setMethodCallHandler((call) async {
      if (call.method == 'arrived') _arrived.add(null);
      return null;
    });
  }
  static final PhoneShare instance = PhoneShare._();
  static const _channel = MethodChannel('thambi/share');

  final _arrived = StreamController<void>.broadcast();

  /// Something was shared while the app was open: call [collect].
  Stream<void> get arrived => _arrived.stream;

  /// What the app was opened with, once.
  Future<SharedItem?> collect() async {
    final item = await _ask<Map<Object?, Object?>>(_channel, 'take');
    if (item == null) return null;
    final text = item['text'], paths = item['paths'], path = item['path'], pages = item['pages'];
    return switch (item['kind']) {
      'text' when text is String && text.isNotEmpty => SharedText(text, explain: item['explain'] == true),
      'pictures' when paths is List && paths.isNotEmpty => SharedPictures(paths.whereType<String>().toList()),
      'pdf' when path is String => SharedPdf(path, pages is int ? pages : 0),
      'unreadable' => const SharedUnreadable(),
      _ => null,
    };
  }

  /// Draws pages of a shared PDF as pictures. Fewer files than asked for means the rest could not be drawn.
  Future<List<String>> pdfPages(String path, {int from = 0, int count = 1, int width = 1400}) async =>
      (await _ask<List<Object?>>(_channel, 'pdfPages', {'path': path, 'from': from, 'count': count, 'width': width}))?.whereType<String>().toList() ?? const [];

  /// Deletes what was shared from the app's cache.
  Future<void> clear() => _ask<void>(_channel, 'clear');
}

/// The home screen widget. Its few numbers stay on the phone.
class PhoneWidget {
  static const _channel = MethodChannel('thambi/widget');

  /// [due] holds when each flashcard is due, so the widget's count stays right by itself.
  static Future<void> update({String? exam, String? examDay, required List<DateTime> due}) =>
      _ask<void>(_channel, 'update', {'exam': exam, 'examDay': examDay, 'due': [for (final d in due.take(500)) d.millisecondsSinceEpoch]});
  static Future<void> clear() => _ask<void>(_channel, 'clear');

  /// Whether this phone can offer to add the widget for the student.
  static Future<bool> canAdd() async => await _ask<bool>(_channel, 'canAdd') ?? false;
  static Future<bool> add() async => await _ask<bool>(_channel, 'add') ?? false;
}

/// The phone's calendar app. It shows its own "new event" page, filled in, and the student saves
/// it there: Thambi needs no permission and never sees the calendar.
class PhoneCalendar {
  static const _channel = MethodChannel('thambi/calendar');

  /// False when no app on this phone takes new events.
  static Future<bool> add(CalendarEvent event) async =>
      await _ask<bool>(_channel, 'add', {
        'title': event.title,
        'begin': event.begin.millisecondsSinceEpoch,
        'end': event.end?.millisecondsSinceEpoch,
        'place': event.place,
        'allDay': event.allDay,
      }) ??
      false;
}

/// What Android knows about Thambi itself.
class PhoneApp {
  static const _channel = MethodChannel('thambi/app');

  /// Thambi's version ("0.1.0+1") and Android's ("16").
  static Future<({String? app, String? android})> versions() async {
    final versions = await _ask<Map<Object?, Object?>>(_channel, 'versions');
    final app = versions?['app'], android = versions?['android'];
    return (app: app is String ? app : null, android: android is String ? android : null);
  }

  /// Whether the student already let Thambi use the camera.
  static Future<bool> cameraAllowed() async => await _ask<bool>(_channel, 'cameraAllowed') ?? false;

  /// Opens Thambi's page in Android's settings, where the camera can be allowed again.
  static Future<bool> openSettings() async => await _ask<bool>(_channel, 'openSettings') ?? false;
}
