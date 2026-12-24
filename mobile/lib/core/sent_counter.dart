// Counts what leaves this phone (rules/sent_counts.dart). Every request goes through ThambiApi or
// the crash sender, and both count here.
import 'package:flutter/foundation.dart';

import '../rules/exam.dart' show dateKey;
import '../rules/sent_counts.dart';
import 'local_store.dart';

class SentCounter extends ChangeNotifier {
  SentCounter(this._store);
  final LocalStore _store;
  static const _key = 'sentCounts';

  @visibleForTesting
  DateTime Function() now = DateTime.now;

  int today(Sent what) => SentCounts.fromJson(_store.meta(_key)).on(dateKey(now()), what);

  void add(Sent what, [int count = 1]) {
    if (count <= 0) return;
    _store.setMeta(_key, SentCounts.fromJson(_store.meta(_key)).plus(dateKey(now()), what, count).toJson());
    notifyListeners();
  }
}
