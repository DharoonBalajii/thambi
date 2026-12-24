// How long a written answer should be, and in what shape. Exams at Indian universities mark an
// answer by its length and structure: 2 marks want one crisp definition, 10 marks an introduction,
// headed points, a diagram and a conclusion. The sizes and rules are those of the Mac's
// StudyAnswerFormat.swift. Pure Dart, unit-tested.

enum AnswerFormat {
  normal(0),
  twoMarks(2),
  fiveMarks(5),
  tenMarks(10),
  sixteenMarks(16);

  const AnswerFormat(this.marks);

  /// 0 for a normal answer.
  final int marks;

  /// Read from the settings: the number the Mac saves. Anything else is a normal answer.
  static AnswerFormat fromSaved(String text) {
    final marks = int.tryParse(text);
    return values.firstWhere((f) => f.marks == marks, orElse: () => normal);
  }

  String get saved => '$marks';
  String get title => this == normal ? 'Normal answer' : '$marks marks';
  String get shortTitle => this == normal ? 'Normal' : '$marks marks';

  /// One line about the length, for the student who chooses it.
  String get about => switch (this) {
        normal => 'As long as the question needs.',
        twoMarks => 'A definition and one key point, 40 to 70 words.',
        fiveMarks => 'A definition, points and an example, about 200 words.',
        tenMarks => 'Headed sections, a diagram in words and a conclusion, about 500 words.',
        sixteenMarks => 'The long question: 5 to 7 sections, about 850 words.',
      };

  /// What Thambi is told about the shape of the answer.
  String? get instruction => switch (this) {
        normal => null,
        twoMarks => 'Write this as a 2-mark university exam answer: 40 to 70 words. A precise definition or statement first, then one line with a key point or an example. No headings.',
        fiveMarks => 'Write this as a 5-mark university exam answer: about 150 to 250 words. A one-line definition, then 4 to 6 bullet points with the key terms in bold, one short example, '
            'and a one-line diagram description if a diagram would earn marks ("Diagram: ...").',
        tenMarks => 'Write this as a 10-mark university exam answer: about 400 to 600 words. A short introduction, 3 to 5 headed sections (## headings) each with points, a labelled diagram '
            'described in words ("Diagram: ...") where one earns marks, an example or worked case, advantages or limitations if relevant, and a two-line conclusion.',
        sixteenMarks => 'Write this as a 16-mark university exam answer (the long Part C question): about 700 to 1000 words. Introduction, 5 to 7 headed sections (## headings) with points and '
            'sub-points, one or two labelled diagrams described in words ("Diagram: ..."), a worked example or case study, a comparison or advantages and limitations, and a conclusion.',
      };

  /// Room for each length, so a long answer is not cut off and a short one stays short.
  int get maxTokens => switch (this) { normal => 1200, twoMarks => 300, fiveMarks => 700, tenMarks => 1500, sixteenMarks => 2300 };

  static final _marksInWords = RegExp(r'(?<![\p{L}\p{M}\p{N}_])(\d{1,2})\s*-?\s*(marks?|m)(?![\p{L}\p{M}\p{N}_])', unicode: true);

  /// "for 5 marks", "5-mark answer", "10 marks", "16m". Null when the question names no marks.
  static AnswerFormat? detected(String question) {
    final words = question.toLowerCase();
    // "16m" can be sixteen metres: a bare "m" counts only next to "answer" or "question". The Mac
    // stops at the first match; here the search goes on, so "a 10 m wire ... (5 marks)" is 5 marks.
    final mCounts = words.contains('answer') || words.contains('question');
    for (final match in _marksInWords.allMatches(words)) {
      if (match[2] == 'm' && !mCounts) continue;
      return closest(int.parse(match[1]!));
    }
    return null;
  }

  /// Exams also use 3, 4, 6, 8, 12 and 13 marks: each goes to the nearest shape.
  static AnswerFormat? closest(int marks) => switch (marks) {
        >= 1 && <= 3 => twoMarks,
        >= 4 && <= 7 => fiveMarks,
        >= 8 && <= 13 => tenMarks,
        >= 14 && <= 25 => sixteenMarks,
        _ => null,
      };
}
