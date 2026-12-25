// Which flashcards are due, by subject, and the order of one sitting. Pure Dart, unit-tested.
import 'dart:math';

import 'fsrs.dart';
import 'sync_format.dart';

/// The cards due at [now], the one that waited longest first. With [subject] only that one's; empty
/// means the cards without a subject.
List<SyncCard> dueCards(Iterable<SyncCard> cards, DateTime now, {String? subject}) {
  final time = now.millisecondsSinceEpoch;
  return cards.where((card) => card.due <= time && (subject == null || card.subject == subject)).toList()
    // Many cards are due at the same moment (all of one quiz): then the order they were made in.
    ..sort((a, b) => a.due != b.due ? a.due.compareTo(b.due) : (a.created != b.created ? a.created.compareTo(b.created) : a.id.compareTo(b.id)));
}

class SubjectCards {
  const SubjectCards(this.subject, {required this.due, required this.total});

  /// Empty for cards without one.
  final String subject;
  final int due;
  final int total;
}

/// Every subject with cards: those with the most cards due first, then by name.
List<SubjectCards> cardsBySubject(Iterable<SyncCard> cards, DateTime now) {
  final time = now.millisecondsSinceEpoch;
  final due = <String, int>{}, total = <String, int>{};
  for (final card in cards) {
    total[card.subject] = (total[card.subject] ?? 0) + 1;
    if (card.due <= time) due[card.subject] = (due[card.subject] ?? 0) + 1;
  }
  return [for (final entry in total.entries) SubjectCards(entry.key, due: due[entry.key] ?? 0, total: entry.value)]
    ..sort((a, b) => a.due != b.due ? b.due.compareTo(a.due) : a.subject.toLowerCase().compareTo(b.subject.toLowerCase()));
}

/// The moment the next card is due after [now], and how many are due by the end of that day.
/// Null when no card comes later.
({DateTime at, int cards})? nextDue(Iterable<SyncCard> cards, DateTime now) {
  final time = now.millisecondsSinceEpoch;
  int? first;
  for (final card in cards) {
    if (card.due > time && (first == null || card.due < first)) first = card.due;
  }
  if (first == null) return null;
  final at = DateTime.fromMillisecondsSinceEpoch(first);
  final end = DateTime(at.year, at.month, at.day + 1).millisecondsSinceEpoch;
  return (at: at, cards: cards.where((card) => card.due > time && card.due < end).length);
}

/// "in 8 minutes", "today at 16:40", "tomorrow", "in 5 days"
String dueText(DateTime at, DateTime now) {
  final minutes = (at.difference(now).inSeconds / 60).ceil();
  if (minutes <= 1) return 'in a minute';
  if (minutes < 60) return 'in $minutes minutes';
  final days = DateTime.utc(at.year, at.month, at.day).difference(DateTime.utc(now.year, now.month, now.day)).inDays;
  if (days <= 0) return 'today at ${at.hour.toString().padLeft(2, '0')}:${at.minute.toString().padLeft(2, '0')}';
  return days == 1 ? 'tomorrow' : 'in $days days';
}

/// One sitting. Which cards it has is fixed when it opens. A card rated "Again" comes back at the end
/// when it is due again by then (ten minutes later); otherwise it is due the next time.
class ReviewQueue {
  ReviewQueue(Iterable<SyncCard> due, DateTime openedAt)
      : _order = [for (final card in due) card.id],
        _openedAt = openedAt.millisecondsSinceEpoch;

  final List<String> _order;
  final int _openedAt;
  final _again = <String>[];
  int _at = 0;

  /// The card to show now. Null at the end.
  String? get current => _at < _order.length ? _order[_at] : null;

  /// "3 of 12"
  int get position => min(_at + 1, _order.length);
  int get total => _order.length;

  /// Cards rated "Again" that are not due yet.
  int get waiting => _again.length;

  /// Finds the next card that can be shown. A card deleted meanwhile, or reviewed on the computer,
  /// is left out. Call this before [current], and again whenever the cards may have changed.
  void settle(SyncCard? Function(String id) find, DateTime now) {
    // With the clock set back nothing would be due any more, in the middle of the sitting.
    final time = max(now.millisecondsSinceEpoch, _openedAt);
    bool isDue(String id) {
      final card = find(id);
      return card != null && card.due <= time;
    }

    while (_at < _order.length && !isDue(_order[_at])) {
      _order.removeAt(_at);
    }
    _again.removeWhere((id) => find(id) == null);
    if (_at < _order.length) return;
    final back = _again.where(isDue).toList();
    _again.removeWhere(back.contains);
    _order.addAll(back);
  }

  /// The current card was rated.
  void rated(StudyRating rating) {
    if (rating == StudyRating.again) _again.add(_order[_at]);
    _at++;
  }

  /// The last rating was taken back: its card is the current one again.
  void undo() {
    if (_at == 0) return;
    _at--;
    final id = _order[_at];
    _again.remove(id);
    // It may already have come back at the end.
    final later = _order.lastIndexOf(id);
    if (later > _at) _order.removeAt(later);
  }

  /// The current card was deleted.
  void leaveOut() {
    if (_at < _order.length) _order.removeAt(_at);
  }
}
