# Thambi on the phone

The Android app that goes with Thambi on Mac and Windows: exams and reminders, today's plan, flashcards, questions with the camera or by voice, and the student's notes. It works from its own copy, so every page opens without a connection.

## Run it

Needs Flutter 3.47 or later (Dart 3.13) and Android Studio.

```bash
flutter pub get
```

```bash
flutter run
```

Notifications for exam reminders need `android/app/google-services.json` from the owner's Firebase project. The file is ignored by git. Without it the app runs and says that reminders are not available in this build.

## Check it

```bash
flutter analyze
```

```bash
flutter test
```

The tests use a stand-in for Thambi Cloud. They never call the real server and cost nothing.

## Where things are

| Folder | What is in it |
|---|---|
| `lib/rules/` | Pure rules with no screens and no Android: exam reading, note blocks, the flashcard schedule, the sync format. The same rules as on the computer, tested against the same files in `Tests/fixtures/` |
| `lib/core/` | The phone's own copy (SQLite), sync, the server, settings, notifications, and `phone_parts.dart`, the Dart side of the Android parts |
| `lib/design/` | Colours, type, spacing and motion (`tokens.dart`), and small shared pieces |
| `lib/features/` | One folder per page |
| `android/app/src/main/kotlin/` | Small Android parts written by hand, one class each: app lock, voice, sharing into Thambi, and the home screen widget |

## Rules worth knowing

- Nothing is sent before the student agrees to the privacy policy, and nothing is synced with the sync switch off (`AppController`).
- The version of the policy is in `lib/rules/policy.dart`. It is the same number as in the Mac and Windows apps: raise all three together.
- A rule that exists on the computer too behaves the same here. Change both, with tests on both.
- Colours come only from `tokens.dart`. Amber is the student, cool blue is Thambi. Every animation has a version for "Remove animations".
