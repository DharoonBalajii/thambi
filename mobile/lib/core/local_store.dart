// The phone's own copy of everything (one SQLite file in the app's private folder), so every
// screen opens at once and works offline. Same shape as the server's sync table: exams,
// documents and reading places, each a piece of text. "dirty" rows still need to go up.
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:sqlite3/sqlite3.dart';

import '../rules/exam.dart';
import '../rules/markdown_blocks.dart';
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

class LocalStore extends ChangeNotifier {
  LocalStore(this._db) {
    _db.execute('''
      PRAGMA journal_mode = WAL;
      CREATE TABLE IF NOT EXISTS items (
        kind TEXT NOT NULL, id TEXT NOT NULL, updated_at TEXT NOT NULL,
        deleted INTEGER NOT NULL DEFAULT 0, body TEXT, dirty INTEGER NOT NULL DEFAULT 0,
        PRIMARY KEY (kind, id));
      CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
    ''');
  }

  factory LocalStore.open(String path) => LocalStore(sqlite3.open(path));
  factory LocalStore.inMemory() => LocalStore(sqlite3.openInMemory());

  final Database _db;

  static String now() => DateTime.now().toUtc().toIso8601String();

  // ---- meta

  String? meta(String key) {
    final rows = _db.select('SELECT value FROM meta WHERE key = ?', [key]);
    return rows.isEmpty ? null : rows.first['value'] as String;
  }

  void setMeta(String key, String value) => _db.execute('INSERT INTO meta (key, value) VALUES (?, ?) ON CONFLICT(key) DO UPDATE SET value = excluded.value', [key, value]);

  int get syncedRev => int.tryParse(meta('rev') ?? '') ?? 0;
  set syncedRev(int rev) => setMeta('rev', '$rev');

  // ---- local edits

  void put(String kind, String id, String body) {
    _db.execute('''INSERT INTO items (kind, id, updated_at, deleted, body, dirty) VALUES (?, ?, ?, 0, ?, 1)
                   ON CONFLICT(kind, id) DO UPDATE SET updated_at = excluded.updated_at, deleted = 0, body = excluded.body, dirty = 1''', [kind, id, now(), body]);
    notifyListeners();
  }

  void remove(String kind, String id) {
    _db.execute('UPDATE items SET deleted = 1, body = NULL, dirty = 1, updated_at = ? WHERE kind = ? AND id = ?', [now(), kind, id]);
    notifyListeners();
  }

  void putExam(Exam exam) => put('exam', exam.id, jsonEncode(exam.toJson()));

  // ---- sync

  List<SyncItem> dirtyItems({int limit = 50}) => _db
      .select('SELECT kind, id, updated_at, deleted, body FROM items WHERE dirty = 1 LIMIT ?', [limit])
      .map((r) => SyncItem(kind: r['kind'] as String, id: r['id'] as String, updatedAt: r['updated_at'] as String, deleted: r['deleted'] == 1, body: r['body'] as String?))
      .toList();

  /// After a push: rows the server took, or refused for good, stop being dirty, unless they were
  /// edited again meanwhile (their updated_at moved on).
  void markPushed(List<SyncItem> items) {
    for (final item in items) {
      _db.execute('UPDATE items SET dirty = 0 WHERE kind = ? AND id = ? AND updated_at = ?', [item.kind, item.id, item.updatedAt]);
    }
  }

  /// A change from the server. A local edit that is newer and not yet sent wins.
  void applyRemote(List<SyncItem> items) {
    if (items.isEmpty) return;
    _db.execute('BEGIN');
    try {
      for (final item in items) {
        final local = _db.select('SELECT updated_at, dirty FROM items WHERE kind = ? AND id = ?', [item.kind, item.id]);
        if (local.isNotEmpty && local.first['dirty'] == 1 && (local.first['updated_at'] as String).compareTo(item.updatedAt) > 0) continue;
        _db.execute('''INSERT INTO items (kind, id, updated_at, deleted, body, dirty) VALUES (?, ?, ?, ?, ?, 0)
                       ON CONFLICT(kind, id) DO UPDATE SET updated_at = excluded.updated_at, deleted = excluded.deleted, body = excluded.body, dirty = 0''',
            [item.kind, item.id, item.updatedAt, item.deleted ? 1 : 0, item.body]);
      }
      _db.execute('COMMIT');
    } catch (_) {
      _db.execute('ROLLBACK');
      rethrow;
    }
    notifyListeners();
  }

  // ---- reads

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
    list.sort((a, b) => b.updatedAt.compareTo(a.updatedAt));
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
    final rows = _db.select("SELECT id FROM items WHERE kind = 'reading_pos' AND deleted = 0 ORDER BY updated_at DESC LIMIT 5");
    for (final row in rows) {
      final place = readingPlace(row['id'] as String);
      if (place != null && document(place.documentId) != null) return place;
    }
    return null;
  }

  void setReadingPlace(String documentId, int block) {
    final current = readingPlace(documentId);
    if (current?.block == block) return;
    put('reading_pos', documentId, '{"block":$block}');
  }

  /// Everything gone (sign out of this phone).
  void wipe() {
    _db.execute('DELETE FROM items; DELETE FROM meta;');
    notifyListeners();
  }
}
