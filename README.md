

# Thambi 

*Thambi* (தம்பி) is Tamil for "little brother", the one who sits next to you during exam prep and actually explains the slide instead of just staring at it with you.

It lives in your Mac's menu bar and in its own study window, where it answers from your own notes and textbooks. In the menu bar you hold a key, ask a question out loud, and it:

- 👀 **looks at your screen** (only when you ask, never in the background)
- 🗣️ **answers out loud** in a voice that runs entirely on your Mac
- 👉 **points at stuff** with an arrow, right as it says "...and *this* box here is the security association"

Basically a TA who never sighs when you ask the same question twice.

## Launch video

[![Watch the Thambi launch video](docs/media/launch-video-poster.jpg)](https://github.com/DharoonBalajii/thambi/raw/main/docs/media/thambi-launch.mp4)

Hold Control + Option, and Thambi reads your slide, draws on it and explains it in 3D from your own notes. Click the picture to play the 60 second film.

---

## How it feels

1. Open your lecture slides at 1 a.m.
2. Hold **Control + Option**, say *"explain this slide simply"*.
3. Let go. Thambi reads the slide, starts talking within a couple of seconds, and the arrow hops from the title to the diagram to the takeaway box as it explains each one.

Ask *"show me the ESP box and the IKE box"* and it points at both, in order. And yes, it says "E S P", not "esp". Every abbreviation gets spelled out letter by letter, because "ike" is not a word and we all deserve better.

## Everyday controls

Click the menu bar icon and it's all in one small panel.

| Want to... | Do this |
|---|---|
| Ask without talking (library, class) | Press **Control + Option + T** and type |
| Shut it up | Press **Escape**, or the **Stop** button |
| Hear it again | Say *"say that again"*, *"slower"* or *"repeat the last part"*. Free, like sums (*"what is 12 times 8"*) and *"start a focus timer"*: your Mac answers those itself |
| Close its eyes | Switch off **Thambi can see my screen** in the panel, for an hour or until you turn it on. Its eyes close in the menu bar, and it still answers from your words |
| Send nothing anywhere | **Private mode** in the panel's Privacy section closes every outside connection until you switch it off |
| Slow it down or speed it up | **Voice speed**, 0.5x to 1.5x. Pitch stays the same |
| Read along | Turn on **Captions**. The sentence being spoken shows at the bottom of the screen |
| Change the talk keys | **Talk shortcut** |
| Make spoken questions free | **Voice > Hear questions > On this Mac**. Speech is turned into text on your Mac instead of the cloud service |
| Get notes or a comparison table | Say *"write down..."*. A notes box opens when the voice finishes, with a Copy button. Tables paste straight into Sheets or Excel |
| Be walked through something | Say *"walk me through it step by step"*. Up to 15 steps, one arrow per step |
| Teach it your taste | Say *"remember, keep answers short"*. Say *"forget..."* to undo. **Memory > Edit** opens the file |
| Type in any app by voice | Hold **Option + Command** and speak. The words land where your cursor is. Speech becomes text on your Mac, nothing is uploaded |
| Get names spelled right | Thambi keeps a **Dictionary** of your course terms. **Voice > Dictionary > Edit** opens the file |
| Cut it off mid-sentence | Turn on **Interrupt by talking** and just start speaking (experimental) |
| Reply to an email | Say *"draft a reply to this"*. The draft opens in the notes box |
| Ask about a whole PDF | Open the PDF and say *"summarise this PDF"*. It reads the text of every page, not just what's on screen |
| Point at what you mean | Hold the talk keys and drag the mouse to circle or underline it, then ask *"what is this?"*. Nothing underneath is clicked (**Draw while talking**) |
| See it as a picture | Say *"draw..."*, *"plot..."* or *"show me ... in 3D"*. A drawing box opens: flow charts, trees, message sequences, graphs of functions, and 3D shapes you can turn with the mouse. **Copy** or **Save** it as an image |

## Your study library

Thambi is a full Mac app now: a study window with a Dock icon, plus the buddy in the menu bar. Open the window from the Dock, with **⌘0**, or from the panel's **Study window** button.

- **Library.** Add PDFs, Word files, PowerPoint slides, photos of your notes and text files, sorted by subject. Drop a folder and its name becomes the subject. Scanned pages and photos are read with the Mac's own text recognition. Originals are never moved or uploaded; Thambi keeps their text in `~/Library/Application Support/Thambi/Library`.
- **Ask.** Type a question and the answer comes from your materials, with numbered sources. Open a source to read the exact passage and jump to the file. Pick a subject to search only that one. Voice questions use your library too when it clearly has the answer.
- **Notes.** Your own Markdown notes, plus answers you save. Notes are searched like any other material. Save one as a PDF, formulas and Tamil included.
- **Concept map.** One question draws a subject as a map, part by part. Opening it again is free.
- **Spoken revision.** Thambi writes a short revision of a file and reads it to you, with pause, back and next. In English for now.
- **Export.** Your flashcards for Anki or as a spreadsheet.
- **Friends.** Two ways, chosen at the top of the Friends page. **Online**: add friends anywhere by their friend code, see who is online right now, and chat. Messages are text only and encrypted end to end on your Mac (X25519 and ChaCha20-Poly1305 with Apple CryptoKit), so the Thambi server passes them on but can't read them; compare the 12-digit safety code with a friend to be sure nobody is in the middle, and hide your online status if you like. **Same Wi-Fi**: no server at all, with study status, focus sessions together and sharing notes, flashcards and 3D models.
- **Keep a subject in memory.** Switch it on in the subject's Library page (or right-click the subject). Every question about that subject then carries the whole subject, up to about 15,000 tokens, in a block cached for an hour, so answers know all of it, not just the matching passages.

Finding passages is free and stays on your Mac: words are matched with a standard keyword score and meaning with Apple's on-device sentence model. Only the few passages that answer your question are sent with it.

### Study modes

Pick one at the bottom of the window. It applies to the window, the panel and voice.

| Mode | Thambi can |
|---|---|
| **Read** | Read your materials and screen, and explain. Never saves, types or clicks for you. |
| **Write** (default) | Everything: save notes, draft text and type for you. |
| **Restricted** | Answer only from your materials, with sources. No outside knowledge, no finished assignment answers, no typing or clicking. Good for honest exam prep. |

## Drawings

Ask for a picture and Thambi draws one: "draw a flowchart of binary search", "draw the TCP handshake", "plot sin x and cos x and mark where they cross", "show me a water molecule in 3D", "draw the surface x squared minus y squared".

Longer drawings build up part by part as Thambi explains them. Ask for a heart, a cell, an engine, DNA, an atom, the solar system, a pendulum, a wave, gears, a bar magnet, a flower or the lungs and you get a ready-made 3D model with its parts labelled (the engine runs, the pendulum swings, the lungs breathe). These models are simple teaching sketches drawn in code, not anatomical scans. 

### Marks on your screen

Say *"highlight the most important line"*, *"number the steps"* or *"tick what is right"* and Thambi draws on your own screen while it talks: a highlighter band, boxes, circles, arrows, numbers, brackets, a spotlight, ticks and crosses. Each one is drawn live, blinks softly twice and then stays still. In **Highlighting** in the panel you choose the colour, clean or hand-drawn lines, and how long marks stay: seven seconds, until the next question, or until you clear them (**Control + Option + X**, Escape, or the small Clear button). **Save as picture** keeps the marked page in your notes.

You can mark the screen too. While you hold the talk keys, drag the mouse to circle or underline what you mean, then say *"what is this?"*. Your mark goes with the screenshot, and nothing underneath is clicked. A rough circle becomes a clean one, Shift draws a straight line, and Escape takes the last stroke back. Turn it off in the menu bar panel with **Draw while talking**.

The AI never makes an image. It writes a few short lines describing the picture and your Mac draws it, which is why a drawing adds about one paisa (₹0.005 to ₹0.015) to a question. Where curves cross, where they hit zero and where they peak are calculated on your Mac, not guessed by the AI.

What's next is in [ROADMAP.md](ROADMAP.md). Ideas for drawings, 3D models and further cost cuts are in [futureimplementations.md](futureimplementations.md).

## What's under the hood

| Thambi's job | How it pulls it off |
|---|---|
| Hearing you | Push-to-talk. The mic starts the instant you press the keys, so your first words never get eaten. Transcription by AssemblyAI through Thambi Cloud, so you need no key (or Apple's on-device speech if you'd rather nothing leave your Mac). |
| Seeing | A screenshot of the screens your question is about, only when you ask, and never while **Thambi can see my screen** is off. |
| Thinking | An AI model reached through Thambi Cloud, the Thambi server. The server's owner chooses it: **Claude Haiku** for everything at the moment. |
| Talking | Kyutai's Pocket TTS, running inside the app on your Mac's CPU, sentence by sentence with natural pauses. The voice copies a short CC0 recording from Kyutai's voice-donation project. Falls back to the macOS voice until the model has downloaded. |
| Pointing | Arrows fire exactly when the voice reaches the sentence about that thing. They're placed by scanning the screenshot for empty space, so they don't cover the text you're trying to read. Moving your mouse doesn't interrupt them. |

## Cheap. Like, really cheap.

| What you ask | Roughly costs |
|---|---|
| "Where's the formula?" (Haiku) | ~₹0.02 |
| "Explain this slide" (Haiku) | ~₹0.02–0.04 |
| A typed question in the study window, answered from your materials | ~₹0.03 |
| First question about a subject kept in memory (whole subject, cached for an hour) | ~₹0.28 |
| Each follow-up on that subject within the hour | ~₹0.03 |
| Adding materials to your library | ₹0 (read on your Mac) |
| Sums, "say that again", opening a page, a question you asked before | ₹0 (answered on your Mac) |
| Turning a spoken question into text in the cloud | ~₹0.12 for ten seconds. On your Mac: ₹0 |
| The voice | ₹0, forever (it's on your Mac) |

The trick: Thambi's long instructions are **prompt-cached**, so they're billed at about a tenth of the price while somebody has asked in the last few minutes. They are the same for every student, so another student's question keeps them warm for you too. A whole night of revision costs less than the chai you'll drink during it.

## Privacy, because it can see your screen

- No analytics. No tracking. No auto-updater. Doesn't sneak into your login items.
- Your voice goes to AssemblyAI (the server hands Thambi a short-lived pass for each question, so no key is on your Mac). Your question, with a picture of the screens it is about when you ask out loud, goes through Thambi Cloud (the Thambi server) to OpenRouter and from there to the AI model. The server keeps only counts and cost, never your questions or screenshots. If you turn on online friends, your sealed messages and online status go through the same server. The server is reached over HTTPS through Cloudflare, whose machines handle the traffic in readable form on the way (friends' messages stay sealed). Signing in uses Clerk. Crash reports go to Sentry with your words taken out, and only while "Send crash reports" is on. The first time Thambi opens it downloads its voice model from GitHub. That's the whole list.
- API keys live in the **macOS Keychain**: encrypted, this Mac only, never synced, readable only by Thambi.
- Screenshots and sound are never saved to disk, except a marked page you save yourself with **Save as picture**. Conversations on the Ask page are kept in Thambi's folder on your Mac so you can go back to them, sealed with a key in your Keychain; delete one and it's gone.
- **What leaves this Mac** in the panel lists every outside address, what goes there, when it was last used, and a switch for each. Nothing else can connect: the app has one door, and a test checks that no code goes around it.
- **Send to my phone** is off until you turn it on. Notes, flashcards, plans and exam dates then go through the Thambi server, which can read them; delete them there whenever you like.
- Screenshots leave out password managers, private and incognito browser windows (Firefox, Chrome, Edge, Brave, and Safari once Thambi has the Accessibility permission), any app you add under **Privacy > Never capture**, and the whole app in front while you're typing a password.
- **Privacy > Erase everything** deletes all of Thambi's data on this Mac (library, notes, conversations, friends, settings, Keychain items) and removes your online friends profile from the server, in one go.
- Online friends messages are encrypted end to end. The server keeps your chosen name, friend code, public key and who your friends are, and holds a sealed message only until your friend's Mac collects it (at most 7 days).
- Your **study library** stays on your Mac. Adding a file reads it locally (text recognition and meaning search use Apple's on-device models). Only the passages that answer a question are sent with it; for a subject you keep in memory, that subject's text is sent with questions about it. Remove a material and its text is deleted; the original file is never touched.
- Questions typed in the study window send no screenshot.
- Typing by voice and "interrupt by talking" run on your Mac. The microphone sound for those never leaves it. If you pick AI tidying for dictation, the words (not the sound) go through Thambi Cloud.
- Lectures are written down on your Mac and the sound is never kept. Your notes, flashcards, plans and mistakes are plain files in Thambi's folder, readable only by you.
- The full list, feature by feature, is in [Legal/PRIVACY.md](leanring-buddy/Legal/PRIVACY.md). When it changes, Thambi shows you the new version before you carry on.
- The mascot and icons are drawn in code for this project. No borrowed artwork.
- **Memory** is one plain text file on your Mac (`~/Library/Application Support/Thambi/memory.txt`), readable only by you. A line is added only when *you* say "remember..."; nothing on your screen can write to it, and anything that looks like a password, key or long number is refused. Those lines are sent along with each question so the answer can follow them. Empty the file and they're gone.
- The voice is made inside Thambi on your Mac. Nothing you hear was sent anywhere.
- Done studying? Hit **Shut down & remove access** in the panel. It stops the voice, takes back Thambi's Screen Recording, Accessibility and Microphone permissions, and quits. Thambi then can't see or hear anything until you say so again.

## Setting it up

You'll need: a Mac with Apple Silicon on macOS 14.2+ and Xcode. That's all: no API keys, nothing to install. In the setup window choose **Sign in or create an account**; the server gives Thambi an access token, which goes in the Keychain. (Only if the server's owner asks for invite codes do you need one, once per account.) Spoken questions, answers and online friends all go through that one server, whose address is built into Thambi.

**1. Get the voice libraries.** Thambi's voice runs inside the app on [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx). This fetches its two Apple Silicon libraries (9 MB, checked by SHA-256) into `Vendor/`, which git ignores:

```bash
zsh scripts/fetch-sherpa-onnx.sh
```

Skip it and Thambi still builds, but talks with the macOS voice. The voice model itself (98 MB) is downloaded by the app the first time it opens and checked against a fixed SHA-256.

**Optional: crash reports.** To get crash reports from your own builds, fetch Sentry's framework (87 MB, checked by SHA-256) into `Vendor/`, then copy `sentry.env.example` to `sentry.env` (git ignores it) and put your Sentry project's DSN after `SENTRY_DSN_MAC=`:

```bash
zsh scripts/fetch-sentry.sh
```

Without either, Thambi builds and sends no crash reports. Students can turn reports off in the panel's Privacy section.

**2. Build it.** Open `leanring-buddy.xcodeproj` (yes, "leanring". It's a long story and the folder name stays), pick your own signing team (a free Apple ID works), and build. Copy `Thambi.app` into your Applications folder.

> Use a real signing team. With "Sign to Run Locally", macOS forgets Thambi's permissions every time you rebuild, and you'll be granting Screen Recording until the heat death of the universe.

**3. Open Thambi** and grant Microphone, Accessibility (for the hotkey) and Screen Recording. Then hold Control + Option and ask away.

## Where things live

```
leanring-buddy/                Swift source
  CompanionManager.swift         the brain: hear → look → think → talk → point
  ClaudeAPI.swift                talks to Claude (model allowlist, prompt caching)
  ThambiModelRouter.swift        names the models (the server picks the one that answers)
  SystemSpeechTTSClient.swift    plays the voice and fires each arrow on time
  SpeechAcronymSpeller.swift     the "E S P, not esp" department
  Mark*.swift                    the marks on your screen: shapes, timing, painting, clearing
  ScreenEye*.swift               "Thambi can see my screen"
  NetworkDoor.swift, NetworkGate.swift   the one way out, and the list of allowed addresses
  LocalReply.swift, LocalSum.swift       what your Mac answers without the AI
  SealedFile*.swift              locks conversations and friends' messages
  PhoneSync*.swift, Sync*.swift  "Send to my phone"
  OverlayWindow.swift            the cursor buddy and the arrows
  ScreenBusynessMap.swift        finds empty space so arrows don't cover text
  ThambiKeychain.swift           keys in the Keychain
  PocketVoice.swift              Thambi's voice: fetches the model once, makes speech on the CPU
  CompanionPanelView.swift       the menu bar panel: typing box, Stop, speed, shortcut, captions
  NotesMarkdown.swift            the notes box's text: lists, tables, no AI-sounding filler
  CaptionsPanelController.swift  captions at the bottom of the screen
  ThambiMemory.swift             the "remember..." file
  ThambiSettings.swift           voice speed and captions settings
  MainWindow.swift               the study window: Ask, Library, Notes, study mode
  StudyLibrary.swift             passages, search, sources, study modes (pure, unit-tested)
  StudyLibraryStore.swift        reading files, on-device text recognition and meaning, the library on disk
  StudyChat.swift                typed questions answered from your materials
  ThambiShutdown.swift           the big red "go away now" button
  StudyPractice*.swift           flashcards and quizzes
  StudyPlan*.swift               exam plans from past papers
  StudySocial*.swift             studying with friends
  StudySkill*.swift              skills, routines and longer jobs
  Legal/PRIVACY.md, TERMS.md     shown before first use, and again when they change
windows/                       the Windows version (.NET 10, WinUI 3)
mobile/                        the Android app (Flutter)
Tests/, scripts/run-tests.sh   tests of the rules, no network and no cost
scripts/fetch-sherpa-onnx.sh   the voice libraries, pinned and checked
scripts/fetch-sentry.sh        the crash report framework, pinned and checked
```

## Windows

A Windows version lives in [`windows/`](windows/README.md): the same study buddy in C# and WinUI 3,
with flashcards, exam plans, friends (between PCs), drawings, captions, typing by voice and "do it
for me", and now the Mac's study pages too: Today, notes, sources at their page, the mistake
notebook, skills, lectures, usage and highlighting. It was written on a Mac and has not been built
or run on a real PC yet; [windows-to-test.md](windows-to-test.md) is the list for that.

## Phone

The Android app in [`mobile/`](mobile/README.md) goes with the computer: exams and reminders, today's
plan, flashcards, questions by camera or voice, notes, and scans that land in your library. It has
not been built since the last large change; [phone-to-test.md](phone-to-test.md) is the list for that.

## Credits

Thambi grew out of an MIT-licensed open-source project. The parts that came from it keep that licence, and its notice lives in [THIRD-PARTY-NOTICES.md](leanring-buddy/Legal/THIRD-PARTY-NOTICES.md), as it should.

## License

All rights reserved. The code is here to read, not to reuse; ask first. See [LICENSE](LICENSE).
