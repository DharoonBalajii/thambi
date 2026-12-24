// The language Thambi answers in. Many students think in Tamil, Hindi or another Indian language
// and study from English books, so by default the answer comes in the language of the question,
// with technical terms in English: that is how exams are written. The names are saved as on the Mac
// (StudyLanguage.swift). Pure Dart, unit-tested.

enum AnswerLanguage {
  sameAsQuestion('Same as my question', 'Your language', 'English', ''),
  english('English', 'English', 'English', 'en-IN'),
  tamil('Tamil (தமிழ்)', 'Tamil', 'Tamil, in Tamil script', 'ta-IN'),
  hindi('Hindi (हिन्दी)', 'Hindi', 'Hindi, in Devanagari script', 'hi-IN'),
  telugu('Telugu (తెలుగు)', 'Telugu', 'Telugu, in Telugu script', 'te-IN'),
  kannada('Kannada (ಕನ್ನಡ)', 'Kannada', 'Kannada, in Kannada script', 'kn-IN'),
  malayalam('Malayalam (മലയാളം)', 'Malayalam', 'Malayalam, in Malayalam script', 'ml-IN'),
  bengali('Bengali (বাংলা)', 'Bengali', 'Bengali, in Bengali script', 'bn-IN'),
  marathi('Marathi (मराठी)', 'Marathi', 'Marathi, in Devanagari script', 'mr-IN'),
  tanglish('Tamil and English mixed', 'Tamil and English', 'Tanglish: everyday Tamil written in English letters, mixed with English the way Chennai college students talk', 'ta-IN'),
  hinglish('Hindi and English mixed', 'Hindi and English', 'Hinglish: everyday Hindi written in English letters, mixed with English the way college students talk', 'hi-IN');

  const AnswerLanguage(this.title, this.shortTitle, this._inPrompt, this.speechTag);

  /// In the list the student chooses from.
  final String title;

  /// In the quiet line above the question ("Tamil, 5 marks").
  final String shortTitle;
  final String _inPrompt;

  /// What the phone listens for when the question is asked out loud. Empty: the phone's own language.
  final String speechTag;

  /// Read from the settings. Anything unknown means the language of the question.
  static AnswerLanguage fromSaved(String text) => values.firstWhere((l) => l.name == text, orElse: () => sameAsQuestion);

  /// Sent with the question. [answeringStudent] is false for things Thambi makes by itself, where
  /// there is no question whose language could be followed.
  String instruction({bool answeringStudent = true}) => switch (this) {
        sameAsQuestion => answeringStudent
            ? 'Reply in the language and script the student wrote in (Tamil, Hindi, Tanglish, English or any other). Keep technical terms in English, the way exams write them.'
            : '',
        english => 'Reply in English.',
        _ => 'Write in $_inPrompt. Keep technical terms, formulas and code in English, with the English term in brackets the first time if you translate it.',
      };

  /// How much more room an answer needs than in English: the AI spells Indian scripts out in many
  /// small pieces, and a Tamil answer with English room stops in the middle of a sentence.
  double roomFor(String question) => switch (this) {
        english => 1.0,
        tanglish || hinglish => 1.5,
        sameAsQuestion => isMostlyIndianScript(question) ? 2.0 : 1.0,
        _ => 2.0,
      };

  /// True when the text is mostly in an Indian script (Devanagari to Malayalam, U+0900 to U+0D7F).
  static bool isMostlyIndianScript(String text) {
    var indian = 0, latin = 0;
    for (final rune in text.runes) {
      if (rune >= 0x0900 && rune <= 0x0D7F) {
        indian++;
      } else if ((rune >= 65 && rune <= 90) || (rune >= 97 && rune <= 122)) {
        latin++;
      }
    }
    return indian >= 3 && indian > latin;
  }
}
