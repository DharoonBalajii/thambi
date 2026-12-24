// What goes along with a follow-up question. The AI remembers nothing between questions, so the
// last few questions and answers are sent again, and every one of them costs money: at most three,
// at most 4,000 characters together, the newest first. A picture costs the most, and it counts
// toward the student's pictures of the day each time: it goes along with the next two questions
// and is then only mentioned. Pure Dart, unit-tested.
import 'dart:convert';
import 'dart:math';
import 'dart:typed_data';

import 'ask_prompt.dart';

const maxHistoryExchanges = 3;
const maxHistoryCharacters = 4000;

/// A picture goes along with this many follow-up questions.
const _pictureFollowUps = 2;

/// The most pictures the server takes in one request, counting the earlier ones.
const maxPicturesPerRequest = 4;

/// Kept free for an earlier question whose picture still goes along, so that it never arrives
/// without its words.
const _roomForPictureWords = 600;

/// The tags around a text from another app.
const _roomForTags = 40;

/// One question and its answer.
class Exchange {
  const Exchange({required this.question, required this.answer, this.shared = '', this.pictures = const []});
  final String question;
  final String answer;

  /// Text from another app that the question was about.
  final String shared;

  /// The pictures that went with the question, as JPEG files.
  final List<Uint8List> pictures;
}

/// One message of the conversation as it is sent.
class AskTurn {
  const AskTurn.student(this.text, {this.pictures = const []}) : isStudent = true;
  const AskTurn.thambi(this.text)
      : isStudent = false,
        pictures = const [];
  final String text;
  final bool isStudent;
  final List<Uint8List> pictures;

  /// The message in the server's form: only words, or the pictures and then the words.
  Object get content => pictures.isEmpty
      ? text
      : [
          for (final picture in pictures)
            {
              'type': 'image',
              'source': {'type': 'base64', 'media_type': 'image/jpeg', 'data': base64Encode(picture)},
            },
          {'type': 'text', 'text': text},
        ];
}

/// The messages for [question]: what was said [before] that still matters, oldest first, then the
/// question itself. [picturesLeft] is what is left of the day's pictures, when it is known: an
/// earlier picture stays behind rather than keep a question from being answered.
List<AskTurn> turnsFor(String question, {List<Uint8List> pictures = const [], List<Exchange> before = const [], int? picturesLeft}) {
  final newestFirst = [for (final e in before.reversed) if (e.answer.trim().isNotEmpty) e].take(maxHistoryExchanges).toList();
  var pictureRoom = min(maxPicturesPerRequest, picturesLeft ?? maxPicturesPerRequest) - pictures.length;
  var room = maxHistoryCharacters;
  final turns = <AskTurn>[];
  for (var i = 0; i < newestFirst.length; i++) {
    final e = newestFirst[i];
    // The new question is this one's (i + 1)th follow-up.
    final goesAlong = e.pictures.isNotEmpty && i < _pictureFollowUps && e.pictures.length <= pictureRoom;
    if (goesAlong) pictureRoom -= e.pictures.length;
    final olderPicture = i + 1 < _pictureFollowUps && i + 1 < newestFirst.length && newestFirst[i + 1].pictures.isNotEmpty;
    final here = room - (olderPicture ? _roomForPictureWords : 0) - (e.shared.isEmpty ? 0 : _roomForTags);
    if (here < 200) break;
    final words = '${e.pictures.isEmpty || goesAlong ? '' : '${picturesShownEarlier(e.pictures.length)}\n'}${e.question}';
    final said = e.answer.trim();
    final [forWords, forShared, forAnswer] = fairShares([words.length, e.shared.length, said.length], here);
    final asked = questionWith(shortened(words, forWords), shared: shortened(e.shared, forShared));
    final answered = withoutMiddle(said, forAnswer);
    room -= asked.length + answered.length;
    turns.insertAll(0, [AskTurn.student(asked, pictures: goesAlong ? e.pictures : const []), AskTurn.thambi(answered)]);
  }
  return [...turns, AskTurn.student(question, pictures: pictures)];
}

String picturesShownEarlier(int count) => count == 1 ? '(a picture shown earlier)' : '($count pictures shown earlier)';

/// Shares [room] out: every text gets the same, and what a short one does not need goes to the
/// longer ones.
List<int> fairShares(List<int> needs, int room) {
  final shares = List.filled(needs.length, 0);
  final shortestFirst = [for (var i = 0; i < needs.length; i++) i]..sort((a, b) => needs[a].compareTo(needs[b]));
  var left = room, waiting = needs.length;
  for (final i in shortestFirst) {
    shares[i] = min(needs[i], left ~/ waiting);
    left -= shares[i];
    waiting--;
  }
  return shares;
}

const _cutMark = ' ... (shortened)';
const _gapMark = '\n... (a part is left out here) ...\n';

/// At most [max] characters: the start of [text], cut after a whole word.
String shortened(String text, int max) {
  if (text.length <= max) return text;
  final room = max - _cutMark.length;
  if (room <= 0) return '';
  final space = text.lastIndexOf(' ', room);
  return '${text.substring(0, space > room ~/ 2 ? space : room).trimRight()}$_cutMark';
}

/// At most [max] characters: the start and the end of [text]. The next question is often about the
/// last thing that was said, or simply "go on".
String withoutMiddle(String text, int max) {
  if (text.length <= max) return text;
  final room = max - _gapMark.length;
  if (room < 80) return shortened(text, max);
  final tail = room * 2 ~/ 5;
  final head = text.substring(0, room - tail), end = text.substring(text.length - tail);
  final lastSpace = head.lastIndexOf(' '), firstSpace = end.indexOf(' ');
  return '${(lastSpace > 0 ? head.substring(0, lastSpace) : head).trimRight()}$_gapMark${(firstSpace >= 0 ? end.substring(firstSpace) : end).trimLeft()}';
}
