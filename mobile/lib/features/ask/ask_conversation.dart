// A conversation with Thambi: the questions and answers on screen, the one being written, and what
// is in the question field. It lives in memory only: "New", signing out and closing the app end it.
// One belongs to the Ask tab, and one to each note the student asked about.
import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/app_controller.dart';
import '../../core/session.dart';
import '../../rules/answer_format.dart';
import '../../rules/answer_language.dart';
import '../../rules/ask_history.dart';
import '../../rules/ask_note.dart';
import '../../rules/ask_prompt.dart';
import '../../rules/photo_marks.dart';
import '../../rules/writer.dart';

enum AnswerState { writing, done, stopped, failed }

/// One question and its answer, as the page shows them.
class AskEntry {
  AskEntry({required this.words, this.shared = '', this.pictures = const [], this.wasSpoken = false});

  /// What the student typed or said. Empty when they sent only a picture or a text.
  final String words;

  /// A text from another app that went with it.
  final String shared;
  final List<Uint8List> pictures;
  final bool wasSpoken;

  /// The pictures Thambi saw with this question, those of earlier questions too, oldest first. Only
  /// they can be marked.
  List<SentPicture> seen = const [];

  /// The answer as it came, tags and all.
  String _written = '';
  MarkedAnswer _read = MarkedAnswer.empty;
  AnswerState state = AnswerState.writing;

  /// The answer as the page shows it, with "(1)" where the mark of that number belongs.
  String get answer => _read.text;

  /// The answer for everywhere its photo is not: a note, the clipboard, a report, reading aloud.
  String get plainWords => _read.plain;
  List<PhotoMark> get marks => _read.marks;
  List<PhotoMark> marksOn(int picture) => [for (final mark in marks) if (mark.picture == picture) mark];

  /// How many marks of each picture have been drawn before the student's eyes. They are not drawn
  /// again when the page scrolls back to them.
  final marksDrawn = <int, int>{};
  bool hidesMarks = false;

  void _take(String piece) {
    _written += piece;
    _read = MarkedAnswer.read(_written, pictures: [for (final picture in seen) picture.size], newPictures: pictures.length, isWriting: state == AnswerState.writing);
  }

  /// Why the answer ended early, for the student.
  String? problem;

  /// The note it was saved as.
  String? noteId;
  bool isReported = false;

  String get question => words.isNotEmpty
      ? words
      : pictures.isEmpty
          ? askAboutText
          : pictures.length == 1
              ? askAboutPicture
              : askAboutPictures;
}

class AskConversation extends ChangeNotifier {
  AskConversation(this._app, {this.noteId});
  final AppController _app;

  /// With a note, the answers come from that note only.
  final String? noteId;

  final entries = <AskEntry>[];

  // What is being prepared: the words, the pictures, and a text from another app.
  final field = TextEditingController();
  List<Uint8List> pictures = const [];
  String shared = '';
  bool wasSpoken = false;

  /// Why the last question got no answer. The question is back in the field.
  String? problem;

  StreamSubscription<String>? _answering;
  String _arrived = '';
  Timer? _showing;

  /// Pieces are gathered this long, so the page is not drawn again for every word.
  static const _gather = Duration(milliseconds: 40);

  /// With no word for this long the connection is gone. The server itself waits two minutes for the AI.
  static const _silence = Duration(seconds: 125);

  /// Far more than the longest answer. Only a broken server sends more.
  static const _maxAnswer = 60000;

  bool get isAnswering => _answering != null;
  bool get hasSomethingToSend => field.text.trim().isNotEmpty || pictures.isNotEmpty || shared.isNotEmpty;

  /// What is left today, or null when nobody has said so today.
  int? get questionsLeft => _app.api?.allowance.value?.questionsOn(DateTime.now());
  bool get canSend => !isAnswering && hasSomethingToSend && _app.api != null && questionsLeft != 0;

  void setPictures(List<Uint8List> chosen) {
    pictures = chosen;
    problem = null;
    notifyListeners();
  }

  void setShared(String text) {
    shared = text;
    problem = null;
    notifyListeners();
  }

  /// Sends what was prepared. Only ever called because the student pressed send, or let go of the
  /// microphone after choosing in the settings that this sends.
  void send() {
    if (!canSend) return;
    final entry = AskEntry(words: field.text.trim(), shared: shared, pictures: pictures, wasSpoken: wasSpoken);
    if (!_ask(entry)) return;
    field.clear();
    pictures = const [];
    shared = '';
    wasSpoken = false;
    problem = null;
    if (entry.pictures.isNotEmpty) _app.settings.pictureExplained = true;
    notifyListeners();
  }

  /// The last question once more, after its answer broke off.
  void askAgain(AskEntry entry) {
    if (isAnswering || entries.isEmpty || !identical(entries.last, entry)) return;
    entries.removeLast();
    if (!_ask(AskEntry(words: entry.words, shared: entry.shared, pictures: entry.pictures, wasSpoken: entry.wasSpoken))) entries.add(entry);
    notifyListeners();
  }

  /// False when it cannot be asked at all: signed out, or the note is gone.
  bool _ask(AskEntry entry) {
    final api = _app.api, noteId = this.noteId;
    final note = noteId == null ? null : _app.store.document(noteId);
    if (api == null || (noteId != null && note == null)) return false;

    final language = AnswerLanguage.fromSaved(_app.settings.answerLanguage);
    final format = formatFor(entry.words, AnswerFormat.fromSaved(_app.settings.answerFormat));
    final before = [for (final e in entries) Exchange(question: e.question, answer: e.answer, shared: e.shared, pictures: e.pictures)];
    final turns = turnsFor(
      '${questionWith(entry.question, shared: entry.shared)}\n\n${howToAnswer(format: format, language: language)}',
      pictures: entry.pictures,
      before: before,
      picturesLeft: api.allowance.value?.uploadsOn(DateTime.now()),
    );
    // Thambi may mark the pictures that go along, and has to know how large they are for that.
    final seen = SentPicture.all(turns.expand((turn) => turn.pictures)) ?? const [], canMark = seen.isNotEmpty;
    if (canMark) turns.last = AskTurn.student('${turns.last.text}\n\n${picturesNote([for (final picture in seen) picture.size])}', pictures: turns.last.pictures);
    entry.seen = seen;
    String? stopReason;
    entries.add(entry);
    _answering = api
        .stream(
          system: note == null
              ? systemFor(canMark: canMark)
              : systemFor(note: noteFor(note.markdown, entry.question, before: before.isEmpty ? '' : before.last.question), noteTitle: note.title, canMark: canMark),
          turns: [for (final turn in turns) turn.isStudent ? Turn.student(turn.content) : Turn.thambi(turn.text)],
          maxTokens: maxTokensFor(format: format, language: language, question: '${entry.words}\n${entry.shared}', canMark: canMark),
          kind: noteId != null
              ? 'note'
              : entry.pictures.isNotEmpty
                  ? 'camera'
                  : entry.wasSpoken
                      ? 'voice'
                      : 'typed',
          onEnd: (reason) => stopReason = reason,
        )
        .timeout(_silence)
        .listen(
          (piece) => _take(entry, piece),
          onError: (Object error) => _end(entry, AnswerState.failed, _reason(error)),
          onDone: () => _end(entry, AnswerState.done, stopReason == 'max_tokens' ? 'This is as long as one answer can be. Ask Thambi to go on for the rest.' : null),
          cancelOnError: true,
        );
    return true;
  }

  void _take(AskEntry entry, String piece) {
    if (entry._written.length + _arrived.length > _maxAnswer) return;
    _arrived += piece;
    _showing ??= Timer(_gather, () {
      _showing = null;
      entry._take(_arrived);
      _arrived = '';
      notifyListeners();
    });
  }

  /// Ends the answer and keeps what was written.
  void stop() {
    if (!isAnswering) return;
    // A connection that breaks after this is of no interest to anyone.
    _answering?.cancel().ignore();
    _end(entries.last, AnswerState.stopped, null);
  }

  void _end(AskEntry entry, AnswerState state, String? why) {
    _showing?.cancel();
    _showing = null;
    _answering = null;
    entry
      ..state = state
      .._take(_arrived);
    _arrived = '';
    if (entry.answer.trim().isEmpty && entry.marks.isEmpty) {
      // Nothing came: the question goes back into the field, so no word is lost.
      entries.remove(entry);
      _giveBack(entry);
      problem = why ??
          switch (state) {
            AnswerState.stopped => null,
            AnswerState.failed => 'No connection to Thambi Cloud. Your question is still here.',
            _ => 'No answer came. Try again.',
          };
    } else {
      entry.problem = why ?? (state == AnswerState.failed ? 'The answer stopped. What was written is kept.' : null);
    }
    notifyListeners();
  }

  void _giveBack(AskEntry entry) {
    // The student may have written something new meanwhile: both are kept.
    final typed = field.text.trim();
    final words = [entry.words, typed].where((t) => t.isNotEmpty).join('\n');
    field.value = TextEditingValue(text: words, selection: TextSelection.collapsed(offset: words.length));
    if (pictures.isEmpty) pictures = entry.pictures;
    if (shared.isEmpty) shared = entry.shared;
    wasSpoken = entry.wasSpoken;
  }

  /// The marks on the photos of [entry] are shown, or not.
  void showMarks(AskEntry entry, {required bool shown}) {
    entry.hidesMarks = !shown;
    notifyListeners();
  }

  /// The student saved [entry] as a note.
  void savedAs(AskEntry entry, String noteId) {
    entry.noteId = noteId;
    notifyListeners();
  }

  void reported(AskEntry entry) {
    entry.isReported = true;
    notifyListeners();
  }

  /// "New": the questions and answers go. What is being prepared stays.
  void startOver() {
    _drop();
    entries.clear();
    problem = null;
    notifyListeners();
  }

  /// Everything goes: another student.
  void clear() {
    field.clear();
    pictures = const [];
    shared = '';
    wasSpoken = false;
    startOver();
  }

  void _drop() {
    _answering?.cancel().ignore();
    _answering = null;
    _showing?.cancel();
    _showing = null;
    _arrived = '';
  }

  @override
  void dispose() {
    _drop();
    field.dispose();
    super.dispose();
  }

  /// The server's own words, or null: no network, a connection that broke, or silence for too long.
  static String? _reason(Object error) => switch (error) {
        ApiError e => e.message,
        StreamError e => e.message,
        _ => null,
      };
}

/// How the Ask page should open, chosen on the Today page.
enum AskStart { write, camera, microphone }

/// The conversations of the student who is signed in.
class AskConversations {
  AskConversations(this._app) : _session = _app.session {
    _app.addListener(_forgetAnotherStudents);
  }
  final AppController _app;
  Session? _session;
  final _open = <String, AskConversation>{};

  /// Set by the Today page, and set back by the Ask page once it has begun.
  final start = ValueNotifier<AskStart?>(null);

  AskConversation of(String? noteId) => _open[noteId ?? ''] ??= AskConversation(_app, noteId: noteId);

  void _forgetAnotherStudents() {
    if (identical(_session, _app.session)) return;
    _session = _app.session;
    for (final conversation in _open.values) {
      conversation.clear();
    }
  }

  void dispose() {
    _app.removeListener(_forgetAnotherStudents);
    for (final conversation in _open.values) {
      conversation.dispose();
    }
    start.dispose();
  }
}

final askConversationsProvider = Provider<AskConversations>((ref) {
  final conversations = AskConversations(ref.read(appProvider));
  ref.onDispose(conversations.dispose);
  return conversations;
});
