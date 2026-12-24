// "Report this answer": tells the owner that an answer of the AI was wrong or harmful, without
// leaving the app. Google Play asks this of every app whose answers an AI writes. What is sent is
// exactly what the page says: the reason, the note, the question, the answer and the app's version.
// Never a picture, a text from another app, or a name. The words and the limits are the server's
// (reports.js). Pure Dart, unit-tested.
import 'ask_history.dart' show shortened;

/// The version in pubspec.yaml (a test compares them).
const appVersion = '0.1.0';

enum ReportReason {
  wrong('wrong', 'It is wrong'),
  harmful('harmful', 'It is offensive or harmful'),
  notMyMaterials('not_my_materials', 'It is not from my materials'),
  other('other', 'Something else');

  const ReportReason(this.sent, this.title);

  /// The word the server gets.
  final String sent;
  final String title;
}

const maxReportNote = 1000;
const _maxQuestion = 4000;
const _maxAnswer = 16000;

/// What happens to a report, for the student who is about to send one.
const reportExplained = 'Sent to the owner of Thambi: the reason, your note, the question, the answer and the version of this app. No picture goes along, and the owner does not see your name. '
    'A report is kept for up to 90 days. Deleting your account deletes your reports too.';

Map<String, String> reportBody({required ReportReason reason, required String note, required String question, required String answer}) => {
      'reason': reason.sent,
      'note': shortened(note.trim(), maxReportNote),
      'question': shortened(question.trim(), _maxQuestion),
      'answer': shortened(answer.trim(), _maxAnswer),
      'app': 'android',
      'version': appVersion,
    };
