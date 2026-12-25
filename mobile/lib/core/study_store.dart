// Studying, in the phone's own copy: flashcards and their schedule, plans and ticked tasks, study
// days, and the running focus session. Everything is saved at once and works without a connection.
// What was read is kept until something changes, so a page can ask on every frame.
import 'package:uuid/uuid.dart';

import '../rules/ask_sample.dart';
import '../rules/exam.dart' show dateKey;
import '../rules/fsrs.dart';
import '../rules/study_timer.dart';
import '../rules/sync_format.dart';
import 'local_store.dart';

/// One rating, with what is needed to take it back.
class RatedCard {
  const RatedCard(this.before, this.after, this.day);
  final SyncCard before;
  final SyncCard after;

  /// The day it was counted on. After midnight it is still taken off that day.
  final String day;
}

class _Kept {
  const _Kept(this.changes, this.byId, this.items);
  final int changes;

  /// The text each item was read from. A text that did not change is not read again: after one rating
  /// that is one card and not two thousand.
  final Map<String, (String, Object?)> byId;
  final List<Object> items;
}

class StudyStore {
  StudyStore(this._store, {this.now = DateTime.now});
  final LocalStore _store;

  /// Only tests give another clock.
  final DateTime Function() now;

  final _kept = <String, _Kept>{};

  /// Everything of one kind that can be read. What does not fit is left out, never an error.
  List<T> _all<T extends Object>(SyncKind kind, T? Function(String id, String body) decode, [int Function(T a, T b)? order]) {
    final changes = _store.changes, before = _kept[kind.code];
    if (before != null && before.changes == changes) return before.items as List<T>;
    final byId = <String, (String, Object?)>{};
    final items = <T>[];
    for (final (id, body) in _store.bodies(kind.code)) {
      final known = before?.byId[id];
      final entry = known != null && known.$1 == body ? known : (body, decode(id, body));
      byId[id] = entry;
      final item = entry.$2;
      if (item is T) items.add(item);
    }
    if (order != null) items.sort(order);
    final fixed = List<T>.unmodifiable(items);
    _kept[kind.code] = _Kept(changes, byId, fixed);
    return fixed;
  }

  // ---- flashcards

  List<SyncCard> get cards => _all(SyncKind.card, SyncCard.decode);

  SyncCard? card(String id) {
    // Reads the cards again when something changed.
    if (cards.isEmpty) return null;
    final card = _kept[SyncKind.card.code]?.byId[id]?.$2;
    return card is SyncCard ? card : null;
  }

  /// Saves one answer at once: the card at its next place in the schedule, and one more review today.
  /// Null when the card is gone.
  RatedCard? rate(String id, StudyRating rating) {
    final before = card(id);
    if (before == null) return null;
    final at = now();
    final rated = RatedCard(before, Fsrs.review(before, rating, at), dateKey(at));
    _store.together(() {
      _store.put(SyncKind.card.code, id, rated.after.encode());
      _count(rated.day, reviews: 1);
    });
    return rated;
  }

  /// Puts the card and the day back. The card gets a newer time than the rating had, so the other
  /// devices follow. False when the card was deleted or reviewed somewhere else meanwhile.
  bool takeBack(RatedCard rated) {
    final card = this.card(rated.before.id);
    if (card == null || card.reviews != rated.after.reviews || card.lastReview != rated.after.lastReview) return false;
    _store.together(() {
      _store.put(SyncKind.card.code, card.id, rated.before.encode());
      _count(rated.day, reviews: -1);
    });
    return true;
  }

  void deleteCard(String id) => _store.remove(SyncKind.card.code, id);

  /// Adds a card, due at once. False when the student already has one with the same question in the
  /// same subject, or when the text does not fit. A card [fromSample] stays on this phone.
  bool addCard({required String front, required String back, required String subject, String? source, required CardOrigin origin, bool fromSample = false}) {
    final question = front.trim(), key = question.toLowerCase(), at = now().millisecondsSinceEpoch, id = const Uuid().v4().toLowerCase();
    if (cards.any((card) => card.subject == subject && card.front.toLowerCase() == key)) return false;
    final card = SyncCard(id: fromSample ? sampleCardId(id) : id, front: question, back: back.trim(), subject: subject, source: source, origin: origin, created: at, due: at);
    if (!card.fits) return false;
    _store.put(SyncKind.card.code, card.id, card.encode());
    return true;
  }

  // ---- plans

  /// The nearest exam first.
  List<SyncPlan> get plans => _all(SyncKind.plan, SyncPlan.decode, (a, b) => a.examDate != b.examDate ? a.examDate.compareTo(b.examDate) : a.subject.compareTo(b.subject));

  int? _doneChanges;
  Set<String> _done = const {};

  /// Whether [task] ([PlanTask.on]) of the plan with the id [plan] is ticked.
  bool isDone(String plan, String task) {
    final ticks = _all(SyncKind.tick, SyncTick.decode), changes = _kept[SyncKind.tick.code]?.changes;
    if (changes != _doneChanges) {
      _done = {for (final tick in ticks) if (tick.done) '${tick.plan}|${tick.task}'};
      _doneChanges = changes;
    }
    return _done.contains('$plan|$task');
  }

  /// Ticks a task, or takes the tick back. A task ticked for the first time also counts as one review
  /// today, as on the computer; ticking the same one again and again does not.
  void setDone(String plan, String task, {required bool done}) {
    final tick = SyncTick(plan: plan, task: task, done: done);
    if (!SyncTick.isTask(task) || isDone(plan, task) == done) return;
    final isFirst = !_all(SyncKind.tick, SyncTick.decode).any((other) => other.id == tick.id);
    _store.together(() {
      _store.put(SyncKind.tick.code, tick.id, tick.encode());
      if (done && isFirst) _count(dateKey(now()), reviews: 1);
    });
  }

  // ---- study days

  /// All devices together.
  DayTotals totals([DateTime? at]) => SyncDay.totals(_all(SyncKind.day, SyncDay.decode), dateKey(at ?? now()));

  /// One answer of a quiz the student marked.
  void countReview() => _store.together(() => _count(dateKey(now()), reviews: 1));

  static const _deviceKey = 'study.device';

  /// 8 letters made once on this phone. They name nothing, and signing out forgets them.
  String get _device {
    final saved = _store.meta(_deviceKey) ?? '';
    if (SyncId.isDevice(saved)) return saved;
    final device = SyncId.newDevice();
    _store.setMeta(_deviceKey, device);
    return device;
  }

  /// This phone only ever writes its own row of a day.
  void _count(String day, {int reviews = 0, int minutes = 0}) {
    final device = _device, id = SyncId.day(day, device);
    var row = SyncDay(day: day, device: device);
    for (final known in _all(SyncKind.day, SyncDay.decode)) {
      if (known.id == id) row = known;
    }
    _store.put(SyncKind.day.code, id, row.adding(reviews: reviews, minutes: minutes).encode());
  }

  // ---- the focus session

  static const _focusKey = 'study.focus';

  FocusSession? get focus => switch (_store.meta(_focusKey)) { final text? => FocusSession.decode(text), null => null };

  void setFocus(FocusSession session) => _store.together(() => _store.setMeta(_focusKey, session.encode()));

  /// Ends the session and counts its [minutes] on [day], both or neither: Android may end the app at
  /// any moment, and a session must not count twice.
  void endFocus({int minutes = 0, required String day}) => _store.together(() {
        _store.removeMeta(_focusKey);
        if (minutes > 0) _count(day, minutes: minutes);
      });
}
