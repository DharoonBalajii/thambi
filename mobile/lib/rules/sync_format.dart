// How everything that goes between the phone and the computer is written: docs/SYNC-FORMAT.md as
// code. The same rules are in SyncFormat.swift (Mac) and SyncFormat.cs (Windows), and all three are
// tested against the files in Tests/fixtures/sync.
//
// One type per kind. encode() always gives the same text for the same content. decode() is null when
// the text does not fit: what is decoded was written by another device, so types, lengths and ranges
// are checked, fields from a later version are ignored, and an item that does not fit is left alone,
// never shown as an error. Times are milliseconds since 1970. Pure Dart, no Flutter, unit-tested.
import 'dart:convert';
import 'dart:math';

import 'package:crypto/crypto.dart' show sha256;

import 'exam.dart' show isRealDate;

/// The kinds of synced items, by the name they travel under ([code]).
enum SyncKind {
  exam('exam'),
  plan('plan'),
  tick('tick'),
  card('card'),
  day('day'),
  document('document'),
  scanPage('scan_page'),
  readingPlace('reading_pos');

  const SyncKind(this.code);
  final String code;
}

abstract final class SyncLimits {
  /// One body, as UTF-8.
  static const bodyBytes = 256 * 1024;

  /// Fields this version only passes on may be lists inside lists, but not without an end.
  static const depth = 512;
}

/// Times as text: UTC, exactly three decimals and a Z. They are compared as milliseconds, never as
/// text: "…31Z" and "…31.000Z" are the same moment.
abstract final class SyncTime {
  /// The years 1 to 9999, which every side can hold.
  static const earliest = -62135596800000;
  static const latest = 253402300799999;
  static final _pattern = RegExp(r'^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})(?:\.(\d+))?(?:Z|([+-])(\d{2}):(\d{2}))$');

  /// "2026-12-24T10:04:31.123Z"
  static String text(int milliseconds) => DateTime.fromMillisecondsSinceEpoch(milliseconds.clamp(earliest, latest), isUtc: true).toIso8601String();

  /// Reads what any device writes: no decimals or many (cut to the millisecond), "Z" or an offset
  /// such as "+05:30". Null for anything else, and for days that do not exist.
  static int? milliseconds(String text) {
    final match = text.length > 40 ? null : _pattern.firstMatch(text);
    if (match == null) return null;
    int part(int group) => int.parse(match[group]!);
    final year = part(1), month = part(2), day = part(3), hour = part(4), minute = part(5), second = part(6);
    if (year < 1 || hour > 23 || minute > 59 || second > 59) return null;
    final wall = DateTime.utc(year, month, day, hour, minute, second);
    // 30 February would have become 2 March.
    if (wall.month != month || wall.day != day) return null;
    var offset = 0;
    if (match[8] != null) {
      final hours = part(9), minutes = part(10);
      if (hours > 23 || minutes > 59) return null;
      offset = (hours * 60 + minutes) * (match[8] == '-' ? -1 : 1);
    }
    final time = wall.millisecondsSinceEpoch + int.parse('${match[7] ?? ''}000'.substring(0, 3)) - offset * 60000;
    return time >= earliest && time <= latest ? time : null;
  }
}

/// Calendar days as text, "2026-12-24", with no time zone: the day where the student was.
abstract final class SyncDate {
  /// Days since 1 January 1970, so two days in a row differ by one. Null for a day that does not exist.
  static int? number(String day) => isRealDate(day) ? DateTime.parse('${day}T00:00:00Z').millisecondsSinceEpoch ~/ Duration.millisecondsPerDay : null;
}

abstract final class SyncId {
  static final _id = RegExp(r'^[A-Za-z0-9_-]{1,64}$');
  static final _uuid = RegExp(r'^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$');
  static final _device = RegExp(r'^[a-z0-9]{8}$');

  static bool isValid(String id) => _id.hasMatch(id);

  /// A UUID in lower case, the way ids are written. The same UUID in capitals would be another item.
  static bool isUuid(String id) => _uuid.hasMatch(id);
  static bool isDevice(String text) => _device.hasMatch(text);

  /// 8 letters and digits made once on each device. They name nothing.
  static String newDevice([Random? random]) {
    const signs = 'abcdefghijklmnopqrstuvwxyz0123456789';
    final from = random ?? Random.secure();
    return [for (var i = 0; i < 8; i++) signs[from.nextInt(signs.length)]].join();
  }

  static String examOfPlan(String plan) => 'plan-$plan';
  static String tick(String plan, String task) => 't-${SyncText.hash('$plan|$task')}';
  static String day(String day, String device) => 'd-${day.replaceAll('-', '')}-$device';
  static String page(String scan, int page) => '$scan-${page.toString().padLeft(2, '0')}';
}

abstract final class SyncText {
  /// Text in quotes, the way JavaScript writes it, so the same words give the same bytes everywhere.
  static String quoted(String text) => jsonEncode(text);

  /// At most six decimals, no exponent and no zeros at the end: "3.7145", "0", "14.808101".
  static String number(double value) {
    if (!value.isFinite || value.abs() >= 1e12) return '0';
    final millionths = (value.abs() * 1000000).round();
    final rest = millionths % 1000000;
    var text = '${millionths ~/ 1000000}';
    if (rest > 0) text += '.${rest.toString().padLeft(6, '0').replaceFirst(RegExp(r'0+$'), '')}';
    return value < 0 && millionths > 0 ? '-$text' : text;
  }

  /// The first 40 hex characters of SHA-256 of the text in UTF-8.
  static String hash(String text) => sha256.convert(utf8.encode(text)).toString().substring(0, 40);

  /// The first [limit] characters, never half of an emoji.
  static String cut(String text, int limit) {
    if (text.length <= limit) return text;
    final splits = limit > 0 && (text.codeUnitAt(limit - 1) & 0xFC00) == 0xD800;
    return text.substring(0, splits ? limit - 1 : limit);
  }

  static bool isBlank(String text) => text.trim().isEmpty;
}

/// Thrown inside decode when a field does not fit. It never leaves this file.
class _DoesNotFit implements Exception {
  const _DoesNotFit();
}

/// One JSON object, read strictly: a number is never taken for text, nor `true` for 1.
class _Fields {
  _Fields(Object? value) : values = value is Map ? value : throw const _DoesNotFit();

  /// An item of the only version there is. A later one may mean something else by the same names.
  factory _Fields.item(String body) {
    final fields = _Fields(jsonDecode(body));
    fields.whole('v', 1, 1);
    return fields;
  }

  final Map<Object?, Object?> values;

  String text(String name, int least, int most) => readText(values[name], least, most);

  static String readText(Object? value, int least, int most) {
    // Text that has to be there must say something.
    if (value is! String || value.length < least || value.length > most || (least > 0 && SyncText.isBlank(value))) throw const _DoesNotFit();
    return value;
  }

  /// Null when it is not there, or is blank.
  String? optionalText(String name, int most) {
    if (values[name] == null) return null;
    final value = text(name, 0, most);
    return SyncText.isBlank(value) ? null : value;
  }

  double number(String name, double least, double most) {
    final value = values[name];
    if (value is! num || !(value >= least && value <= most)) throw const _DoesNotFit();
    return value.toDouble();
  }

  int whole(String name, int least, int most) {
    final value = number(name, least.toDouble(), most.toDouble());
    if (value != value.roundToDouble()) throw const _DoesNotFit();
    return value.toInt();
  }

  int? optionalWhole(String name, int least, int most) => values[name] == null ? null : whole(name, least, most);

  bool flag(String name) {
    final value = values[name];
    return value is bool ? value : throw const _DoesNotFit();
  }

  int time(String name) {
    final value = values[name];
    return (value is String ? SyncTime.milliseconds(value) : null) ?? (throw const _DoesNotFit());
  }

  int? optionalTime(String name) => values[name] == null ? null : time(name);

  String day(String name) {
    final value = values[name];
    return value is String && isRealDate(value) ? value : throw const _DoesNotFit();
  }

  /// Every element read. One that does not fit, or one too many, and the whole item does not fit.
  List<T> elements<T>(String name, int most, T Function(Object? value) read) {
    final value = values[name];
    if (value is! List || value.length > most) throw const _DoesNotFit();
    return [for (final element in value) read(element)];
  }
}

/// Any JSON value with its names in alphabetical order, for fields this version only passes on.
String _canonical(Object? value, [int depth = 0]) {
  if (depth > SyncLimits.depth) throw const _DoesNotFit();
  if (value is String) return SyncText.quoted(value);
  if (value is bool) return '$value';
  if (value is num) return SyncText.number(value.toDouble());
  if (value is List) return '[${value.map((element) => _canonical(element, depth + 1)).join(',')}]';
  if (value is Map) {
    final names = value.keys.whereType<String>().toList()..sort();
    return '{${names.map((name) => '${SyncText.quoted(name)}:${_canonical(value[name], depth + 1)}').join(',')}}';
  }
  return 'null';
}

T? _read<T>(T Function() read) {
  try {
    return read();
  } on _DoesNotFit {
    return null;
  } on FormatException {
    // Not JSON at all.
    return null;
  }
}

// ---- cards

enum CardOrigin { material, quiz, note, typed }

enum CardState {
  fresh('new'),
  learning('learning'),
  review('review'),
  relearning('relearning');

  const CardState(this.code);
  final String code;
}

/// One flashcard with its schedule (see `fsrs.dart`). Times are milliseconds.
class SyncCard {
  const SyncCard({
    required this.id,
    required this.front,
    required this.back,
    this.subject = '',
    this.source,
    this.origin = CardOrigin.material,
    required this.created,
    this.state = CardState.fresh,
    this.stability = 0,
    this.difficulty = 0,
    required this.due,
    this.lastReview,
    this.reviews = 0,
    this.lapses = 0,
  });

  static const frontLength = 2000, backLength = 4000, subjectLength = 80, sourceLength = 160;

  final String id;
  final String front;
  final String back;
  final String subject;

  /// Where it came from: "Unit 2 notes, page 4".
  final String? source;
  final CardOrigin origin;
  final int created;
  final CardState state;
  final double stability;
  final double difficulty;
  final int due;
  final int? lastReview;
  final int reviews;
  final int lapses;

  /// The same card at another place in the schedule.
  SyncCard scheduled({required CardState state, required double stability, required double difficulty, required int due, required int lastReview, required int reviews, required int lapses}) => SyncCard(
        id: id,
        front: front,
        back: back,
        subject: subject,
        source: source,
        origin: origin,
        created: created,
        state: state,
        stability: stability,
        difficulty: difficulty,
        due: due,
        lastReview: lastReview,
        reviews: reviews,
        lapses: lapses,
      );

  /// An empty card, or one that is too long, is not sent: a shortened one would overwrite it.
  bool get fits =>
      !SyncText.isBlank(front) && front.length <= frontLength && !SyncText.isBlank(back) && back.length <= backLength && subject.length <= subjectLength && (source?.length ?? 0) <= sourceLength;

  String encode() => '{"v":1,"front":${SyncText.quoted(front)},"back":${SyncText.quoted(back)},"subject":${SyncText.quoted(subject)}'
      '${source == null ? '' : ',"source":${SyncText.quoted(source!)}'}'
      ',"origin":"${origin.name}","created":"${SyncTime.text(created)}","state":"${state.code}"'
      ',"stability":${SyncText.number(stability)},"difficulty":${SyncText.number(difficulty)},"due":"${SyncTime.text(due)}"'
      '${lastReview == null ? '' : ',"last_review":"${SyncTime.text(lastReview!)}"'}'
      ',"reviews":$reviews,"lapses":$lapses}';

  static SyncCard? decode(String id, String body) => _read(() {
        if (!SyncId.isUuid(id)) throw const _DoesNotFit();
        final fields = _Fields.item(body);
        final origin = fields.text('origin', 1, 20), state = fields.text('state', 1, 20);
        return SyncCard(
          id: id,
          front: fields.text('front', 1, frontLength),
          back: fields.text('back', 1, backLength),
          subject: fields.text('subject', 0, subjectLength),
          source: fields.optionalText('source', sourceLength),
          origin: CardOrigin.values.firstWhere((value) => value.name == origin, orElse: () => throw const _DoesNotFit()),
          created: fields.time('created'),
          state: CardState.values.firstWhere((value) => value.code == state, orElse: () => throw const _DoesNotFit()),
          stability: fields.number('stability', 0, 40000),
          difficulty: fields.number('difficulty', 0, 10),
          due: fields.time('due'),
          lastReview: fields.optionalTime('last_review'),
          reviews: fields.whole('reviews', 0, 100000),
          lapses: fields.whole('lapses', 0, 100000),
        );
      });
}

// ---- exam plans and ticks

enum PlanTaskKind { learn, revise, papers, fullRevision }

class PlanTask {
  const PlanTask(this.kind, [this.unit]);
  final PlanTaskKind kind;

  /// Null for papers and full revision.
  final String? unit;

  /// The same words as on the computer.
  String get title => switch (kind) {
        PlanTaskKind.learn => 'Learn ${unit ?? ''}',
        PlanTaskKind.revise => 'Revise ${unit ?? ''}',
        PlanTaskKind.papers => 'Previous-year questions',
        PlanTaskKind.fullRevision => 'Revise everything',
      };

  /// "2026-12-24|learn|Unit 1 ER model": what a tick names.
  String on(String day) => '$day|${kind.name}|${unit ?? ''}';
}

class PlanDay {
  const PlanDay(this.day, this.tasks);
  final String day;
  final List<PlanTask> tasks;
}

/// A question that previous-year papers ask again and again.
class PlanQuestion {
  const PlanQuestion({required this.text, required this.asked, this.years = const [], this.marks, this.unit, this.topic});
  final String text;
  final int asked;
  final List<String> years;
  final int? marks;
  final String? unit;
  final String? topic;
}

/// One exam plan. Only a computer writes it; the phone shows it and ticks its tasks.
class SyncPlan {
  const SyncPlan({required this.id, required this.subject, required this.examDate, required this.units, required this.days, this.questions = const []});

  static const unitsKept = 20, daysKept = 400, tasksKept = 12, questionsKept = 60;
  static const subjectLength = 80, unitLength = 80, questionLength = 900, topicLength = 80;
  static const yearsKept = 40, yearLength = 20;

  final String id;
  final String subject;
  final String examDate;
  final List<String> units;
  final List<PlanDay> days;
  final List<PlanQuestion> questions;

  String encode() {
    String optional(String name, String? value) => value == null ? '' : ',"$name":${SyncText.quoted(value)}';
    String task(PlanTask task) => '{"kind":"${task.kind.name}"${optional('unit', task.unit)}}';
    String day(PlanDay day) => '{"day":${SyncText.quoted(day.day)},"tasks":[${day.tasks.map(task).join(',')}]}';
    String question(PlanQuestion question) => '{"text":${SyncText.quoted(question.text)},"asked":${question.asked},"years":[${question.years.map(SyncText.quoted).join(',')}]'
        '${question.marks == null ? '' : ',"marks":${question.marks}'}${optional('unit', question.unit)}${optional('topic', question.topic)}}';
    return '{"v":1,"subject":${SyncText.quoted(subject)},"exam_date":${SyncText.quoted(examDate)},"units":[${units.map(SyncText.quoted).join(',')}]'
        ',"days":[${days.map(day).join(',')}]${questions.isEmpty ? '' : ',"questions":[${questions.map(question).join(',')}]'}}';
  }

  static SyncPlan? decode(String id, String body) => _read(() {
        if (!SyncId.isUuid(id)) throw const _DoesNotFit();
        final fields = _Fields.item(body);
        return SyncPlan(
          id: id,
          subject: fields.text('subject', 1, subjectLength),
          examDate: fields.day('exam_date'),
          units: fields.elements('units', unitsKept, (value) => _Fields.readText(value, 1, unitLength)),
          days: fields.elements('days', daysKept, _day),
          questions: fields.values['questions'] == null ? const [] : fields.elements('questions', questionsKept, _question),
        );
      });

  static PlanDay _day(Object? value) {
    final fields = _Fields(value);
    return PlanDay(fields.day('day'), fields.elements('tasks', tasksKept, _task));
  }

  static PlanTask _task(Object? value) {
    final fields = _Fields(value);
    return PlanTask(_taskKind(fields.text('kind', 1, 20)) ?? (throw const _DoesNotFit()), fields.optionalText('unit', unitLength));
  }

  static PlanQuestion _question(Object? value) {
    final fields = _Fields(value);
    return PlanQuestion(
      text: fields.text('text', 1, questionLength),
      asked: fields.whole('asked', 0, 100000),
      years: fields.elements('years', yearsKept, (value) => _Fields.readText(value, 1, yearLength)),
      marks: fields.optionalWhole('marks', 0, 1000),
      unit: fields.optionalText('unit', unitLength),
      topic: fields.optionalText('topic', topicLength),
    );
  }
}

PlanTaskKind? _taskKind(String name) {
  for (final kind in PlanTaskKind.values) {
    if (kind.name == name) return kind;
  }
  return null;
}

/// One task of a plan ticked, or a tick taken back. Taking it back is written down, not deleted.
class SyncTick {
  const SyncTick({required this.plan, required this.task, required this.done});
  final String plan;

  /// [PlanTask.on]: "<day>|<kind>|<unit>".
  final String task;
  final bool done;

  String get id => SyncId.tick(plan, task);

  String encode() => '{"v":1,"plan":${SyncText.quoted(plan)},"task":${SyncText.quoted(task)},"done":$done}';

  static SyncTick? decode(String id, String body) => _read(() {
        final fields = _Fields.item(body);
        final tick = SyncTick(plan: fields.text('plan', 36, 36), task: fields.text('task', 1, 200), done: fields.flag('done'));
        return SyncId.isUuid(tick.plan) && isTask(tick.task) && tick.id == id ? tick : throw const _DoesNotFit();
      });

  /// A real day, a kind that exists and a unit that is not too long. A unit may have a "|" in it.
  static bool isTask(String text) {
    final first = text.indexOf('|'), second = first < 0 ? -1 : text.indexOf('|', first + 1);
    if (second < 0) return false;
    final unit = text.substring(second + 1);
    return isRealDate(text.substring(0, first)) &&
        _taskKind(text.substring(first + 1, second)) != null &&
        (unit.isEmpty || (!SyncText.isBlank(unit) && unit.length <= SyncPlan.unitLength));
  }
}

// ---- study days

/// Reviews and focus minutes of one day on one device. A device writes only its own rows.
class SyncDay {
  const SyncDay({required this.day, required this.device, this.reviews = 0, this.minutes = 0});

  static const mostReviews = 100000, mostMinutes = 1440;

  final String day;
  final String device;
  final int reviews;
  final int minutes;

  String get id => SyncId.day(day, device);

  /// A row of zeros is not a study day.
  bool get isActive => reviews > 0 || minutes > 0;

  /// The row after more study. [reviews] may be negative: a rating taken back.
  SyncDay adding({int reviews = 0, int minutes = 0}) =>
      SyncDay(day: day, device: device, reviews: (this.reviews + reviews).clamp(0, mostReviews), minutes: (this.minutes + minutes).clamp(0, mostMinutes));

  String encode() => '{"v":1,"day":${SyncText.quoted(day)},"device":${SyncText.quoted(device)},"reviews":$reviews,"minutes":$minutes}';

  static SyncDay? decode(String id, String body) => _read(() {
        final fields = _Fields.item(body);
        final row = SyncDay(day: fields.day('day'), device: fields.text('device', 8, 8), reviews: fields.whole('reviews', 0, mostReviews), minutes: fields.whole('minutes', 0, mostMinutes));
        return SyncId.isDevice(row.device) && row.id == id ? row : throw const _DoesNotFit();
      });

  /// The rows of every device added up. The streak counts back from [today], or from yesterday while
  /// today has nothing yet.
  static DayTotals totals(Iterable<SyncDay> rows, String today) {
    var reviews = 0, minutes = 0, streak = 0, longest = 0;
    final days = <int>{};
    for (final row in rows) {
      if (row.day == today) {
        reviews += row.reviews;
        minutes += row.minutes;
      }
      final number = row.isActive ? SyncDate.number(row.day) : null;
      if (number != null) days.add(number);
    }
    final now = SyncDate.number(today);
    if (now != null) {
      for (var day = days.contains(now) ? now : now - 1; days.contains(day); day--) {
        streak++;
      }
    }
    for (final first in days.where((day) => !days.contains(day - 1))) {
      var length = 1;
      while (days.contains(first + length)) {
        length++;
      }
      longest = max(longest, length);
    }
    return DayTotals(reviewsToday: reviews, minutesToday: minutes, streak: streak, longest: longest);
  }
}

class DayTotals {
  const DayTotals({this.reviewsToday = 0, this.minutesToday = 0, this.streak = 0, this.longest = 0});
  final int reviewsToday;
  final int minutesToday;

  /// Days in a row.
  final int streak;
  final int longest;
}

// ---- scanned pages

/// One photographed page on its way to the library on the computer.
class SyncScanPage {
  const SyncScanPage({required this.scan, required this.page, required this.pages, required this.title, this.subject, required this.data});

  static const mostPages = 30, titleLength = 80, subjectLength = 80;
  static final _scan = RegExp(r'^[0-9a-f]{32}$');

  final String scan;
  final int page;
  final int pages;
  final String title;
  final String? subject;

  /// The JPEG as Base64.
  final String data;

  String get id => SyncId.page(scan, page);

  String encode() => '{"v":1,"scan":${SyncText.quoted(scan)},"page":$page,"pages":$pages,"title":${SyncText.quoted(title)}'
      '${subject == null ? '' : ',"subject":${SyncText.quoted(subject!)}'},"type":"image/jpeg","data":${SyncText.quoted(data)}}';

  static SyncScanPage? decode(String id, String body) => _read(() {
        final fields = _Fields.item(body);
        final pages = fields.whole('pages', 1, mostPages);
        final read = SyncScanPage(
          scan: fields.text('scan', 32, 32),
          page: fields.whole('page', 1, pages),
          pages: pages,
          title: fields.text('title', 1, titleLength),
          subject: fields.optionalText('subject', subjectLength),
          data: fields.text('data', 4, SyncLimits.bodyBytes),
        );
        final isPage = _scan.hasMatch(read.scan) && fields.values['type'] == 'image/jpeg' && _isJpeg(read.data);
        return isPage && read.id == id ? read : throw const _DoesNotFit();
      });

  /// Base64 of a file that starts like every JPEG does. Looked at letter by letter: a pattern over a
  /// quarter of a million letters can be too much for a phone.
  static bool _isJpeg(String data) {
    if (data.length % 4 != 0 || !data.startsWith('/9j/')) return false;
    final end = data.endsWith('==') ? data.length - 2 : (data.endsWith('=') ? data.length - 1 : data.length);
    for (var i = 0; i < end; i++) {
      final sign = data.codeUnitAt(i);
      final isLetter = (sign >= 0x41 && sign <= 0x5A) || (sign >= 0x61 && sign <= 0x7A);
      // The digits, "/" just before them, and "+".
      if (!isLetter && !(sign >= 0x2F && sign <= 0x39) && sign != 0x2B) return false;
    }
    return true;
  }
}

// ---- exams

/// One line of an exam's syllabus, ticked off by the student.
class SyncTopic {
  const SyncTopic(this.text, {this.done = false});
  final String text;
  final bool done;

  static const kept = 60, textLength = 120;

  Map<String, Object> toJson() => {'text': text, 'done': done};

  /// The first 60 topics with words in them, long ones cut. A topic that does not fit is left out:
  /// it never costs the student the whole exam. [value] is the field `topics` as it was read.
  static List<SyncTopic> read(Object? value) {
    if (value is! List) return const [];
    final topics = <SyncTopic>[];
    for (final topic in value) {
      if (topic is Map && topic['text'] is String) topics.add(SyncTopic(topic['text'] as String, done: topic['done'] == true));
    }
    return tidy(topics);
  }

  static List<SyncTopic> tidy(List<SyncTopic> topics) => [
        for (final topic in topics)
          if (!SyncText.isBlank(topic.text)) SyncTopic(SyncText.cut(topic.text.trim(), textLength), done: topic.done),
      ].take(kept).toList();
}

/// An exam as every device reads it: what all need, and whatever else is in it (`others`: the time,
/// the hall), passed on as it is. The phone's own pages use `Exam` in `exam.dart`.
class SyncExam {
  const SyncExam({required this.id, required this.subject, required this.date, this.topics = const [], this.others = const {}});
  final String id;
  final String subject;
  final String date;
  final List<SyncTopic> topics;

  /// The other fields by name, each already written as JSON.
  final Map<String, String> others;

  String encode() {
    final kept = SyncTopic.tidy(topics).map((topic) => '{"text":${SyncText.quoted(topic.text)},"done":${topic.done}}');
    return '{"subject":${SyncText.quoted(subject)},"date":${SyncText.quoted(date)}'
        '${(others.keys.toList()..sort()).map((name) => ',${SyncText.quoted(name)}:${others[name]}').join()}'
        '${kept.isEmpty ? '' : ',"topics":[${kept.join(',')}]'}}';
  }

  static SyncExam? decode(String id, String body) => _read(() {
        if (!SyncId.isValid(id)) throw const _DoesNotFit();
        final fields = _Fields(jsonDecode(body));
        return SyncExam(
          id: id,
          subject: fields.text('subject', 1, 80),
          date: fields.day('date'),
          topics: SyncTopic.read(fields.values['topics']),
          others: {
            for (final entry in fields.values.entries)
              if (entry.value != null && !const {'subject', 'date', 'topics'}.contains(entry.key)) '${entry.key}': _canonical(entry.value),
          },
        );
      });
}

// ---- notes

/// A note on the computer is a Markdown file whose name is its title. On the phone the title is the
/// note's first heading.
abstract final class SyncNotes {
  /// The note as it is sent: with its title as a heading, unless it starts with a heading.
  static String document({required String title, required String file}) => heading(file) == null ? '# $title\n\n$file' : file;

  /// The note as the computer keeps it. The heading is taken off only when [document] would put the
  /// very same text back, so nothing is lost on the way.
  static String file({required String title, required String document}) {
    final added = '# $title\n\n';
    if (!document.startsWith(added)) return document;
    final rest = document.substring(added.length);
    return heading(rest) == null ? rest : document;
  }

  /// The heading a note starts with: its first line that is not blank, when that is one.
  static String? heading(String text) {
    final start = text.indexOf(RegExp(r'[^ \t\r\n]'));
    if (start < 0) return null;
    final end = text.indexOf(RegExp(r'[\r\n]'), start);
    final line = text.substring(start, end < 0 ? text.length : end).trim();
    final marks = RegExp('^#{1,6}[ \t]').stringMatch(line);
    final heading = marks == null ? '' : line.substring(marks.length).trim();
    return heading.isEmpty ? null : heading;
  }
}
