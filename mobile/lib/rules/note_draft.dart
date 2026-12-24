// Writing a note on the phone: its title and text apart in the editor and together in the store,
// the draft that survives Android closing the app, and what "Done" does when the same note was
// changed on another device meanwhile. Pure Dart, unit-tested.
import 'dart:convert';

import 'package:crypto/crypto.dart';

import 'markdown_blocks.dart';

/// Room for a long lecture, and still under what one synced note may have (256 KB).
const maxNoteBytes = 200 * 1024;
const fromMyPhone = '(from my phone)';

final _firstHeading = RegExp(r'^#[ \t]+(.*)$');
final _emptyStart = RegExp(r'^(?:[ \t]*\r?\n)+');

/// A note that starts with a heading has that as its title. Any other note is all text, with an
/// empty title, so that opening and saving it does not change how it begins.
(String title, String text) splitNote(String markdown) {
  final note = markdown.replaceFirst(_emptyStart, '');
  final end = note.indexOf('\n');
  final heading = _firstHeading.firstMatch((end < 0 ? note : note.substring(0, end)).trimRight());
  if (heading == null) return ('', markdown);
  return (heading[1]!.trim(), end < 0 ? '' : note.substring(end + 1).replaceFirst(_emptyStart, ''));
}

/// Title and text as one Markdown note. Empty when there is nothing in either.
String joinNote(String title, String text) {
  final name = _oneLine(title), body = text.replaceFirst(_emptyStart, '').trimRight();
  if (name.isEmpty) return body;
  return body.isEmpty ? '# $name' : '# $name\n\n$body';
}

String _oneLine(String title) => title.replaceAll(RegExp(r'\s+'), ' ').trim();

/// A short mark of what a note said when the editor opened it.
String markOf(String markdown) => sha256.convert(utf8.encode(markdown)).toString().substring(0, 16);

/// What is being written, as it is kept every few seconds.
class NoteDraft {
  const NoteDraft({required this.id, required this.title, required this.text, this.openedAs});

  /// The note's own id. A new note gets it when the editor opens.
  final String id;
  final String title;
  final String text;

  /// [markOf] the note as it was opened. Null for a new note.
  final String? openedAs;

  bool get isNew => openedAs == null;

  /// Where the store keeps the draft of a new note, and of a change to the note [id].
  static const newKey = 'draft.new';
  static String keyFor(String? id) => id == null ? newKey : 'draft.$id';

  String toJson() => jsonEncode({'id': id, 'title': title, 'text': text, 'openedAs': ?openedAs});

  static final _id = RegExp(r'^[A-Za-z0-9_-]{1,64}$');

  static NoteDraft? fromJson(String? json) {
    if (json == null) return null;
    try {
      final draft = jsonDecode(json);
      if (draft is! Map) return null;
      final id = draft['id'], title = draft['title'], text = draft['text'], openedAs = draft['openedAs'];
      if (id is! String || !_id.hasMatch(id) || title is! String || text is! String) return null;
      return NoteDraft(id: id, title: title, text: text, openedAs: openedAs is String ? openedAs : null);
    } catch (_) {
      return null;
    }
  }
}

enum DoneKind {
  /// Nothing was written: nothing is saved.
  empty,

  /// The note already says this.
  same,

  /// Saved under its own id.
  saved,

  /// Another device changed the note meanwhile: both are kept.
  beside,
}

/// What "Done" does. [markdown] is what to save, for [DoneKind.saved] and [DoneKind.beside].
class DonePlan {
  const DonePlan(this.kind, [this.markdown = '']);
  final DoneKind kind;
  final String markdown;
}

/// [current] is the note as it is in the store now, or null when it is not there. A note deleted
/// elsewhere while it was being written comes back: words are never thrown away.
DonePlan planDone(NoteDraft draft, String? current) {
  final markdown = joinNote(draft.title, draft.text);
  if (markdown.isEmpty) return const DonePlan(DoneKind.empty);
  if (current == null) return DonePlan(DoneKind.saved, markdown);
  // Opening a note and pressing Done must not save it only because its empty lines differ.
  final (title, text) = splitNote(current);
  if (joinNote(title, text) == markdown) return const DonePlan(DoneKind.same);
  if (markOf(current) == draft.openedAs) return DonePlan(DoneKind.saved, markdown);
  return DonePlan(DoneKind.beside, _named(draft, markdown));
}

String _named(NoteDraft draft, String markdown) {
  final title = _oneLine(draft.title).isEmpty ? titleOf(markdown, fallback: 'Note') : _oneLine(draft.title);
  return joinNote(title.endsWith(fromMyPhone) ? title : '$title $fromMyPhone', draft.text);
}

/// Said near and over the limit, otherwise null.
String? sizeNote(int bytes, {int limit = maxNoteBytes}) {
  if (bytes > limit) return 'This note is ${_kilobytes(bytes - limit)} KB too long. Move a part of it into another note.';
  if (bytes > limit * 0.9) return '${_kilobytes(bytes)} of ${_kilobytes(limit)} KB used';
  return null;
}

int _kilobytes(int bytes) => (bytes / 1024).ceil();

/// The size of a note as it is saved.
int noteBytes(String title, String text) {
  // One character takes at most three bytes, or two characters four: most notes need no counting.
  final most = (title.length + text.length + 4) * 3;
  return most < maxNoteBytes * 0.9 ? most : utf8.encode(joinNote(title, text)).length;
}
