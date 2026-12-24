// Test data shared by the phone's tests: a student with three upcoming exams, one past exam,
// two notes and a place where they stopped reading. Dates are relative to today so the tests
// never go stale.
import 'dart:convert';

import 'package:intl/intl.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/phone_settings.dart';
import 'package:thambi_phone/rules/policy.dart';

String dayFromToday(int days) => DateFormat('yyyy-MM-dd').format(DateTime.now().add(Duration(days: days)));

/// An empty store of a student who has seen the welcome pages and agreed to the privacy policy.
LocalStore agreedStore() {
  final store = LocalStore.inMemory();
  PhoneSettings(store)
    ..welcomeDone = true
    ..agreedPolicy = currentPolicyVersion;
  return store;
}

const physicsNotes = '''# Physics: motion

Velocity is how fast position changes.

## Equations

- v = u + at
- s = ut + ½at²

| Quantity | Unit |
|---|---|
| Velocity | m/s |
| Acceleration | m/s² |
''';

const chemistryNotes = '''# Chemistry: bonding

Ionic bonds pass electrons from one atom to another.

> Covalent bonds share them.
''';

/// Fills [store] as if a sync had just brought the student's data down.
void loadSampleData(LocalStore store) {
  Map<String, Object> exam(String subject, int inDays, {String? start, String? venue}) => {
        'subject': subject,
        'date': dayFromToday(inDays),
        'start': ?start,
        'venue': ?venue,
      };
  store.put('exam', 'e-physics', jsonEncode(exam('Physics', 3, start: '09:30', venue: 'Hall A')));
  store.put('exam', 'e-chem', jsonEncode(exam('Chemistry', 10, start: '14:00')));
  store.put('exam', 'e-maths', jsonEncode(exam('Mathematics', 21)));
  store.put('exam', 'e-past', jsonEncode(exam('History', -5)));
  store.put('document', 'd-physics', physicsNotes);
  store.put('document', 'd-chem', chemistryNotes);
  store.setReadingPlace('d-physics', 2);
}
