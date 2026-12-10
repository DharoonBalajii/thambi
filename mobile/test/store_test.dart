import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/local_store.dart';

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
