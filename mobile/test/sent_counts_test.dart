// The small counter behind "What leaves this phone": numbers by day, seven days, nothing else.
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/sent_counter.dart';
import 'package:thambi_phone/rules/sent_counts.dart';

void main() {
  test('counts by day and by kind, and survives being saved', () {
    var counts = SentCounts.none.plus('2027-03-01', Sent.questions).plus('2027-03-01', Sent.pictures, 3).plus('2027-03-02', Sent.questions);
    counts = SentCounts.fromJson(counts.toJson());
    expect(counts.on('2027-03-01', Sent.questions), 1);
    expect(counts.on('2027-03-01', Sent.pictures), 3);
    expect(counts.on('2027-03-02', Sent.pictures), 0);
    expect(counts.on('2027-03-03', Sent.syncs), 0);
  });

  test('only seven days are kept, and today is always one of them', () {
    var counts = SentCounts.none;
    for (var day = 10; day < 20; day++) {
      counts = counts.plus('2027-03-$day', Sent.syncs);
    }
    expect(counts.on('2027-03-12', Sent.syncs), 0);
    expect(counts.on('2027-03-13', Sent.syncs), 1);
    // The clock was wrong before: the days in the future do not push today out.
    counts = counts.plus('2027-01-01', Sent.syncs);
    expect(counts.on('2027-01-01', Sent.syncs), 1);
  });

  test('anything damaged counts as nothing', () {
    for (final other in [null, '', '[1]', '{"2027-03-01":4}', '{"today":{"questions":4}}', '{"2027-03-01":{"questions":"four"}}', '{"2027-03-01":{"questions":-4}}']) {
      expect(SentCounts.fromJson(other).on('2027-03-01', Sent.questions), 0, reason: '$other');
    }
  });

  test('the counter keeps its numbers in the store and starts again each day', () {
    final store = LocalStore.inMemory();
    final counter = SentCounter(store)..now = () => DateTime(2027, 3, 1, 23, 59);
    var told = 0;
    counter.addListener(() => told++);
    counter
      ..add(Sent.questions)
      ..add(Sent.pictures, 2)
      ..add(Sent.pictures, 0);
    expect(told, 2);
    expect((SentCounter(store)..now = () => DateTime(2027, 3, 1)).today(Sent.pictures), 2);
    counter.now = () => DateTime(2027, 3, 2);
    expect(counter.today(Sent.questions), 0);
  });
}
