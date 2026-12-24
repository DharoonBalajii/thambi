// How much left this phone, by day: numbers only, for the last seven days. Shown on "What leaves
// this phone". Pure Dart, unit-tested; kept by core/sent_counter.dart.
import 'dart:convert';

enum Sent { questions, pictures, reports, syncs, crashReports }

const daysCounted = 7;

class SentCounts {
  const SentCounts._(this._days);

  /// "2026-12-25" -> how many of each.
  final Map<String, Map<Sent, int>> _days;

  static const none = SentCounts._({});
  static const _most = 1000000;
  static final _day = RegExp(r'^\d{4}-\d{2}-\d{2}$');

  int on(String day, Sent what) => _days[day]?[what] ?? 0;

  /// One more on [day]. Only the newest seven days stay.
  SentCounts plus(String day, Sent what, [int count = 1]) {
    final days = {for (final MapEntry(:key, :value) in _days.entries) key: {...value}};
    final today = days.putIfAbsent(day, () => {});
    today[what] = ((today[what] ?? 0) + count).clamp(0, _most);
    final newest = days.keys.toList()..sort();
    // A clock that was set forward and back must not push today out: today always stays.
    for (final old in newest.take(newest.length > daysCounted ? newest.length - daysCounted : 0)) {
      if (old != day) days.remove(old);
    }
    return SentCounts._(days);
  }

  String toJson() => jsonEncode({
        for (final MapEntry(key: day, value: counts) in _days.entries) day: {for (final MapEntry(key: what, value: count) in counts.entries) what.name: count},
      });

  /// Anything damaged counts as nothing.
  static SentCounts fromJson(String? json) {
    if (json == null) return none;
    try {
      final saved = jsonDecode(json);
      if (saved is! Map) return none;
      final days = <String, Map<Sent, int>>{};
      for (final MapEntry(key: day, value: counts) in saved.entries) {
        if (day is! String || !_day.hasMatch(day) || counts is! Map) continue;
        days[day] = {
          for (final what in Sent.values)
            if (counts[what.name] case final int count when count > 0 && count <= _most) what: count,
        };
      }
      return SentCounts._(days);
    } catch (_) {
      return none;
    }
  }
}
