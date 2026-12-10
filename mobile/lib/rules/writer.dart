// "Write for me": Thambi writes a whole document from a topic. First a short outline, then one
// streamed answer per section, so a long document never hits the answer-length cap and the
// student can stop after any section. Also reads Anthropic-style server-sent events into text.
// Pure Dart, unit-tested.
import 'dart:convert';

import 'exam.dart' show cleanText;

enum DocLength { short, medium, long }

extension DocLengthInfo on DocLength {
  int get sections => switch (this) { DocLength.short => 3, DocLength.medium => 5, DocLength.long => 8 };
  int get wordsPerSection => switch (this) { DocLength.short => 150, DocLength.medium => 220, DocLength.long => 280 };
  String get label => switch (this) { DocLength.short => 'Short', DocLength.medium => 'Medium', DocLength.long => 'Long' };
  /// Output tokens to ask for per section: about 1.6 tokens a word, with room to finish.
  int get maxTokens => (wordsPerSection * 1.6 + 200).round().clamp(300, 1500);
}

class Outline {
  const Outline(this.title, this.sections);
  final String title;
  final List<String> sections;
}

const writerSystem = 'You are Thambi, a study buddy writing clear study notes for a student. '
    'Write in plain Markdown: short paragraphs, bullet lists and tables where they help, **bold** for key terms. '
    'Be accurate; if something is uncertain, say so briefly. Never add a preamble or closing remarks.';

String outlinePrompt(String topic, DocLength length, {String? subject}) {
  final about = cleanText(topic, 300);
  final course = subject == null ? '' : ' for the subject ${cleanText(subject, 80)}';
  return 'Plan study notes about: $about$course.\n'
      'Reply with only an outline in Markdown: one line "# Title", then exactly ${length.sections} lines "## Section heading", in teaching order. Nothing else.';
}

/// The title and section headings from the outline reply. Falls back to the topic as title and
/// trims or keeps whatever number of sections came back (at least 1, at most [max]).
Outline parseOutline(String reply, String topic, {int max = 8}) {
  String? title;
  final sections = <String>[];
  for (final raw in const LineSplitter().convert(reply)) {
    final line = raw.trim();
    if (line.startsWith('## ')) {
      final heading = cleanText(line.substring(3).replaceAll(RegExp(r'^\d+[.)]\s*'), ''), 100);
      if (heading.isNotEmpty && sections.length < max) sections.add(heading);
    } else if (line.startsWith('# ') && title == null) {
      title = cleanText(line.substring(2), 120);
    } else if (RegExp(r'^(\d+[.)]|[-*])\s+').hasMatch(line) && sections.length < max) {
      // A numbered or bulleted outline instead of ## lines.
      final heading = cleanText(line.replaceFirst(RegExp(r'^(\d+[.)]|[-*])\s+'), ''), 100);
      if (heading.isNotEmpty) sections.add(heading);
    }
  }
  final fallbackTitle = cleanText(topic, 120);
  return Outline(title?.isNotEmpty == true ? title! : (fallbackTitle.isEmpty ? 'Notes' : fallbackTitle), sections.isEmpty ? ['Overview'] : sections);
}

String sectionPrompt(Outline outline, int index, DocLength length, {String previousTail = ''}) {
  final plan = [for (var i = 0; i < outline.sections.length; i++) '${i + 1}. ${outline.sections[i]}'].join('\n');
  final tail = previousTail.trim().isEmpty ? '' : '\nThe previous section ended with:\n"""\n$previousTail\n"""\n';
  return 'Notes title: ${outline.title}\nOutline:\n$plan\n$tail\n'
      'Write section ${index + 1} only: "${outline.sections[index]}". About ${length.wordsPerSection} words. '
      'Start with the line "## ${outline.sections[index]}". Do not repeat earlier sections or write later ones.';
}

/// The last ~[chars] characters of the text so far, so the next section flows on.
String tailOf(String text, {int chars = 400}) => text.length <= chars ? text : text.substring(text.length - chars);

/// Reads server-sent events (Anthropic Messages streaming) chunk by chunk and gives back the
/// text as it arrives. Errors in the stream become [StreamError].
class SseTextReader {
  String _pending = '';
  String? stopReason;

  /// Feed decoded text; returns the new text pieces in order.
  List<String> add(String chunk) {
    _pending += chunk;
    final out = <String>[];
    int newline;
    while ((newline = _pending.indexOf('\n')) >= 0) {
      final line = _pending.substring(0, newline).trim();
      _pending = _pending.substring(newline + 1);
      if (!line.startsWith('data:')) continue;
      final data = line.substring(5).trim();
      if (data.isEmpty || data == '[DONE]') continue;
      Object? event;
      try {
        event = jsonDecode(data);
      } catch (_) {
        continue;
      }
      if (event is! Map) continue;
      final type = event['type'];
      if (type == 'content_block_delta') {
        final delta = event['delta'];
        if (delta is Map && delta['type'] == 'text_delta' && delta['text'] is String) out.add(delta['text'] as String);
      } else if (type == 'message_delta') {
        final delta = event['delta'];
        if (delta is Map && delta['stop_reason'] is String) stopReason = delta['stop_reason'] as String;
      } else if (type == 'error') {
        final error = event['error'];
        throw StreamError(error is Map && error['message'] is String ? error['message'] as String : 'The answer stopped.');
      }
    }
    if (_pending.length > 1000000) _pending = '';
    return out;
  }
}

class StreamError implements Exception {
  StreamError(this.message);
  final String message;
  @override
  String toString() => message;
}

/// Splits streamed text into whole words for the fade-in, keeping the unfinished last word back.
/// Returns (words ready to show, text still pending).
(List<String>, String) splitWords(String pending) {
  final match = RegExp(r'\s*\S+\s+').allMatches(pending).toList();
  if (match.isEmpty) return (const [], pending);
  final words = match.map((m) => m[0]!).toList();
  return (words, pending.substring(match.last.end));
}
