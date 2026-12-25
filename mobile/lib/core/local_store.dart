// The phone's own copy of everything (one SQLite file in the app's private folder), so every
// screen opens at once and works offline. Same shape as the server's sync table: exams,
// documents and reading places, each a piece of text. "dirty" rows still need to go up: 1 is to be
// sent, 2 was refused by the server (no space, too large) and waits until there is room again, the
// student changes it or asks again.
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:sqlite3/sqlite3.dart';

import '../rules/ask_sample.dart';
import '../rules/exam.dart';
import '../rules/markdown_blocks.dart';
import '../rules/scan.dart';
import '../rules/sync_format.dart';
import 'api.dart';

class StoredDocument {
  const StoredDocument(this.id, this.markdown, this.updatedAt);
  final String id;
  final String markdown;
  final String updatedAt;
  String get title => titleOf(markdown);
  int get minutesToRead => (wordCount(markdown) / 200).ceil().clamp(1, 999);
}

class ReadingPlace {
  const ReadingPlace(this.documentId, this.block, this.updatedAt);
  final String documentId;
  final int block;
  final String updatedAt;
}

/// A photographed page that was not sent yet.
class DraftPage {
  const DraftPage(this.id, this.jpeg);
  final String id;
  final Uint8List jpeg;
}

class LocalStore extends ChangeNotifier {
  LocalStore(this._db) {
    _db.execute('''
      PRAGMA journal_mode = WAL;
      CREATE TABLE IF NOT EXISTS items (
        kind TEXT NOT NULL, id TEXT NOT NULL, updated_at TEXT NOT NULL,
        deleted INTEGER NOT NULL DEFAULT 0, body TEXT, dirty INTEGER NOT NULL DEFAULT 0,
        PRIMARY KEY (kind, id));
      CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS scan_draft (id TEXT PRIMARY KEY, place INTEGER NOT NULL, jpeg BLOB NOT NULL);
    ''');
  }

  factory LocalStore.open(String path) => LocalStore(sqlite3.open(path));
  factory LocalStore.inMemory() => LocalStore(sqlite3.openInMemory());

  final Database _db;

  static String now() => SyncTime.text(DateTime.now().millisecondsSinceEpoch);

  /// For comparing. A row whose time cannot be read counts as the oldest.
  static int _milliseconds(Object? updatedAt) => (updatedAt is String ? SyncTime.milliseconds(updatedAt) : null) ?? SyncTime.earliest;

  /// The time of a change made now. It is always later than the copy it replaces: a phone whose clock
  /// is behind the computer's would otherwise lose what the student just wrote.
  String _timeOfChange(String kind, String id) {
    final now = DateTime.now().millisecondsSinceEpoch;
    final rows = _db.select('SELECT updated_at FROM items WHERE kind = ? AND id = ?', [kind, id]);
    final last = rows.isEmpty ? SyncTime.earliest : _milliseconds(rows.first['updated_at']);
    return SyncTime.text(now > last ? now : last + 1);
  }

  // ---- meta

  String? meta(String key) {
    final rows = _db.select('SELECT value FROM meta WHERE key = ?', [key]);
    return rows.isEmpty ? null : rows.first['value'] as String;
  }

  void setMeta(String key, String value) => _db.execute('INSERT INTO meta (key, value) VALUES (?, ?) ON CONFLICT(key) DO UPDATE SET value = excluded.value', [key, value]);
  void removeMeta(String key) => _db.execute('DELETE FROM meta WHERE key = ?', [key]);

  int get syncedRev => int.tryParse(meta('rev') ?? '') ?? 0;
  set syncedRev(int rev) => setMeta('rev', '$rev');

  /// The number of the synced data this phone has a copy of. Null until the server told it.
  int? get syncedEpoch => int.tryParse(meta('epoch') ?? '');
  set syncedEpoch(int? epoch) => epoch == null ? _db.execute("DELETE FROM meta WHERE key = 'epoch'") : setMeta('epoch', '$epoch');

  // ---- local edits

  bool _isTogether = false;

  /// Several changes as one: all of them are saved or none, and whoever listens hears of it once.
  void together(void Function() work) {
    _together(work);
    _changed();
  }

  void _changed() {
    if (!_isTogether) notifyListeners();
  }

  /// Saves a change of the student and marks it to be sent. What belongs to the sample stays here.
  void put(String kind, String id, String body) {
    _write(kind, id, body, send: !isSample(id));
    _changed();
  }

  /// Saves something that stays on this phone and is never sent.
  void putHere(String kind, String id, String body) {
    _write(kind, id, body, send: false);
    _changed();
  }

  void _write(String kind, String id, String body, {required bool send}) {
    _db.execute('''INSERT INTO items (kind, id, updated_at, deleted, body, dirty) VALUES (?, ?, ?, 0, ?, ?)
                   ON CONFLICT(kind, id) DO UPDATE SET updated_at = excluded.updated_at, deleted = 0, body = excluded.body, dirty = excluded.dirty''', [kind, id, _timeOfChange(kind, id), body, send ? 1 : 0]);
  }

  void remove(String kind, String id) => removeAll(kind, [id]);

  void removeAll(String kind, List<String> ids) {
    _together(() {
      for (final id in ids) {
        if (isSample(id)) {
          // The server never heard of it, so there is nobody to tell that it is gone.
          _db.execute('DELETE FROM items WHERE kind = ? AND id = ?', [kind, id]);
        } else {
          _db.execute('UPDATE items SET deleted = 1, body = NULL, dirty = 1, updated_at = ? WHERE kind = ? AND id = ?', [_timeOfChange(kind, id), kind, id]);
        }
      }
    });
    _changed();
  }

  /// All of [work] or nothing of it, also when Android ends the app in the middle.
  void _together(void Function() work) {
    // Already inside: it belongs to the same change.
    if (_isTogether) return work();
    _isTogether = true;
    try {
      _db.execute('BEGIN');
      try {
        work();
        _db.execute('COMMIT');
      } catch (_) {
        _db.execute('ROLLBACK');
        _undone++;
        rethrow;
      }
    } finally {
      _isTogether = false;
    }
  }

  void putExam(Exam exam) => put('exam', exam.id, jsonEncode(exam.toJson()));
  void putExamHere(Exam exam) => putHere('exam', exam.id, jsonEncode(exam.toJson()));

  // ---- sync

  /// What still has to be sent, at most about [maxBytes] at once: the server takes 1.5 MB in one
  /// request, and scanned pages are a quarter of a MB each.
  List<SyncItem> dirtyItems({int limit = 50, int maxBytes = 800 * 1024}) {
    // The sizes first, so a stack of scanned pages is never read as a whole.
    final sizes = _db.select('SELECT rowid AS place, COALESCE(LENGTH(CAST(body AS BLOB)), 0) AS size FROM items WHERE dirty = 1 LIMIT ?', [limit]);
    final items = <SyncItem>[];
    var bytes = 0;
    for (final row in sizes) {
      bytes += row['size'] as int;
      if (items.isNotEmpty && bytes > maxBytes) break;
      final r = _db.select('SELECT kind, id, updated_at, deleted, body FROM items WHERE rowid = ?', [row['place']]).first;
      items.add(SyncItem(kind: r['kind'] as String, id: r['id'] as String, updatedAt: r['updated_at'] as String, deleted: r['deleted'] == 1, body: r['body'] as String?));
    }
    return items;
  }

  /// After a push: rows the server took stop being dirty, unless they were edited again meanwhile
  /// (their updated_at moved on).
  void markPushed(List<SyncItem> items) => _mark(items, 0);

  /// Rows the server refused (no space, too large) are kept here and not sent again until
  /// [sendRefusedAgain], until the student asks ([sendAgain]), or until the student changes them.
  void markRefused(List<SyncItem> items) => _mark(items, 2);

  void _mark(List<SyncItem> items, int dirty) {
    for (final item in items) {
      _db.execute('UPDATE items SET dirty = ? WHERE kind = ? AND id = ? AND updated_at = ?', [dirty, item.kind, item.id, item.updatedAt]);
    }
  }

  /// The student asks to send refused rows once more.
  void sendAgain(String kind, List<String> ids) {
    for (final id in ids) {
      _db.execute('UPDATE items SET dirty = 1 WHERE kind = ? AND id = ? AND dirty = 2', [kind, id]);
    }
    notifyListeners();
  }

  bool get hasRefused => _db.select('SELECT 1 FROM items WHERE dirty = 2 LIMIT 1').isNotEmpty;

  /// Refused rows are to be sent once more. False when there are none.
  bool sendRefusedAgain() {
    if (!hasRefused) return false;
    _db.execute('UPDATE items SET dirty = 1 WHERE dirty = 2');
    return true;
  }

  /// A change from the server. A local edit that is newer and not yet sent wins; at the very same
  /// millisecond the server's copy stays, so every device ends with the same one. True when
  /// something that was here is gone now, so there is more space in Thambi Cloud.
  bool applyRemote(List<SyncItem> items) {
    if (items.isEmpty) return false;
    var madeRoom = false;
    _together(() {
      for (final item in items) {
        final time = SyncTime.milliseconds(item.updatedAt);
        // Without a time nobody can tell which copy is the newer one.
        if (time == null) continue;
        final local = _db.select('SELECT updated_at, dirty, deleted FROM items WHERE kind = ? AND id = ?', [item.kind, item.id]);
        if (local.isNotEmpty && local.first['dirty'] != 0 && _milliseconds(local.first['updated_at']) > time) continue;
        if (item.deleted && local.isNotEmpty && local.first['deleted'] == 0) madeRoom = true;
        _db.execute('''INSERT INTO items (kind, id, updated_at, deleted, body, dirty) VALUES (?, ?, ?, ?, ?, 0)
                       ON CONFLICT(kind, id) DO UPDATE SET updated_at = excluded.updated_at, deleted = excluded.deleted, body = excluded.body, dirty = 0''',
            [item.kind, item.id, item.updatedAt, item.deleted ? 1 : 0, item.body]);
      }
    });
    notifyListeners();
    return madeRoom;
  }

  // ---- reads

  /// Goes up with every row written or deleted, whoever did it. As long as it stays the same, what
  /// was read before is still right.
  int get changes => (_db.select('SELECT total_changes() AS n').first['n'] as int) + _undone;

  /// SQLite does not count a change that was taken back whole.
  int _undone = 0;

  /// Id and body of everything of one [kind] that is not deleted.
  List<(String, String)> bodies(String kind) => [for (final (id, body, _) in _live(kind)) (id, body)];

  List<(String, String, String)> _live(String kind) => _db
      .select('SELECT id, body, updated_at FROM items WHERE kind = ? AND deleted = 0 AND body IS NOT NULL', [kind])
      .map((r) => (r['id'] as String, r['body'] as String, r['updated_at'] as String))
      .toList();

  /// Exams by date, then time.
  List<Exam> exams() {
    final list = [for (final (id, body, _) in _live('exam')) ?Exam.fromStored(id, body)];
    list.sort((a, b) => '${a.date} ${a.start ?? '99:99'}'.compareTo('${b.date} ${b.start ?? '99:99'}'));
    return list;
  }

  Exam? exam(String id) {
    for (final e in exams()) {
      if (e.id == id) return e;
    }
    return null;
  }

  /// Newest first.
  List<StoredDocument> documents() {
    final list = [for (final (id, body, at) in _live('document')) StoredDocument(id, body, at)];
    list.sort((a, b) => _milliseconds(b.updatedAt).compareTo(_milliseconds(a.updatedAt)));
    return list;
  }

  StoredDocument? document(String id) {
    final rows = _db.select("SELECT body, updated_at FROM items WHERE kind = 'document' AND id = ? AND deleted = 0", [id]);
    return rows.isEmpty || rows.first['body'] == null ? null : StoredDocument(id, rows.first['body'] as String, rows.first['updated_at'] as String);
  }

  ReadingPlace? readingPlace(String documentId) {
    final rows = _db.select("SELECT body, updated_at FROM items WHERE kind = 'reading_pos' AND id = ? AND deleted = 0", [documentId]);
    if (rows.isEmpty) return null;
    final block = RegExp(r'"block"\s*:\s*(\d+)').firstMatch(rows.first['body'] as String? ?? '');
    return block == null ? null : ReadingPlace(documentId, int.parse(block[1]!), rows.first['updated_at'] as String);
  }

  /// The document read most recently and not finished.
  ReadingPlace? lastReading() {
    final places = _live('reading_pos')..sort((a, b) => _milliseconds(b.$3).compareTo(_milliseconds(a.$3)));
    for (final (id, _, _) in places.take(5)) {
      final place = readingPlace(id);
      if (place != null && document(place.documentId) != null) return place;
    }
    return null;
  }

  void setReadingPlace(String documentId, int block) {
    final current = readingPlace(documentId);
    if (current?.block == block) return;
    put('reading_pos', documentId, '{"block":$block}');
  }

  /// Everything that syncs is gone from this phone, with the place where syncing stopped and notes
  /// that were not finished. The student's choices stay, and photographed pages that were never sent.
  void forgetSynced() {
    _db.execute("DELETE FROM items; DELETE FROM meta WHERE key IN ('rev', 'epoch') OR key LIKE 'draft.%';");
    notifyListeners();
  }

  /// The student deleted their synced data on another device, so this phone's copy of it goes too.
  /// What was written here and never sent stays, and so does the sample: they were never in that data.
  void forgetSyncedElsewhere() {
    _together(() {
      _db.execute('DELETE FROM items WHERE (dirty = 0 OR deleted = 1) AND id NOT IN (?, ?) AND id NOT LIKE ?', [...staysOnThisPhone, '$sampleCardStart%']);
      _db.execute("DELETE FROM meta WHERE key IN ('rev', 'epoch')");
    });
    notifyListeners();
  }

  // ---- scanned pages

  /// Pages the student photographed and did not send yet, in their order. They are kept here, so
  /// they are still there when Android closed the app in between.
  List<DraftPage> scanDraft() => [for (final r in _db.select('SELECT id, jpeg FROM scan_draft ORDER BY place, rowid')) DraftPage(r['id'] as String, r['jpeg'] as Uint8List)];

  /// Adds a page at the end. With the [id] of a page that is there, it takes that page's place.
  void putDraftPage(String id, Uint8List jpeg) {
    _db.execute('''INSERT INTO scan_draft (id, place, jpeg) VALUES (?, (SELECT COALESCE(MAX(place), 0) + 1 FROM scan_draft), ?)
                   ON CONFLICT(id) DO UPDATE SET jpeg = excluded.jpeg''', [id, jpeg]);
    notifyListeners();
  }

  void removeDraftPage(String id) {
    _db.execute('DELETE FROM scan_draft WHERE id = ?', [id]);
    notifyListeners();
  }

  void orderDraft(List<String> ids) {
    _together(() {
      for (var i = 0; i < ids.length; i++) {
        _db.execute('UPDATE scan_draft SET place = ? WHERE id = ?', [i + 1, ids[i]]);
      }
    });
    notifyListeners();
  }

  /// The pages are now items to be sent, and the draft is empty. Both or neither, so no scan can be
  /// lost or sent twice.
  void sendScan(List<({String id, String body})> pages) {
    _together(() {
      for (final page in pages) {
        _write(scanKind, page.id, page.body, send: true);
      }
      _db.execute('DELETE FROM scan_draft');
    });
    notifyListeners();
  }

  /// The sent pages the computer has not taken yet, without their pictures.
  List<WaitingScan> scansWaiting() => waitingScans([
        for (final r in _db.select('SELECT id, SUBSTR(body, 1, ?) AS start, updated_at, dirty FROM items WHERE kind = ? AND deleted = 0 AND body IS NOT NULL ORDER BY id', [ScanPage.startCharacters, scanKind]))
          (
            id: r['id'] as String,
            start: r['start'] as String,
            updatedAt: r['updated_at'] as String,
            state: switch (r['dirty']) { 1 => PageState.notSent, 2 => PageState.refused, _ => PageState.sent },
          ),
      ]);

  /// Everything gone (sign out of this phone).
  void wipe() {
    _db.execute('DELETE FROM items; DELETE FROM meta; DELETE FROM scan_draft;');
    notifyListeners();
  }
}
