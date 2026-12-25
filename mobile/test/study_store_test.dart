// Studying in the phone's own copy: ratings and undoing them, ticks, study days, cards from a quiz,
// the focus session, and staying quick with many cards.
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/study_focus.dart';
import 'package:thambi_phone/core/study_store.dart';
import 'package:thambi_phone/features/welcome/sample.dart';
import 'package:thambi_phone/rules/ask_sample.dart';
import 'package:thambi_phone/rules/fsrs.dart';
import 'package:thambi_phone/rules/study_timer.dart';
import 'package:thambi_phone/rules/sync_format.dart';

import 'support/study_phone.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  late LocalStore store;
  late DateTime clock;
  late StudyStore study;

  setUp(() {
    store = LocalStore.inMemory();
    clock = DateTime(2026, 11, 25, 20);
    study = StudyStore(store, now: () => clock);
  });

  /// Everything was sent, as after a sync.
  void sent() => store.markPushed(store.dirtyItems(limit: 5000, maxBytes: 100000000));
  int timeOf(String kind) => SyncTime.milliseconds(store.dirtyItems().singleWhere((item) => item.kind == kind).updatedAt)!;

  group('a rating', () {
    test('is saved at once: the card, and one more review of this phone today', () {
      addCard(store, 1);
      sent();
      study.rate(cardId(1), StudyRating.good);
      expect(store.dirtyItems().map((item) => item.kind), unorderedEquals(['card', 'day']));
      expect(study.card(cardId(1))!.reviews, 1);
      expect(study.card(cardId(1))!.due, greaterThan(clock.millisecondsSinceEpoch));
      expect(study.totals().reviewsToday, 1);
      final day = store.dirtyItems().singleWhere((item) => item.kind == 'day');
      expect(day.id, startsWith('d-20261125-'));
    });

    test('taken back: card and day are as before, with a newer time so other devices follow', () {
      final card = addCard(store, 1);
      final rated = study.rate(cardId(1), StudyRating.again)!;
      final cardTime = timeOf('card'), dayTime = timeOf('day');
      expect(study.takeBack(rated), isTrue);
      expect(study.card(cardId(1))!.encode(), card.encode());
      expect(study.totals().reviewsToday, 0);
      expect(timeOf('card'), greaterThan(cardTime));
      expect(timeOf('day'), greaterThan(dayTime));
      expect(study.takeBack(rated), isFalse, reason: 'once is enough');
      expect(study.totals().reviewsToday, 0);
    });

    test('is not taken back over a review on the computer, or for a card that is gone', () {
      addCard(store, 1);
      final rated = study.rate(cardId(1), StudyRating.good)!;
      final later = Fsrs.review(rated.after, StudyRating.good, clock.add(const Duration(days: 4)));
      store.applyRemote([SyncItem(kind: 'card', id: cardId(1), updatedAt: '2099-01-01T00:00:00.000Z', body: later.encode())]);
      expect(study.takeBack(rated), isFalse);
      expect(study.card(cardId(1))!.reviews, 2);
      study.deleteCard(cardId(1));
      expect(study.takeBack(rated), isFalse);
      expect(study.card(cardId(1)), isNull);
      expect(study.rate(cardId(1), StudyRating.good), isNull);
    });

    test('at midnight counts for the day it was given, and is taken off that day', () {
      addCard(store, 1);
      clock = DateTime(2026, 11, 25, 23, 59);
      final rated = study.rate(cardId(1), StudyRating.good)!;
      clock = DateTime(2026, 11, 26, 0, 1);
      expect(study.totals().reviewsToday, 0);
      expect(study.totals().streak, 1, reason: 'yesterday still counts');
      study.takeBack(rated);
      expect(study.totals(DateTime(2026, 11, 25, 23, 59)).reviewsToday, 0);
      expect(study.totals().streak, 0);
    });

    test('works with the clock set back', () {
      addCard(store, 1);
      study.rate(cardId(1), StudyRating.good);
      final before = timeOf('card');
      clock = clock.subtract(const Duration(days: 2));
      expect(study.rate(cardId(1), StudyRating.good)!.after.reviews, 2);
      expect(timeOf('card'), greaterThan(before));
    });
  });

  group('days', () {
    test('of all devices add up, and this phone writes only its own row', () {
      const mac = SyncDay(day: '2026-11-25', device: 'maccccc1', reviews: 4, minutes: 25);
      store.put('day', mac.id, mac.encode());
      store.put('day', 'd-20261124-maccccc1', const SyncDay(day: '2026-11-24', device: 'maccccc1', reviews: 1).encode());
      study.countReview();
      study.countReview();
      expect((study.totals().reviewsToday, study.totals().minutesToday, study.totals().streak), (6, 25, 2));
      expect(store.bodies('day'), hasLength(3));
      expect(StudyStore(store, now: () => clock).totals().reviewsToday, 6, reason: 'the same phone after a restart');
    });

    test('text that does not fit is left out, never an error', () {
      addCard(store, 1);
      store.put('card', cardId(2), 'not json');
      store.put('card', cardId(3), '{"v":1,"front":"","back":"x"}');
      store.put('day', 'd-x', '{"v":1}');
      store.put('tick', 't-x', '[]');
      store.put('plan', planId, '{"v":2}');
      expect(study.cards, hasLength(1));
      expect(study.plans, isEmpty);
      expect(study.isDone(planId, 'x'), isFalse);
      expect(study.totals().streak, 0);
    });
  });

  group('ticks', () {
    const task = '2026-11-25|learn|Unit 1';

    test('a task counts as study the first time only', () {
      study.setDone(planId, task, done: true);
      expect(study.isDone(planId, task), isTrue);
      expect(study.totals().reviewsToday, 1);
      sent();
      study.setDone(planId, task, done: true);
      expect(store.dirtyItems(), isEmpty, reason: 'ticking it twice changes nothing');
      study.setDone(planId, task, done: false);
      expect(study.isDone(planId, task), isFalse);
      study.setDone(planId, task, done: true);
      expect(study.totals().reviewsToday, 1);
      expect(store.bodies('tick'), hasLength(1));
    });

    test('taking back a tick that never was writes nothing, and neither does a task that is none', () {
      study.setDone(planId, task, done: false);
      study.setDone(planId, 'something', done: true);
      expect(store.bodies('tick'), isEmpty);
      expect(study.totals().reviewsToday, 0);
    });

    test('a tick from the computer shows', () {
      const tick = SyncTick(plan: planId, task: task, done: true);
      store.applyRemote([SyncItem(kind: 'tick', id: tick.id, updatedAt: '2026-11-25T10:00:00.000Z', body: tick.encode())]);
      expect(study.isDone(planId, task), isTrue);
    });
  });

  group('cards from a quiz', () {
    bool add(String front, {String subject = 'Physics', bool fromSample = false}) =>
        study.addCard(front: front, back: 'Because.', subject: subject, source: 'My notes', origin: CardOrigin.quiz, fromSample: fromSample);

    test('are due at once, and the same one is never added twice', () {
      expect(add('Why does it fall?'), isTrue);
      expect(add('  why does it FALL? '), isFalse);
      expect(add('Why does it fall?', subject: 'Chemistry'), isTrue);
      expect(add('   '), isFalse);
      expect(add('x' * 2001), isFalse);
      final card = study.cards.firstWhere((card) => card.subject == 'Physics');
      expect((card.origin, card.source, card.due, card.state), (CardOrigin.quiz, 'My notes', clock.millisecondsSinceEpoch, CardState.fresh));
    });

    test('from the sample note stay on this phone, through reviews, and go with the sample', () {
      addSample(store);
      add('What is a process?', fromSample: true);
      final id = study.cards.single.id;
      expect(isSample(id), isTrue);
      final rated = study.rate(id, StudyRating.good)!;
      study.takeBack(rated);
      expect(store.dirtyItems().map((item) => item.kind), ['day'], reason: 'the card itself is never sent, only that there was a review');
      store.forgetSyncedElsewhere();
      expect(study.cards, hasLength(1), reason: 'it was never in the synced data');
      removeSample(store);
      expect(study.cards, isEmpty);
      expect(store.dirtyItems().where((item) => item.kind == 'card'), isEmpty, reason: 'nobody else knows of it');
    });
  });

  group('two thousand cards', () {
    setUp(() {
      store.together(() {
        for (var i = 1; i <= 2000; i++) {
          addCard(store, i);
        }
      });
    });

    test('are read once, and after a rating only the changed one is read again', () {
      final first = study.cards;
      expect(first, hasLength(2000));
      expect(identical(study.cards, first), isTrue);
      final others = {for (final card in first) card.id: card};
      study.rate(cardId(7), StudyRating.easy);
      expect(study.cards, hasLength(2000));
      expect(study.cards.where((card) => !identical(card, others[card.id])).map((card) => card.id), [cardId(7)]);
    });

    test('a page hears of many changes once', () {
      var heard = 0;
      store.addListener(() => heard++);
      study.rate(cardId(1), StudyRating.good);
      expect(heard, 1);
    });
  });

  test('a change that fails in the middle leaves nothing behind, also not in what was read', () {
    expect(
      () => store.together(() {
        addCard(store, 1);
        expect(study.cards, hasLength(1));
        throw StateError('Android ended the app');
      }),
      throwsStateError,
    );
    expect(study.cards, isEmpty);
    addCard(store, 2);
    expect(study.cards.single.id, cardId(2));
  });

  test('what was deleted on another device is gone at once, and signing out forgets everything', () {
    addCard(store, 1);
    addPlan(store);
    study.countReview();
    sent();
    expect((study.cards.length, study.plans.length, study.totals().streak), (1, 1, 1));
    store.forgetSyncedElsewhere();
    expect((study.cards.length, study.plans.length, study.totals().streak), (0, 0, 0));
    addCard(store, 2);
    study.setFocus(FocusSession.starting(clock, 25));
    store.wipe();
    expect(study.cards, isEmpty);
    expect(study.focus, isNull);
  });

  group('a focus session', () {
    late FakeNotices notices;
    late StudyFocus focus;
    setUp(() {
      notices = FakeNotices();
      focus = StudyFocus(study, notices);
    });

    test('that ended while Thambi was closed is counted once, on the day it ended', () async {
      clock = DateTime(2026, 11, 25, 23, 50);
      focus.start(25);
      await pumpEventQueue();
      expect(notices.planned[focusNotice]!.at, DateTime(2026, 11, 26, 0, 15));
      expect(notices.planned[focusNotice]!.location, '/focus');

      clock = DateTime(2026, 11, 28, 9);
      final next = StudyFocus(StudyStore(store, now: () => clock), notices);
      expect(next.check(), isTrue);
      expect(next.finished, 25);
      expect(next.check(), isFalse);
      expect(StudyFocus(study, notices).check(), isFalse);
      expect(study.totals(DateTime(2026, 11, 26)).minutesToday, 25);
      expect(study.totals(DateTime(2026, 11, 25)).minutesToday, 0);
    });

    test('stopped early counts whole minutes and takes its notification back', () async {
      focus.start(45);
      clock = clock.add(const Duration(minutes: 12, seconds: 50));
      expect(focus.stop(), 12);
      await pumpEventQueue();
      expect(notices.planned, isEmpty);
      expect(study.totals().minutesToday, 12);
      expect(focus.session, isNull);
      expect(focus.stop(), 0);

      focus.start(15);
      clock = clock.add(const Duration(seconds: 30));
      expect(focus.stop(), 0);
      expect(study.totals().minutesToday, 12);
    });

    test('a clock set back while it runs does not make it longer', () {
      focus.start(25);
      clock = clock.add(const Duration(minutes: 10));
      focus.check();
      clock = clock.subtract(const Duration(hours: 3));
      focus.check();
      expect(focus.secondsLeft(), 15 * 60);
      clock = clock.add(const Duration(minutes: 15));
      expect(focus.check(), isTrue);
      expect(study.totals().minutesToday, 25);
    });

    test('a clock set back while Thambi was closed starts it again, and it still ends', () {
      focus.start(25);
      clock = clock.subtract(const Duration(days: 400));
      final next = StudyFocus(study, notices)..check();
      expect(next.secondsLeft(), 25 * 60);
      clock = clock.add(const Duration(minutes: 25));
      expect(next.check(), isTrue);
    });

    test('without permission there is no notification, and forgetting it counts nothing', () async {
      notices.allowed = false;
      focus.start(25);
      await pumpEventQueue();
      expect(notices.planned, isEmpty);
      clock = clock.add(const Duration(minutes: 20));
      focus.forget();
      expect(focus.session, isNull);
      expect(study.totals().minutesToday, 0);
    });
  });
}
