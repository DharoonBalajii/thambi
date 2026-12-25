# Phone: how to test it in Android Studio

This is your list for the phone app in `mobile/`. It was written on a Mac without Flutter or the Android tools, so **nothing here has been compiled or run yet**. Expect a few build errors first; section 3 says how to deal with them.

## 1. Once, before you start

- Android Studio with the **Flutter** plugin (Settings, Plugins, search for Flutter; it brings Dart with it).
- Flutter 3.47 or later. Check with:

```bash
flutter --version
```

- In Android Studio, Settings, Languages & Frameworks, Android SDK: tick **Android API 37** and press Apply.
- Check that nothing is missing:

```bash
flutter doctor
```

- A phone with Android 10 or later and USB debugging on, or an emulator (Device Manager, a Pixel with API 36 or 37 and Google Play). Fingerprint lock, camera, reading aloud and the microphone are best tried on a real phone.
- Only for exam reminders: `google-services.json` from your Firebase project, in `mobile/android/app/`. Git ignores it. Without it the app runs and says that reminders are not available in this build.

## 2. Get the code

The first time:

```bash
git clone https://github.com/DharoonBalajii/thambi.git
```

```bash
cd thambi
```

```bash
git switch left-to-build
```

Then in Android Studio choose Open and pick the **`mobile`** folder inside `thambi` (not `thambi` itself).

## 3. Build it and run the tests

In Android Studio's Terminal, which opens in `mobile`:

```bash
flutter pub get
```

```bash
flutter analyze
```

```bash
flutter test
```

`analyze` lists every mistake in the Dart code at once; fix those first, from the top. The tests use a stand-in for Thambi Cloud, so they cost nothing.

Then press Run. The first build takes several minutes, and this is when mistakes in the Android (Kotlin) parts show up, in the Build window.

**If it stops with errors:** open Claude Code in the `thambi` folder and say:

> Follow phone-to-test.md, section 3. Fix what `flutter analyze` and the Android build report with the smallest change that is clearly right, run the tests, and commit each fix.

## 4. Before the checks

- The app talks to your live server. Questions cost a little, and each uses one of the day's 50. The whole list needs about 25. Steps marked **(asks)** use one or more.
- Flashcards, plans and scans travel between the phone and the computer only once the **new version of the server** is running (its README says how, under "Deploying this version"). Everything else works with the server as it is today. Steps marked **(new server)** need it.

## 5. The checks

Each line says what to do, then what should happen. Tick what works. For anything else, write one line under it: what you did, what you saw. Section 6 says what to do with that list.

Use a real phone if you can, with a test account, not your friends'.

### First start and signing in
- [ ] Open Thambi for the first time. **Three welcome pages, then "Before you start".** Nothing can be asked or signed in to before you agree.
- [ ] Tap "Read the privacy policy", then go back. **The whole text opens inside the app.**
- [ ] On the computer: Settings, Connect phone. On the phone: "Scan the code". **Thambi explains the camera first, then Android asks.**
- [ ] Sign out, scan again and refuse the camera. **You can type the code, or open Android's settings.**
- [ ] Sign out, then "Sign in with a Thambi account". **The browser opens and you come back signed in.** Try this one with care: Android may put Thambi to sleep while the browser is in front.
- [ ] Move between pages. **Pages slide or fade.** If they just jump, note it: the page package and this Flutter version may not fit together.

### Today and the sample
- [ ] Before connecting a computer, tap "Try it with a sample". **One note and one exam appear, marked as a sample.** "Remove the sample" takes both away. They never reach the computer.

### Ask
- [ ] **(asks)** Type a question. **The words appear as they are written.** Tap Stop halfway: what is written stays.
- [ ] **(asks)** Ask "give an example" straight after. **It is about the question before.**
- [ ] **(asks)** Hold the microphone, speak, let go. **Your words land in the field.** The first time, Thambi says who turns speech into text and asks.
- [ ] **(asks)** Photograph a page of notes and ask "mark the most important line". **Marks are drawn over the photo in the right place.** Tap the photo: large, with pinch to zoom. "Hide the marks" works.
- [ ] **(asks)** The same with a photo taken with the phone sideways. **The picture is upright and the marks still fit.**
- [ ] **(asks)** Choose Tamil or Hindi and "5 marks" under "How Thambi answers". **The answer follows both.**
- [ ] Tap Listen on an English and a Tamil answer. **Play, pause, back, forward and speed work.** Without a voice for the language, a sentence says how to add one.
- [ ] More, "Save as a note". **It is in Notes.**
- [ ] **(new server)** More, "Report this answer". **"Report sent. Thank you."**
- [ ] **(asks)** Airplane mode on, ask something. **Your question stays in the field and nothing is counted.** Turn it off and send.

### Share into Thambi
- [ ] From another app share a text, then a picture, then a PDF, to Thambi. **You see it first; nothing is asked until you press send.**

### Notes
- [ ] Write a note with a heading, a list and bold. Leave the app from the recent apps list before saving, open it again. **The draft is offered.**
- [ ] Search for a word in the middle of a long note, also in Tamil. **The note opens at that place.**
- [ ] Change the same note on the phone and the computer before syncing. **Both texts are kept, one as a copy.**
- [ ] **(asks, uses several)** "Write for me" with a short topic.
- [ ] Export a note as PDF and as Word, and open both files. **Headings and Tamil letters are right.**
- [ ] **(asks)** In a note: "Ask about this note". **The answer comes from the note.**

### Practice, quiz and plan
- [ ] **(new server)** Cards made on the computer show up under Practice. In airplane mode review a few, undo one, delete one, choose Again on one. **Everything works offline.** Back online, the computer has the same answers and the same streak.
- [ ] **(asks)** "Quiz me on this" in a note; miss two questions. **The two become flashcards.** A very short note says it is too short.
- [ ] **(new server)** Tick a task of the exam plan on the phone, then one on the computer. **Each shows up on the other side.** Take a tick back.
- [ ] Focus timer, 15 minutes, close Thambi. **A notification comes, perhaps a few minutes late, and the minutes are counted once.**

### Exams and reminders
- [ ] **(asks)** Add exams from one to three screenshots of a timetable. **You check the list before it is saved.** Two papers on one day, such as "Physics (Theory)" and "Physics (Practical)", stay two exams.
- [ ] Add one exam by hand, paste a syllabus list, tick a topic, and use "Add to calendar".
- [ ] Settings, "Remind me to study", with a time a few minutes ahead. **The reminder comes at about that time on your clock.** Tap it: Practice opens.
- [ ] Restart the phone and wait for the next one. **It still comes.** Sign out: **none comes after that.**
- [ ] With Firebase set up: turn exam reminders on. **They say only that an exam is close**, unless you turn on "Show the subject in reminders".

### Scans and the computer
- [ ] **(new server)** Scan three pages into the library, one of them sideways. **They arrive on the computer as one PDF, all upright.** Close Thambi in the middle of a scan: **the pages are still there.**
- [ ] Turn sync off and look at Scan. **It says that pages cannot reach the computer, and offers to turn sync on.**

### Home screen widget
- [ ] Add it from Settings and by hand. **It shows the days to the next exam and the cards due.** Look at it with the largest letters, in dark mode and with a long subject. With the app lock on, it must not show the subject.

### Privacy
- [ ] Turn on App lock. Close and open Thambi; leave it for a minute; look at the recent apps list. **It asks for your fingerprint or PIN, and the list does not show your notes.**
- [ ] Open "What leaves this phone". **Every switch works, and today's numbers match what you did.**
- [ ] "Delete synced data". **The phone is empty. Everything on the computer is still there.**
- [ ] **(new server)** With a test account only: "Delete my account". **It wants the word `delete` first, and signs you out.**

### How it looks and reads
- [ ] Dark mode, the largest letters, and the phone held sideways, on Today, Ask, Notes and Practice. **Nothing is cut off.**
- [ ] Android's "Remove animations" on. **Marks and pages appear at once.**
- [ ] TalkBack on: go through Ask and a flashcard. **Every button says what it does.**

## 6. If something is wrong

Fix it on the PC, in the same folder, with Claude Code. Say what you did and what you saw:

> In phone-to-test.md these checks failed: … Find the cause, fix it with a test, run `flutter analyze` and `flutter test`, and commit.

`AGENTS.md` has the rules of the project, and Claude Code reads it by itself. Two of them matter most here: a rule that the computer has too must be changed on both sides, and colours come only from `tokens.dart`.

## 7. Before the first real release

The debug build that Run makes is not the one students get. Do this once near the end:

1. **Make your signing key.** Keep the file and its passwords in two safe places, never in the project's history.

```bash
keytool -genkey -v -keystore ~/upload-keystore.jks -keyalg RSA -storetype JKS -keysize 2048 -validity 10000 -alias upload
```

2. **Tell the build about it.** Make `mobile/android/key.properties` with these four lines. Git ignores the file.

```
storePassword=…
keyPassword=…
keyAlias=upload
storeFile=<whole path of upload-keystore.jks>
```

3. **Build and install the release version.**

```bash
flutter build apk --release
```

```bash
flutter install --release
```

4. **Try these again in that build**, because unused code is removed from it: signing in, the code scanner, a study reminder with its icon, a restart of the phone, the widget, PDF and Word export, and sharing into Thambi.
5. For Google Play, build the bundle and turn on **Play App Signing** at the first upload. Then a lost upload key can be replaced.

```bash
flutter build appbundle
```

In Play's form about AI: answers can be reported inside the app, from the More menu under every answer.
