// The rules of studying on the phone: the daily reminder, the focus timer, exam plans and the order
// of a review. The first cases of each are those of the Mac (Tests/study/main.swift).
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/fsrs.dart';
import 'package:thambi_phone/rules/reminder_plan.dart';
import 'package:thambi_phone/rules/study_plan.dart';
import 'package:thambi_phone/rules/study_queue.dart';
import 'package:thambi_phone/rules/study_timer.dart';
import 'package:thambi_phone/rules/sync_format.dart';

String _uuid(int n) => '00000000-0000-4000-8000-${n.toString().padLeft(12, '0')}';

SyncCard _card(int n, DateTime due, {String subject = 'Physics'}) => SyncCard(id: _uuid(n), front: 'Front $n', back: 'Back $n', subject: subject, created: n, due: due.millisecondsSinceEpoch);

const _planId = '7b1e2c34-5d6f-4a80-9b1c-2d3e4f506172';

void main() {
  group('the daily reminder', () {
    final now = DateTime(2026, 11, 25, 20);
    List<StudyReminder> at(List<DateTime> due, Map<String, int> tasks, {int hour = 19, int minute = 0, DateTime? when}) =>
        StudyReminderPlan.upcoming(due: due, openTasks: tasks, hour: hour, minute: minute, now: when ?? now);

    test('says how many cards and tasks wait, once a day', () {
      final reminders = at([now, DateTime(2026, 11, 27, 20)], {'2026-11-27': 2});
      expect(reminders, hasLength(6), reason: 'today\'s seven o\'clock has passed');
      expect(reminders[0].at, DateTime(2026, 11, 26, 19));
      expect(reminders[0].body, '1 card to review.');
      expect(reminders[1].body, "1 card to review and 2 tasks on today's plan.");
      expect(reminders[2].body, '2 cards to review.');
    });

    test('is quiet when nothing is due', () {
      expect(at([], {}), isEmpty);
      expect(at([DateTime(2026, 12, 25)], {}), isEmpty);
      expect(at([], {'2026-11-26': 1}).single.body, "1 task on today's plan.");
    });

    test('is never in the past', () {
      expect(at([now], {}, hour: 20).first.at.day, 26);
      expect(at([now], {}, hour: 20, minute: 1).first.at.day, 25);
    });

    test('keeps its time of day over the end of a month and a year, and when clocks change', () {
      for (final start in [DateTime(2026, 12, 29, 12), DateTime(2026, 3, 27, 12), DateTime(2026, 10, 23, 12)]) {
        final times = [for (final reminder in at([start], {}, when: start)) reminder.at];
        expect(times, hasLength(7));
        expect(times.map((time) => time.hour), everyElement(19));
        expect({for (final time in times) time.day}, hasLength(7));
      }
    });

    test('open tasks are counted over every plan', () {
      const day = PlanDay('2026-11-26', [PlanTask(PlanTaskKind.learn, 'Unit 1'), PlanTask(PlanTaskKind.papers)]);
      SyncPlan plan(String id) => SyncPlan(id: id, subject: 'Physics', examDate: '2026-12-01', units: const [], days: const [day]);
      final done = {'a|2026-11-26|learn|Unit 1'};
      expect(StudyReminderPlan.openTasks([plan('a'), plan('b')], (plan, task) => done.contains('$plan|$task')), {'2026-11-26': 3});
      expect(StudyReminderPlan.openTasks(const [], (_, _) => false), isEmpty);
    });

    test('its time is read from the settings', () {
      expect(StudyReminderPlan.time('19:05'), (hour: 19, minute: 5));
      for (final text in ['', '7:00', '24:00', '19:60', 'evening', '19:00:00']) {
        expect(StudyReminderPlan.time(text), isNull, reason: text);
      }
      expect(StudyReminderPlan.saved(hour: 7, minute: 5), '07:05');
    });
  });

  group('the focus timer', () {
    final start = DateTime(2026, 11, 25, 23, 50);

    test('its labels', () {
      expect(clockLabel(1499), '24:59');
      expect(clockLabel(3600), '1:00:00');
      expect(durationLabel(45), '45 min');
      expect(durationLabel(60), '1 h');
      expect(durationLabel(80), '1 h 20 min');
    });

    test('counts by the clock, so a phone that slept is still right', () {
      final session = FocusSession.starting(start, 25);
      expect(session.secondsLeft(start), 1500);
      expect(session.secondsLeft(start.add(const Duration(milliseconds: 1))), 1500);
      expect(session.studied(start.add(const Duration(minutes: 9, seconds: 59))), 9);
      expect(session.isOver(start.add(const Duration(minutes: 24, seconds: 59))), isFalse);
      final later = start.add(const Duration(hours: 8));
      expect(session.isOver(later), isTrue);
      expect(session.secondsLeft(later), 0);
      expect(session.studied(later), 25);
    });

    test('a clock set back is noticed, and never gives more than the session', () {
      final session = FocusSession.starting(start, 25);
      final back = start.subtract(const Duration(hours: 1));
      expect(session.isAheadOf(start), isFalse);
      expect(session.isAheadOf(back), isTrue);
      expect(session.secondsLeft(back), 1500);
      expect(session.studied(back), 0);
      expect(session.withLeft(60000, back).secondsLeft(back), 60);
    });

    test('is read back only when this app wrote it', () {
      final session = FocusSession.decode(FocusSession.starting(start, 45).encode())!;
      expect(session.minutes, 45);
      expect(session.secondsLeft(start), 2700);
      for (final text in ['', 'x', '1', '1 2 3', '-5 25', '1 0', '1 100000', '99999999999999999999 25']) {
        expect(FocusSession.decode(text), isNull, reason: text);
      }
    });
  });

  group('an exam plan', () {
    PlanDay day(String day) => PlanDay(day, const [PlanTask(PlanTaskKind.learn, 'Unit 1'), PlanTask(PlanTaskKind.papers)]);
    final plan = SyncPlan(id: _planId, subject: 'Physics', examDate: '2026-11-30', units: const ['Unit 1'], days: [day('2026-11-24'), day('2026-11-25'), day('2026-11-26')]);
    bool isDone(String task) => task == '2026-11-24|learn|Unit 1' || task == '2026-11-25|papers|';

    test('what is on today, what is left, and what comes', () {
      final today = PlanToday(plan, isDone, DateTime(2026, 11, 25, 23, 59));
      expect(today.daysLeft, 5);
      expect((today.done, today.total), (2, 6));
      expect(today.today.map((task) => task.isDone), [false, true]);
      expect(today.earlier.single.key, '2026-11-24|papers|');
      expect(today.coming.single.day, '2026-11-26');
    });

    test('a minute later it is the next day', () {
      final next = PlanToday(plan, isDone, DateTime(2026, 11, 26));
      expect(next.today, hasLength(2));
      expect(next.earlier, hasLength(2));
      expect(next.coming, isEmpty);
    });

    test('400 days', () {
      final days = [for (var i = 0; i < SyncPlan.daysKept; i++) day(DateTime.utc(2026, 1, 1 + i).toIso8601String().substring(0, 10))];
      final long = SyncPlan.decode(_planId, SyncPlan(id: _planId, subject: 'Physics', examDate: '2027-02-05', units: const ['Unit 1'], days: days).encode())!;
      final today = PlanToday(long, (_) => false, DateTime(2026, 11, 25));
      expect((today.total, today.today.length), (800, 2));
      expect(today.earlier.length + 2 + today.coming.length * 2, 800);
    });

    test('today\'s tasks come from exams still ahead, the nearest first', () {
      SyncPlan other(String subject, String exam) => SyncPlan(id: _planId, subject: subject, examDate: exam, units: const [], days: [day('2026-11-25')]);
      final tasks = tasksToday([other('Late', '2026-12-20'), other('Over', '2026-11-24'), other('Soon', '2026-11-25')], (_, _) => false, DateTime(2026, 11, 25));
      expect(tasks.map((task) => task.plan.subject), ['Soon', 'Soon', 'Late', 'Late']);
    });

    test('words', () {
      expect([examIn(12), examIn(1), examIn(0), examIn(-1)], ['12 days to the exam', 'The exam is tomorrow', 'The exam is today', 'The exam has passed']);
      expect(askedText(const PlanQuestion(text: 'Q', asked: 4, years: ['2022', '2023'], marks: 10)), 'asked 4 times, 10 marks, 2022, 2023');
      expect(askedText(const PlanQuestion(text: 'Q', asked: 1)), 'asked once');
    });
  });

  group('cards that are due', () {
    final now = DateTime(2026, 11, 25, 20);
    final cards = [
      _card(1, now.subtract(const Duration(hours: 1))),
      _card(2, now.subtract(const Duration(days: 3)), subject: 'Chemistry'),
      _card(3, now),
      _card(4, now.add(const Duration(minutes: 8))),
      _card(5, now.add(const Duration(days: 2)), subject: ''),
    ];

    test('the one that waited longest comes first', () {
      expect(dueCards(cards, now).map((card) => card.created), [2, 1, 3]);
      expect(dueCards(cards, now, subject: 'Physics').map((card) => card.created), [1, 3]);
      expect(dueCards(cards, now, subject: ''), isEmpty);
    });

    test('subjects, and when the next ones come', () {
      final subjects = cardsBySubject(cards, now);
      expect(subjects.map((s) => (s.subject, s.due, s.total)), [('Physics', 2, 3), ('Chemistry', 1, 1), ('', 0, 1)]);
      expect(nextDue(cards, now)!.cards, 1);
      expect(dueText(nextDue(cards, now)!.at, now), 'in 8 minutes');
      expect(nextDue([cards[0]], now), isNull);
      expect(nextDue(const [], now), isNull);
    });

    test('when, in words', () {
      expect(dueText(now.add(const Duration(seconds: 20)), now), 'in a minute');
      expect(dueText(DateTime(2026, 11, 25, 22, 5), now), 'today at 22:05');
      expect(dueText(DateTime(2026, 11, 26, 0, 1), now), 'tomorrow');
      expect(dueText(DateTime(2026, 11, 30, 23), now), 'in 5 days');
    });
  });

  group('one sitting', () {
    late DateTime now;
    late Map<String, SyncCard> cards;
    late ReviewQueue queue;
    SyncCard? find(String id) => cards[id];
    void rate(StudyRating rating) {
      final id = queue.current!;
      cards[id] = Fsrs.review(cards[id]!, rating, now);
      queue
        ..rated(rating)
        ..settle(find, now);
    }

    setUp(() {
      now = DateTime(2026, 11, 25, 20);
      cards = {for (var i = 1; i <= 3; i++) _uuid(i): _card(i, now.subtract(Duration(hours: 10 - i)))};
      queue = ReviewQueue(dueCards(cards.values, now), now)..settle(find, now);
    });

    test('goes through all of them and says where it is', () {
      expect((queue.position, queue.total), (1, 3));
      rate(StudyRating.good);
      expect((queue.position, queue.total), (2, 3));
      rate(StudyRating.good);
      rate(StudyRating.easy);
      expect(queue.current, isNull);
      expect(queue.waiting, 0);
    });

    test('a card rated Again comes back at the end once it is due', () {
      rate(StudyRating.again);
      rate(StudyRating.good);
      now = now.add(const Duration(minutes: 11));
      rate(StudyRating.good);
      expect(queue.current, _uuid(1));
      expect((queue.position, queue.total), (4, 4));
      rate(StudyRating.good);
      expect(queue.current, isNull);
    });

    test('before ten minutes are over it waits for the next sitting', () {
      rate(StudyRating.good);
      rate(StudyRating.good);
      rate(StudyRating.again);
      expect(queue.current, isNull);
      expect(queue.waiting, 1);
      queue.settle(find, now.add(const Duration(minutes: 10)));
      expect(queue.current, _uuid(3));
    });

    test('undo goes back one card, also from the end and after it came back', () {
      final before = cards[_uuid(1)]!;
      rate(StudyRating.again);
      cards[_uuid(1)] = before;
      queue
        ..undo()
        ..settle(find, now);
      expect((queue.current, queue.position, queue.total, queue.waiting), (_uuid(1), 1, 3, 0));

      rate(StudyRating.good);
      rate(StudyRating.good);
      final last = cards[_uuid(3)]!;
      rate(StudyRating.again);
      now = now.add(const Duration(minutes: 10));
      queue.settle(find, now);
      expect(queue.total, 4);
      cards[_uuid(3)] = last;
      queue
        ..undo()
        ..settle(find, now);
      expect((queue.current, queue.position, queue.total), (_uuid(3), 3, 3));
    });

    test('a card deleted or reviewed on the computer meanwhile is left out', () {
      cards.remove(_uuid(1));
      cards[_uuid(2)] = _card(2, now.add(const Duration(days: 4)));
      queue.settle(find, now);
      expect((queue.current, queue.total), (_uuid(3), 1));
      queue
        ..leaveOut()
        ..settle(find, now);
      expect(queue.current, isNull);
    });

    test('all cards gone in the middle ends it', () {
      rate(StudyRating.again);
      cards.clear();
      queue.settle(find, now);
      expect((queue.current, queue.waiting), (null, 0));
    });

    test('a clock set back does not end it', () {
      now = now.subtract(const Duration(hours: 12));
      queue.settle(find, now);
      expect((queue.current, queue.total), (_uuid(1), 3));
      rate(StudyRating.good);
      expect(queue.current, _uuid(2));
    });
  });
}
