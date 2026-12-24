// When a flashcard comes back: FSRS-4.5 with its published default weights, the same schedule as on
// the computer (FSRS in StudyPractice.swift, Fsrs.cs). Each card keeps a stability (days until recall
// falls to 90%) and a difficulty (1 to 10), updated after every review. Reviewing never asks the AI,
// so it is free and works offline. Pure Dart, tested against Tests/fixtures/sync/card-schedule.json.
import 'dart:math';

import 'sync_format.dart';

enum StudyRating {
  again(1, 'Again'),
  hard(2, 'Hard'),
  good(3, 'Good'),
  easy(4, 'Easy');

  const StudyRating(this.value, this.title);
  final int value;
  final String title;
}

abstract final class Fsrs {
  static const _w = [0.4872, 1.4003, 3.7145, 13.8206, 5.1618, 1.2298, 0.8975, 0.031, 1.6474, 0.1367, 1.0461, 2.1072, 0.0793, 0.3246, 1.587, 0.2272, 2.8755];
  static const decay = -0.5;
  static const factor = 19.0 / 81.0;
  static const desiredRetention = 0.9;
  static const maximumIntervalDays = 3 * 365;

  /// A card you got wrong comes back in the same sitting.
  static const relearnDelay = Duration(minutes: 10);

  /// Chance of recalling a card [elapsedDays] after the last review.
  static double retrievability({required double elapsedDays, required double stability}) =>
      stability > 0 ? pow(1 + factor * max(0.0, elapsedDays) / stability, decay).toDouble() : 0;

  /// Days until recall falls to the desired retention. At 90% this equals the stability.
  static double intervalDays(double stability, {double retention = desiredRetention}) => stability / factor * (pow(retention, 1 / decay).toDouble() - 1);

  static double initialStability(StudyRating rating) => _w[rating.value - 1];

  static double initialDifficulty(StudyRating rating) => _clampDifficulty(_w[4] - (rating.value - 3) * _w[5]);

  static double nextDifficulty(double difficulty, StudyRating rating) {
    final changed = difficulty - _w[6] * (rating.value - 3);
    return _clampDifficulty(_w[7] * initialDifficulty(StudyRating.good) + (1 - _w[7]) * changed);
  }

  static double stabilityAfterRecall({required double difficulty, required double stability, required double retrievability, required StudyRating rating}) {
    final hardPenalty = rating == StudyRating.hard ? _w[15] : 1.0;
    final easyBonus = rating == StudyRating.easy ? _w[16] : 1.0;
    return stability * (exp(_w[8]) * (11 - difficulty) * pow(stability, -_w[9]).toDouble() * (exp(_w[10] * (1 - retrievability)) - 1) * hardPenalty * easyBonus + 1);
  }

  static double stabilityAfterForgetting({required double difficulty, required double stability, required double retrievability}) {
    final forgotten = _w[11] * pow(difficulty, -_w[12]).toDouble() * (pow(stability + 1, _w[13]).toDouble() - 1) * exp(_w[14] * (1 - retrievability));
    return min(forgotten, stability);
  }

  static double _clampDifficulty(double difficulty) => min(10.0, max(1.0, difficulty));

  static bool _isFirst(SyncCard card) => card.state == CardState.fresh || card.stability <= 0;

  static double _recall(SyncCard card, int at) {
    final last = card.lastReview;
    return retrievability(elapsedDays: last == null ? 0 : (at - last) / Duration.millisecondsPerDay, stability: card.stability);
  }

  /// The card after one review.
  static SyncCard review(SyncCard card, StudyRating rating, DateTime now) {
    final at = now.millisecondsSinceEpoch;
    final double stability, difficulty;
    if (_isFirst(card)) {
      stability = initialStability(rating);
      difficulty = initialDifficulty(rating);
    } else {
      final recall = _recall(card, at);
      difficulty = nextDifficulty(card.difficulty, rating);
      stability = rating == StudyRating.again
          ? stabilityAfterForgetting(difficulty: card.difficulty, stability: card.stability, retrievability: recall)
          : stabilityAfterRecall(difficulty: card.difficulty, stability: card.stability, retrievability: recall, rating: rating);
    }
    final wasKnown = card.state == CardState.review;
    final isAgain = rating == StudyRating.again;
    return card.scheduled(
      state: !isAgain ? CardState.review : (wasKnown || card.state == CardState.relearning ? CardState.relearning : CardState.learning),
      stability: max(0.1, stability),
      difficulty: difficulty,
      due: at + (isAgain ? relearnDelay.inMilliseconds : scheduledDays(card, rating, now) * Duration.millisecondsPerDay),
      lastReview: at,
      reviews: card.reviews + 1,
      lapses: card.lapses + (isAgain && wasKnown ? 1 : 0),
    );
  }

  /// Whole days until the next review for each answer, kept in order (Hard, then Good, then Easy).
  static int scheduledDays(SyncCard card, StudyRating rating, DateTime now) {
    int raw(StudyRating rating) {
      final stability = _isFirst(card)
          ? initialStability(rating)
          : stabilityAfterRecall(difficulty: card.difficulty, stability: card.stability, retrievability: _recall(card, now.millisecondsSinceEpoch), rating: rating);
      return intervalDays(stability).clamp(1.0, maximumIntervalDays.toDouble()).round();
    }

    final good = raw(StudyRating.good);
    return switch (rating) {
      StudyRating.again => 0,
      StudyRating.hard => min(raw(StudyRating.hard), good),
      StudyRating.good => good,
      StudyRating.easy => max(raw(StudyRating.easy), good + 1),
    };
  }

  /// "10 min", "1 day", "4 days", "3 mo" for the buttons.
  static String label(SyncCard card, StudyRating rating, DateTime now) {
    if (rating == StudyRating.again) return '${relearnDelay.inMinutes} min';
    final days = scheduledDays(card, rating, now);
    if (days < 31) return days == 1 ? '1 day' : '$days days';
    if (days < 365) return '${(days / 30).round()} mo';
    return '${(days / 365).toStringAsFixed(1)} yr';
  }
}
