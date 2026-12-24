// The app lock's rule with times: what locks Thambi, and what must not.
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/lock_rule.dart';

void main() {
  final noon = DateTime(2027, 3, 1, 12);
  DateTime after(int seconds) => noon.add(Duration(seconds: seconds));

  /// A rule with the lock on, already unlocked once.
  LockRule open() => LockRule(on: true)..takeAsk()..answered(yes: true);

  test('with the lock off nothing ever locks', () {
    final rule = LockRule(on: false);
    expect(rule.locked, isFalse);
    expect(rule.takeAsk(), isFalse);
    rule
      ..left(noon)
      ..back(after(3600));
    expect(rule.locked, isFalse);
  });

  test('a cold start with the lock on is locked and asks once', () {
    final rule = LockRule(on: true);
    expect(rule.locked, isTrue);
    expect(rule.takeAsk(), isTrue);
    expect(rule.takeAsk(), isFalse, reason: 'asking again and again would leave no way to the button');
    rule.answered(yes: true);
    expect(rule.locked, isFalse);
  });

  test('more than one minute away locks, one minute or less does not', () {
    for (final (seconds, locked) in [(1, false), (59, false), (60, false), (61, true), (7200, true)]) {
      final rule = open()
        ..left(noon)
        ..back(after(seconds));
      expect(rule.locked, locked, reason: '$seconds seconds away');
      expect(rule.takeAsk(), locked, reason: '$seconds seconds away');
    }
  });

  test('Android says "gone" twice on the way out: the first time counts', () {
    final rule = open()
      ..left(noon)
      ..left(after(50))
      ..back(after(70));
    expect(rule.locked, isTrue);
  });

  test('the notification shade and permission questions leave it open, however long they are up', () {
    // Thambi stays on the screen behind them, so there is no "left", only "back".
    final rule = open()..back(after(600));
    expect(rule.locked, isFalse);
    expect(rule.takeAsk(), isFalse);
  });

  test('a photo taken in under a minute leaves it open, again and again', () {
    final rule = open();
    for (var photo = 0; photo < 5; photo++) {
      rule
        ..left(after(photo * 100))
        ..back(after(photo * 100 + 40));
      expect(rule.locked, isFalse);
    }
  });

  test("Android's own lock screen does not lock it again, not even after a slow PIN", () {
    final rule = LockRule(on: true);
    expect(rule.takeAsk(), isTrue);
    rule
      ..left(noon) // Android's screen covers Thambi
      ..answered(yes: true) // three minutes later
      ..left(after(180)) // Flutter repeats the way out on the way back
      ..back(after(180));
    expect(rule.locked, isFalse);
    expect(rule.takeAsk(), isFalse);
  });

  test("closing Android's lock screen leaves the Unlock page, without the screen coming back by itself", () {
    for (final seconds in [3, 180]) {
      final rule = LockRule(on: true)..takeAsk();
      rule
        ..left(noon)
        ..answered(yes: false)
        ..left(after(seconds))
        ..back(after(seconds));
      expect(rule.locked, isTrue);
      expect(rule.takeAsk(), isFalse, reason: 'closed after $seconds seconds');
    }
  });

  test("the same when Thambi is back on the screen before Android has said how it went", () {
    final rule = LockRule(on: true)..takeAsk();
    rule
      ..left(noon)
      ..back(after(180))
      ..answered(yes: false);
    expect(rule.locked, isTrue);
    expect(rule.takeAsk(), isFalse);
    rule
      ..left(after(200))
      ..back(after(400))
      ..answered(yes: true);
    expect(rule.locked, isFalse);
  });

  test('still locked and away for longer: it asks by itself when the student is back', () {
    final rule = LockRule(on: true)..takeAsk();
    rule
      ..left(noon)
      ..answered(yes: false)
      ..back(after(5))
      ..left(after(10))
      ..back(after(600));
    expect(rule.locked, isTrue);
    expect(rule.takeAsk(), isTrue);
  });

  test('a clock set back locks', () {
    final rule = open()
      ..left(noon)
      ..back(after(-30));
    expect(rule.locked, isTrue);
  });

  test('turning it on does not lock at once, turning it off opens', () {
    final rule = LockRule(on: false)
      ..left(noon) // Android asked, and it took the student two minutes
      ..turn(on: true)
      ..left(after(120))
      ..back(after(120));
    expect(rule.on, isTrue);
    expect(rule.locked, isFalse);
    rule
      ..left(after(200))
      ..back(after(300));
    expect(rule.locked, isTrue);
    rule.turn(on: false);
    expect(rule.locked, isFalse);
    expect(rule.on, isFalse);
  });
}
