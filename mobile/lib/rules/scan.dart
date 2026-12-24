// Photographed pages on their way to the library on the student's computer. One page is one synced
// item of the kind "scan_page" (docs/SYNC-FORMAT.md). The computer waits until every page of a scan
// is there, makes one PDF of them and takes them off Thambi Cloud. Pure Dart, unit-tested against
// the format's own examples (Tests/fixtures/sync/items.json).
import 'dart:convert';

import 'exam.dart' show cleanText;

const scanKind = 'scan_page';
const maxScanPages = 30;

/// A page may be 256 KB of text, and a picture grows by a third when it is written as text.
const maxScanBody = 256 * 1024;
const maxScanPicture = 185 * 1024;

/// Longest side of a page: enough to print it again and to read small writing.
const scanSide = 1600;

const maxScanTitle = 80;
const maxScanSubject = 80;

String scanPageId(String scan, int page) => '$scan-${page.toString().padLeft(2, '0')}';

/// The body of one page, in the format's fixed order. This is the only place that writes one: when
/// `rules/sync_format.dart` is there, its encoder takes over here. Null when a value does not fit.
/// [picture] is the JPEG as Base64.
String? encodeScanPage({required String scan, required int page, required int pages, required String title, String subject = '', required String picture}) {
  final body = jsonEncode({
    'v': 1,
    'scan': scan,
    'page': page,
    'pages': pages,
    'title': title,
    if (subject.isNotEmpty) 'subject': subject,
    'type': 'image/jpeg',
    'data': picture,
  });
  return ScanPage.read(scanPageId(scan, page), body) == null || utf8.encode(body).length > maxScanBody ? null : body;
}

class ScanPage {
  const ScanPage({required this.scan, required this.page, required this.pages, required this.title, required this.subject});
  final String scan;
  final int page;
  final int pages;
  final String title;

  /// Empty when the scan belongs to no subject.
  final String subject;

  static final _scanId = RegExp(r'^[0-9a-f]{32}$');

  /// Null when [body] is not a page of a scan.
  static ScanPage? read(String id, String body) {
    final json = _decoded(body);
    // Every JPEG starts with the same three bytes: "/9j/" in Base64.
    if (json == null || json['type'] != 'image/jpeg' || !'${json['data']}'.startsWith('/9j/')) return null;
    return _from(id, json);
  }

  /// The same from the [start] of the body only, without the picture: a page is 250 KB of text,
  /// and a list of waiting scans has no use for it. The picture is the last thing in a body.
  static ScanPage? readStart(String id, String start) {
    final end = start.indexOf(',"data":"');
    final json = end < 0 ? null : _decoded('${start.substring(0, end)}}');
    return json == null ? null : _from(id, json);
  }

  /// This much of a body always holds everything before the picture.
  static const startCharacters = 1500;

  static Map<Object?, Object?>? _decoded(String text) {
    try {
      final json = jsonDecode(text);
      return json is Map ? json : null;
    } catch (_) {
      return null;
    }
  }

  static ScanPage? _from(String id, Map<Object?, Object?> json) {
    final scan = json['scan'], page = json['page'], pages = json['pages'], title = json['title'], subject = json['subject'];
    if (scan is! String || !_scanId.hasMatch(scan)) return null;
    if (page is! int || pages is! int || pages < 1 || pages > maxScanPages || page < 1 || page > pages) return null;
    if (id != scanPageId(scan, page)) return null;
    if (title is! String || title.isEmpty || title.length > maxScanTitle) return null;
    if (subject != null && (subject is! String || subject.length > maxScanSubject)) return null;
    return ScanPage(scan: scan, page: page, pages: pages, title: title, subject: subject is String ? subject : '');
  }
}

/// How one page stands with Thambi Cloud.
enum PageState { notSent, sent, refused }

/// One scan as the list "Waiting for your computer" shows it.
class WaitingScan {
  const WaitingScan({required this.scan, required this.title, required this.subject, required this.pages, required this.ids, required this.since, required this.state});
  final String scan;
  final String title;
  final String subject;

  /// How many pages it was sent with. The ones the computer has taken are no longer in [ids].
  final int pages;
  final List<String> ids;

  /// When it was sent from this phone.
  final DateTime? since;
  final PageState state;
}

/// The scans still on the phone, the newest first. A scan stands as its worst page does: refused
/// before not sent, not sent before sent, because the computer needs every page.
List<WaitingScan> waitingScans(Iterable<({String id, String start, String updatedAt, PageState state})> rows) {
  final groups = <String, List<({ScanPage page, String id, String updatedAt, PageState state})>>{};
  for (final row in rows) {
    final page = ScanPage.readStart(row.id, row.start);
    if (page != null) (groups[page.scan] ??= []).add((page: page, id: row.id, updatedAt: row.updatedAt, state: row.state));
  }
  final scans = [
    for (final group in groups.values)
      WaitingScan(
        scan: group.first.page.scan,
        title: group.first.page.title,
        subject: group.first.page.subject,
        pages: group.first.page.pages,
        ids: [for (final row in group) row.id],
        since: DateTime.tryParse(group.first.updatedAt),
        state: [PageState.refused, PageState.notSent, PageState.sent].firstWhere((s) => group.any((row) => row.state == s)),
      ),
  ];
  return scans..sort((a, b) => (b.since ?? DateTime(2000)).compareTo(a.since ?? DateTime(2000)));
}

const _months = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

/// The name a scan gets until the student changes it.
String scanName(DateTime day) => 'Scan, ${day.day} ${_months[day.month - 1]}';

/// The name as it is sent: one line, never empty.
String cleanScanName(String typed, DateTime day) {
  final name = cleanText(typed, maxScanTitle);
  return name.isEmpty ? scanName(day) : name;
}

/// "1.2 MB" and "640 KB".
String sizeText(int bytes) => bytes >= 1024 * 1024 ? '${(bytes / (1024 * 1024)).toStringAsFixed(1)} MB' : '${(bytes / 1024).ceil()} KB';

/// What the student should know about their space before sending [bytes] more, or null when there
/// is enough. [fits] is false when it cannot go. The server keeps pages packed, which brings a
/// picture back to about its own size.
({String text, bool fits})? spaceNote({required int bytes, required int? used, required int? limit}) {
  if (used == null || limit == null || limit <= 0) return null;
  final left = limit - used;
  if (bytes > left) {
    return (
      text: 'These pages need about ${sizeText(bytes)}, and ${sizeText(left < 0 ? 0 : left)} of your Thambi Cloud space is left. Send fewer pages, or remove scans that are waiting or notes you no longer need.',
      fits: false,
    );
  }
  if (left - bytes > limit * 0.15) return null;
  return (text: 'About ${sizeText(left)} of your Thambi Cloud space is left. These pages need ${sizeText(bytes)}.', fits: true);
}
