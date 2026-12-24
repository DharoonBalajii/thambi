import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:sqlite3/sqlite3.dart' show sqlite3;
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/rules/sync_format.dart';

import 'support/sample_data.dart';

void main() {
  late LocalStore store;
  setUp(() => store = LocalStore.inMemory());

  group('local copy', () {
    test('sample data reads back: exams by date, notes newest first', () {
      loadSampleData(store);
      expect(store.exams().map((e) => e.subject), ['History', 'Physics', 'Chemistry', 'Mathematics']);
      expect(store.exam('e-physics')?.venue, 'Hall A');
      expect(store.documents().map((d) => d.title).toSet(), {'Physics: motion', 'Chemistry: bonding'});
      expect(store.document('d-physics')!.minutesToRead, 1);
    });

    test('every local edit is dirty until pushed', () {
      loadSampleData(store);
      final dirty = store.dirtyItems();
      expect(dirty.length, 7);
      store.markPushed(dirty);
      expect(store.dirtyItems(), isEmpty);
    });

    test('an edit made while a push was in flight stays dirty', () async {
      store.put('document', 'd1', '# One');
      final sent = store.dirtyItems();
      await Future<void>.delayed(const Duration(milliseconds: 2));
      store.put('document', 'd1', '# One, edited');
      store.markPushed(sent);
      expect(store.dirtyItems().single.body, '# One, edited');
    });

    test('remove leaves a tombstone to send, and hides the row', () {
      loadSampleData(store);
      store.markPushed(store.dirtyItems());
      store.remove('exam', 'e-chem');
      expect(store.exams().map((e) => e.id), isNot(contains('e-chem')));
      final tomb = store.dirtyItems().single;
      expect(tomb.deleted, isTrue);
      expect(tomb.body, isNull);
    });

    test('a server change replaces a clean row', () {
      store.put('document', 'd1', '# Old');
      store.markPushed(store.dirtyItems());
      store.applyRemote([const SyncItem(kind: 'document', id: 'd1', updatedAt: '2099-01-01T00:00:00Z', body: '# From the Mac')]);
      expect(store.document('d1')!.markdown, '# From the Mac');
      expect(store.dirtyItems(), isEmpty);
    });

    test('a newer unsent local edit beats an older server copy', () {
      store.put('document', 'd1', '# Mine');
      store.applyRemote([const SyncItem(kind: 'document', id: 'd1', updatedAt: '2000-01-01T00:00:00Z', body: '# Old server copy')]);
      expect(store.document('d1')!.markdown, '# Mine');
      expect(store.dirtyItems(), hasLength(1));
    });

    test('times are written with exactly three decimals', () {
      expect(LocalStore.now(), matches(RegExp(r'^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$')));
      store.put('document', 'd1', '# Mine');
      expect(store.dirtyItems().single.updatedAt, hasLength(24));
      store.remove('document', 'd1');
      expect(store.dirtyItems().single.updatedAt, hasLength(24));
    });

    test('times are compared as moments, however they are written', () {
      store.put('document', 'd1', '# Mine');
      final mine = SyncTime.milliseconds(store.dirtyItems().single.updatedAt)!;
      // The same clock in India: 5 hours 30 minutes further on, so later as text.
      String inIndia(int time) => SyncTime.text(time + 330 * 60000).replaceFirst('Z', '+05:30');
      SyncItem theirs(String updatedAt) => SyncItem(kind: 'document', id: 'd1', updatedAt: updatedAt, body: '# Theirs');

      store.applyRemote([theirs(inIndia(mine - 1))]);
      expect(store.document('d1')!.markdown, '# Mine');
      store.applyRemote([theirs('yesterday')]);
      expect(store.document('d1')!.markdown, '# Mine');
      expect(store.dirtyItems(), hasLength(1));
      store.applyRemote([theirs(inIndia(mine))]);
      expect(store.document('d1')!.markdown, '# Theirs');
      expect(store.dirtyItems(), isEmpty);
    });

    test('the later change stays, as on the server and the computers', () {
      final cases = (jsonDecode(File('../Tests/fixtures/sync/merge.json').readAsStringSync()) as Map)['cases'] as List;
      for (final row in cases.cast<Map<String, dynamic>>()) {
        final db = sqlite3.openInMemory();
        final phone = LocalStore(db);
        final mine = row['incoming'] as Map<String, dynamic>, server = row['server'] as Map<String, dynamic>;
        db.execute("INSERT INTO items (kind, id, updated_at, deleted, body, dirty) VALUES ('document', 'n', ?, ?, ?, 1)", [mine['updated_at'], mine['body'] == null ? 1 : 0, mine['body']]);
        phone.applyRemote([SyncItem(kind: 'document', id: 'n', updatedAt: server['updated_at'] as String, deleted: server['body'] == null, body: server['body'] as String?)]);
        expect(phone.document('n')?.markdown, row['kept'], reason: '${row['name']}');
      }
    });

    test("a change is later than the copy it replaces, also when the phone's clock is behind", () {
      final ahead = DateTime.now().millisecondsSinceEpoch + 240000;
      store.applyRemote([SyncItem(kind: 'document', id: 'd1', updatedAt: SyncTime.text(ahead), body: '# From the Mac')]);
      store.put('document', 'd1', '# Mine, after reading it');
      expect(SyncTime.milliseconds(store.dirtyItems().single.updatedAt), ahead + 1);
      store.remove('document', 'd1');
      expect(SyncTime.milliseconds(store.dirtyItems().single.updatedAt), ahead + 2);
    });

    test('notes are ordered by time, not by how the time is written', () {
      store.applyRemote([
        const SyncItem(kind: 'document', id: 'old', updatedAt: '2026-12-24T10:00:00Z', body: '# Old'),
        const SyncItem(kind: 'document', id: 'new', updatedAt: '2026-12-24T10:00:00.500Z', body: '# New'),
        const SyncItem(kind: 'reading_pos', id: 'old', updatedAt: '2026-12-24T11:00:00Z', body: '{"block":1}'),
        const SyncItem(kind: 'reading_pos', id: 'new', updatedAt: '2026-12-24T11:00:00.500Z', body: '{"block":1}'),
      ]);
      expect(store.documents().map((d) => d.id), ['new', 'old']);
      expect(store.lastReading()!.documentId, 'new');
    });

    test('a refused change waits: it is kept, not sent, and sent again when asked', () {
      store.put('document', 'd1', '# One');
      store.put('document', 'd2', '# Two');
      final sent = store.dirtyItems();
      store.markPushed(sent.where((i) => i.id == 'd1').toList());
      store.markRefused(sent.where((i) => i.id == 'd2').toList());
      expect(store.dirtyItems(), isEmpty);
      expect(store.hasRefused, isTrue);
      // An older copy from the server does not take its place.
      store.applyRemote([const SyncItem(kind: 'document', id: 'd2', updatedAt: '2000-01-01T00:00:00Z', body: '# Old server copy')]);
      expect(store.document('d2')!.markdown, '# Two');

      expect(store.sendRefusedAgain(), isTrue);
      expect(store.dirtyItems().single.updatedAt, sent.last.updatedAt);
      expect(store.sendRefusedAgain(), isFalse);
      store.markRefused(store.dirtyItems());
      store.put('document', 'd2', '# Two, shorter');
      expect(store.dirtyItems().single.body, '# Two, shorter');
    });

    test('a server delete removes the row', () {
      loadSampleData(store);
      store.markPushed(store.dirtyItems());
      store.applyRemote([const SyncItem(kind: 'document', id: 'd-chem', updatedAt: '2099-01-01T00:00:00Z', deleted: true)]);
      expect(store.document('d-chem'), isNull);
      expect(store.documents(), hasLength(1));
    });

    test('reading place: saved once, unchanged places are not re-sent, last reading found', () {
      loadSampleData(store);
      expect(store.readingPlace('d-physics')!.block, 2);
      store.markPushed(store.dirtyItems());
      store.setReadingPlace('d-physics', 2);
      expect(store.dirtyItems(), isEmpty);
      expect(store.lastReading()!.documentId, 'd-physics');
    });

    test('a reading place for a deleted note is skipped', () {
      loadSampleData(store);
      store.remove('document', 'd-physics');
      expect(store.lastReading(), isNull);
    });

    test('a stored exam that is not valid JSON is skipped, not a crash', () {
      store.put('exam', 'bad', 'not json');
      loadSampleData(store);
      expect(store.exams(), hasLength(4));
    });

    test('sync number is kept; wipe forgets everything', () {
      loadSampleData(store);
      store.syncedRev = 42;
      expect(store.syncedRev, 42);
      store.wipe();
      expect(store.exams(), isEmpty);
      expect(store.documents(), isEmpty);
      expect(store.syncedRev, 0);
    });

    test('listeners hear about local and remote changes', () {
      var heard = 0;
      store.addListener(() => heard++);
      store.put('document', 'd1', '# A');
      store.applyRemote([const SyncItem(kind: 'document', id: 'd2', updatedAt: '2099-01-01T00:00:00Z', body: '# B')]);
      store.applyRemote(const []);
      expect(heard, 2);
    });
  });
}
