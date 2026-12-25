// Scanned pages in the shared written format (docs/SYNC-FORMAT.md), checked against the same
// examples as the Mac, Windows and the server.
import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/scan.dart';
import 'package:thambi_phone/rules/sync_format.dart';

const _scan = '9f1b7c2d3e4f5a6b7c8d9e0f1a2b3c4d';

({String id, String start, String updatedAt, PageState state}) row(String scan, int page, int pages, PageState state, {String title = 'Unit 3', String at = '2026-12-25T10:00:00.000Z'}) {
  final body = encodeScanPage(scan: scan, page: page, pages: pages, title: title, picture: '/9j/${'A' * 4000}')!;
  return (id: scanPageId(scan, page), start: body.substring(0, ScanPage.startCharacters), updatedAt: at, state: state);
}

void main() {
  test('the list of waiting scans reads a page without its picture', () {
    final body = encodeScanPage(scan: _scan, page: 2, pages: 3, title: 'Unit 3, "fast"', subject: 'DBMS', picture: '/9j/${'A' * 4000}')!;
    final whole = SyncScanPage.decode(scanPageId(_scan, 2), body)!;
    final start = ScanPage.readStart(scanPageId(_scan, 2), body.substring(0, ScanPage.startCharacters))!;
    expect((start.scan, start.page, start.pages, start.title, start.subject), (whole.scan, whole.page, whole.pages, whole.title, whole.subject));
    expect(ScanPage.readStart(scanPageId(_scan, 1), body), isNull, reason: 'the id is of another page');
    expect(ScanPage.readStart(scanPageId(_scan, 2), body.substring(0, 60)), isNull, reason: 'cut off before the picture');
    expect(ScanPage.readStart('x', 'not json,"data":"'), isNull);
  });

  test('a page is written exactly like the example', () {
    final items = (jsonDecode(File('../Tests/fixtures/sync/items.json').readAsStringSync()) as Map)['items'] as List;
    String body(String name) => '${items.whereType<Map>().firstWhere((i) => i['name'] == name)['body']}';
    expect(encodeScanPage(scan: _scan, page: 1, pages: 3, title: 'Unit 3 notes', subject: 'DBMS', picture: '/9j/4AAQSkZJRg=='), body('a scanned page'));
    expect(encodeScanPage(scan: _scan, page: 1, pages: 3, title: 'Unit 3 notes', picture: '/9j/4AAQSkZJRg=='), body('a scanned page with no subject'));
    expect(scanPageId(_scan, 1), '$_scan-01');
  });

  test('what does not fit is not written', () {
    String? page({String scan = _scan, int page = 1, int pages = 1, String title = 'T', String picture = '/9j/AAAA'}) =>
        encodeScanPage(scan: scan, page: page, pages: pages, title: title, picture: picture);
    expect(page(), isNotNull);
    expect(page(scan: _scan.toUpperCase()), isNull);
    expect(page(page: 2), isNull);
    expect(page(page: 31, pages: 31), isNull);
    expect(page(title: ''), isNull);
    expect(page(title: 'x' * 81), isNull);
    expect(page(picture: 'iVBORw0KGgo='), isNull);
    expect(page(picture: '/9j/${'A' * maxScanBody}'), isNull);
  });

  test('a picture of the largest size fits, with the longest name', () {
    final picture = base64Encode([0xFF, 0xD8, 0xFF, 0xE0, ...List.filled(maxScanPicture - 4, 7)]);
    expect(encodeScanPage(scan: _scan, page: 30, pages: 30, title: 'அ' * maxScanTitle, subject: 'அ' * maxScanSubject, picture: picture), isNotNull);
  });

  test('waiting scans: grouped, newest first, each as its worst page', () {
    final other = 'a' * 32;
    final scans = waitingScans([
      row(_scan, 1, 2, PageState.sent),
      row(_scan, 2, 2, PageState.notSent),
      row(other, 1, 3, PageState.sent, title: 'Later', at: '2026-12-25T11:00:00.000Z'),
      (id: 'x', start: 'not json', updatedAt: '', state: PageState.sent),
    ]);
    expect([for (final s in scans) (s.title, s.pages, s.ids.length, s.state)], [('Later', 3, 1, PageState.sent), ('Unit 3', 2, 2, PageState.notSent)]);
    expect(waitingScans([row(_scan, 1, 2, PageState.refused), row(_scan, 2, 2, PageState.notSent)]).single.state, PageState.refused);
  });

  test('names', () {
    final day = DateTime(2026, 12, 25);
    expect(scanName(day), 'Scan, 25 December');
    expect(cleanScanName('  ', day), 'Scan, 25 December');
    expect(cleanScanName(' Unit 3\nnotes ', day), 'Unit 3 notes');
    expect(cleanScanName('x' * 200, day).length, 80);
  });

  test('space: quiet with room, a note when it is nearly full, no when it does not fit', () {
    const mb = 1024 * 1024;
    expect(spaceNote(bytes: mb, used: null, limit: null), isNull);
    expect(spaceNote(bytes: mb, used: 2 * mb, limit: 20 * mb), isNull);
    final near = spaceNote(bytes: mb, used: 17 * mb, limit: 20 * mb)!;
    expect(near.fits, isTrue);
    expect(near.text, contains('3.0 MB'));
    final full = spaceNote(bytes: 2 * mb, used: 19 * mb, limit: 20 * mb)!;
    expect(full.fits, isFalse);
    expect(sizeText(640 * 1024), '640 KB');
  });
}
