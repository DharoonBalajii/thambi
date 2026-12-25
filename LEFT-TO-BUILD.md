# Thambi: what is left to build, Mac, Windows and phone

Written 2026-12-24 from the code on the `study-next` branch (commit `a3ae536`) and the project's own notes (`FIXES-TO-BE-MADE.md`, `thingsforproduction.md`, `ROADMAP.md`, `docs/PUBLIC-RELEASE.md`, `docs/IMPROVEMENTS-NOW.md`, `futureimplementations.md`).

- "Missing" means no code for it was found. Nothing here was run or measured: Thambi is not installed on this Mac, the Windows app has never run on a PC, and the phone app was read, not run.
- Sizes: S is a day or less, M is a few days, L is a week or more.
- A rule changed on one side is changed on the other in the same piece of work, each with a test (`continueonotherdevice.md` section 6).
- The phone app (`mobile/`, Android first) is section 11. Highlighting and animation is section 12. Cost is section 13. The server is in this list only where cost needs it.

<!-- status -->
## Where it stands on 25 December 2026

The list below is as it was written on 24 December. Since then most of it was built. Three words matter here:

- **Built** on the Mac: written, compiled, and the rules pass their tests. Nobody has started this version yet.
- **Written** for Windows and the phone: read line by line, but never compiled, because this Mac has no .NET SDK and no Flutter. `windows-to-test.md` and `phone-to-test.md` are the next step.
- **Server**: tested on a copy, not running yet. It has to go first, before the new apps.

| Section | Built or written | Partly | Not built, and why |
|---|---|---|---|
| Checking and measuring (1 to 5) | 5 | 4: the tools are there, you measure | 1, 2, 3: need a real PC, a fresh account and a person |
| Known security (6 to 15) | 6, 7, 8, 11, 13, 15 | 12: Safari's private windows, not tried with a real one | 9 (sign-in for production), 10 (certificate pinning), 14 (App Sandbox): your decision |
| Windows features (16 to 39) | 16 to 23, 25 to 28, 30, 33 to 39 | 24: a damaged formula is not shown letter for letter; 29: drop the PDF on Ask, not read from the program in front | 31: the phone scans instead; 32: needs a model whose licence you accept |
| New on the desktop (40 to 47) | 40, 41, 42, 43, 44 | | 45, 46, 47: your decision |
| Screen switch (48 to 52) | all | | |
| Nothing leaves (53 to 61) | 53 to 56, 58, 59, 61 | 60: rules tested, no real test crash yet | 57: your decision |
| Memory and speed (62 to 84) | 63 to 66, 68 to 72, 74 to 84 | 62, 73: you measure; 67: the index is a third of its size, the text stays in memory | |
| Smaller bugs (85) | all | | |
| Phone (94 to 134) | 94 to 111, 115 to 120, 122 to 126, 128, 130 to 132 | 129 (you measure), 133 (you make the signing key), 134 (the check has never run on GitHub) | 112 to 114, 121: your decision |
| Highlighting (140 to 176) | 140 to 161, 167 to 169, 171 to 173 | 164: fits lines of text, not buttons or pictures; 165, 170: cost not measured; 166: the study window and the phone keep some timings of their own; 174: Shift draws a line, not an arrow or a box; 175: not tried on a real photo; 176: the Windows tests have not run | 162, 163: need a real slideshow and a real screen |
| Cost (177 to 214) | 177, 178, 180, 182 to 185, 192, 196, 199, 208 to 211, 214 | 179: 50 questions ready, never asked for real; 181: two of three apps are compared by a test; 188, 191, 194, 195: the main part, without cropping, lengths by kind of question or a summary of older turns; 201, 203: no unit conversions, graph crossings, "define X" or "next card"; 212: an estimate | 186, 190, 193, 204 to 206: wait for the real numbers of 179; 187, 189, 197, 198, 200, 207: your decision; 202: was already so; 213: needs one live question to try the new speech model |

Release work (86 to 89, 135 to 137, 139) is still ahead. 90, 91, 92, 93 and 138 are done. 127, the review of the phone app, is done: what it found and is not fixed is in the private list, `REVIEW-FINDINGS.local.md`.

**Corrections to the list below:** 63 said that the Mac already lets go of the voice after ten minutes. It did not; it does now. 103 said that "Explain with Thambi" was already offered in Android's share menu. It was not; it is now.

**To try on the Mac**, because no test can: ask something and listen to how he begins; ask with two screens; turn the internet off shortly after starting Thambi and ask by voice (this Mac should hear it); turn private mode on, press "Delete synced data", turn private mode off (sending must stay off); leave Thambi alone for eleven minutes and ask again (the voice is loaded anew); try a private window in Safari. "Erase everything" during a large import only on an account without real notes.
<!-- /status -->

## At a glance

| Area | Mac | Windows | Phone (Android) |
|---|---|---|---|
| Runs and has been used | Yes | Never built or run on a PC | Has tests; not checked on a real phone here |
| What it is | The full study app | A port of the Mac app | A companion: exams, reminders, notes, "Write for me" |
| Known security fixes open | 4 | to check for the same 3 | none written down; never reviewed |
| Known speed items open | 10 | 7 | none written down |
| Known smaller bugs open | 13 | 3 | none written down |
| Study features missing | none found | 20, plus 3 settings | no Ask, flashcards, quizzes, plan tasks, streak or friends |
| Screen eye switch | missing | missing | not needed: it only sees pictures the student picks |
| Highlighting on screen | 3 thin blue shapes, gone after 7 seconds | the same | none |
| "Nothing leaves" controls | partly | partly | none; notes and exams are stored on the server |
| Privacy consent and delete my data | yes | consent missing | both missing |
| Crash reports | yes | yes | none |
| Memory and speed measured | no | no | no |
| Cost per request measured | token counts are logged; never analysed | no usage log | no |
| Signed installer and updates | no | no | release build is signed with the debug key |
| Checked automatically on every push | yes | yes | no |
| iPhone version | | | folder exists, not set up |

---

## 1. Before building anything

| # | Item | Mac | Windows | Size |
|---|---|---|---|---|
| 1 | Build, run and check on a real PC (`windows/WINDOWS-CHECKLIST.md`), write `windows/WINDOWS-REPORT.md` | | to do | L |
| 2 | First run on a fresh user account, clicking through the real permission prompts | to do | part of item 1 | S |
| 3 | Screen reader and keyboard-only pass (VoiceOver, Narrator) | to do | to do | M |
| 4 | Measure memory and speed at fixed moments (items 62 and 73) | to do | to do | S |
| 5 | Search quality: a fixed set of questions per test subject, run after each change | to do | to do | M |

## 2. Security fixes already known

These are written down as open in `FIXES-TO-BE-MADE.md` and the threat table. The repository is public, so they come first.

| # | Item | Mac | Windows | Size |
|---|---|---|---|---|
| 6 | Spoken questions are printed to the log | Open (`CompanionManager.swift:776` still prints the transcript) | Check `thambi.log` holds no words (already a checklist step) | S |
| 7 | A saved setting can send the token and screenshots to another server | Open (`ThambiCloud.swift`, the `thambiCloudServer` setting is honoured in release builds) | No setting of that name found; confirm the address cannot be overridden | S |
| 8 | Type by voice checks for a password field only once, before typing | Open (`DictationTextInserter.swift`) | Check `WindowsTextTyper` re-checks while typing | S |
| 9 | Sign-in uses a Clerk test key | Open (`ThambiAccount.swift:29`) | Signs in through the server's page; switch the server at the same time | S |
| 10 | Certificate pinning for the server and the speech service | to do | to do | M |
| 11 | Strip hidden text and tiny fonts when a PDF is added, so a file cannot hide instructions for the AI | to do | to do | M |
| 12 | Private windows in Safari are not left out of screenshots | to do | not applicable | S |
| 13 | Saved conversations and friends' messages are readable on a stolen, unencrypted disk | Seal with a Keychain key | Seal with Windows' per-user encryption (DPAPI) | M |
| 14 | App Sandbox with only the entitlements needed | to do; must be tested against pointing, capture and the keyboard listener | MSIX already runs with limited rights; review the declared capabilities | L |
| 15 | Dependencies: one lock file with hashes and a bill of materials | to do | versions are pinned; add the hashes and the list | M |

## 3. Features one side has and the other lacks

Nothing was found that Windows has and the Mac lacks. Everything below exists on the Mac and is missing on Windows.

| # | Feature | Windows today | How to build it on Windows | Size |
|---|---|---|---|---|
| 16 | **Today page**: cards due, today's plan tasks, streak, focus timer | No page; the rules and stores exist | A page over `StudyProgressStore`, `PracticeStore`, `PlanStore`; make it the opening page | M |
| 17 | **Welcome window** (six steps) and the sample subject | None | Sign in, microphone check, try the talk keys, add a file. Fewer steps than the Mac, since Windows has no Mac-style permission prompts | M |
| 18 | **Privacy consent sheet** with a policy version | None | Port `ThambiPrivacy`, same version number as the Mac; crash reports wait for it | S |
| 19 | **Saved conversations** on the Ask page | Lost when the app closes | Port `StudyConversations`, same file shape, in `%LOCALAPPDATA%\Thambi\Conversations` | M |
| 20 | **Answer language** (Tamil, Hindi, others) and **marks format** (2, 5, 10 marks) | None | Port `StudyLanguage` and `StudyAnswerFormat`; two pickers on Ask | S |
| 21 | **Subject scope** in the sidebar | Flat page list | A subject picker on Ask and Practice | S |
| 22 | **Command palette** (Command + K) | None | Ctrl + K; polish, can wait | M |
| 23 | **Open a source at its page**, passage highlighted | Sources listed, cannot be opened at the page | Windows' built-in PDF renderer (`Windows.Data.Pdf`) to show the page, highlight drawn on top. Simpler alternative: WebView2 with `#page=N`, but no highlight | M |
| 24 | **Formulas** drawn properly in answers | Plain text | Port `StudyMath` and draw with SkiaSharp (already shipped). Alternative: WebView2 with offline KaTeX; heavier, not recommended | M |
| 25 | **Teach-back, mistake notebook, weak topics** | None | Port `StudyInsights` and its store (`Practice\attempts.json`) | M |
| 26 | **Skills, routines, longer jobs** | None | Port `StudySkills`, its store and a page | L |
| 27 | **Lecture to notes** | None | Moonshine (already in the app) on a long-running microphone feed, in place of Apple Speech. Check an hour of speech, and Arm PCs | L |
| 28 | **Read pages with AI** (Tamil, Hindi, handwriting, broken fonts) | None | Port `StudyPageReading`. Matters more on Windows: its OCR only reads installed language packs | M |
| 29 | **Ask about the PDF open in front** | None | Windows programs rarely expose the open file. Use drag-and-drop onto Ask or the buddy, or a picker with a recent list | M |
| 30 | **Barge-in** (experimental on the Mac) | None | Microphone open only while the voice plays, with Windows' echo cancelling. Off by default | M |
| 31 | **From iPhone** (Continuity Camera) | None | No equivalent. The Thambi Phone app sends the photo through Thambi Cloud (item 96); stop-gap: the PC's own camera | M to L |
| 32 | **Meaning search** added to word search | Word search only; the `IMeaningEncoder` seam is empty | A small multilingual sentence model on ONNX Runtime (already shipped for the voice), licence checked, downloaded once with a hash check. Keep its vectors apart from the Mac's: two models' vectors cannot be compared | L |
| 33 | **Notes**: list, editor, formatted copy, Copy for Notion, Save as Markdown | Only the latest notes, with Copy and Save to library | Notes list and editor over `Notes\*.md`; port `NoteBlocks` | M |
| 34 | **Library**: add a whole folder | Add files only | Folder picker with the Mac's rules (skip links, stay inside the folder, 200 files, two at a time) | S |
| 35 | **Daily reminder** of cards due | None | Windows toast notifications (`AppNotificationManager`); check the unpackaged build | S |
| 36 | **Admin page**: usage on this device | None, no usage log | Port `ThambiUsage`, write `usage.jsonl` (90 days, counts only) | M |
| 37 | **Microphone choice** with fall-back from a Bluetooth headset | Windows default device only | NAudio device list; keep the "prefer built-in" rule | S |
| 38 | **Appearance**: Auto, Light, Dark | Follows Windows only | One setting on the window's theme | S |
| 39 | **Floating notes box** | Notes open in the study window, by choice | Optional small always-on-top window | S |

**Different on purpose, nothing to build**

- Menu bar panel on the Mac; tray icon and Settings page on Windows.
- The Mac removes private windows from the screenshot; Windows paints over them.
- "Shut down and remove access" resets Mac permissions; Windows has none to reset.
- Friends on the same Wi-Fi do not work between a Mac and a PC. Online friends already do; teaching the Mac the Windows LAN protocol is large and not recommended.

## 4. Missing on both desktop apps

| # | Feature | Notes | Size |
|---|---|---|---|
| 40 | **Send notes and exam dates from the desktop to the phone** | Only pairing ("Connect phone") was found on either side. `thingsforproduction.md` expects "Send to phone", off by default and explained the first time | L |
| 41 | **Delete all synced data and devices** from inside the app | Needed once item 40 exists; listed in `thingsforproduction.md` | M |
| 42 | **Concept map of a subject** | Ranked 6th in `futureimplementations.md`; the drawing engine can already draw it | S |
| 43 | **Spoken revision of a unit** | Ranked 7th; the voice is already free and offline | S |
| 44 | **Export**: notes to PDF, flashcards to Anki or CSV | Ranked 14th; keeps students from feeling locked in | S |
| 45 | **Answers on the device** | Built on the Mac (Apple's model, Ollama) but switched off; nothing on Windows. See item 57 | L |
| 46 | **Google Workspace** | Open on the roadmap; needs a Google sign-in client from the publisher | L |
| 47 | **Accurate 3D models from openly licensed sources** | Open on the roadmap; each licence to be read first | M |

"Do it for me" (computer control) is built on both and switched off on both; it stays off.

## 5. Screen eye: a switch that stops Thambi seeing the screen

Missing on both. Today there is only the never-capture list and the private-window rules.

| # | Item | Mac | Windows | Size |
|---|---|---|---|---|
| 48 | "Thambi can see my screen" switch | In the menu bar panel | In the tray menu | S |
| 49 | Enforced where the screenshot is taken, so no feature can get round it: spoken and typed questions, draw while talking, open-PDF reading, computer control | One rule in `ScreenPrivacy.swift`, refused in `CompanionScreenCaptureUtility` | Same rule in `Core/Privacy/ScreenPrivacy`, refused in `WindowsScreenCapturer` | S |
| 50 | Stays off across restarts, and only the student can turn it on: never a spoken request, the AI's reply, or text on screen or in a file. A missing or damaged value counts as off | State kept in the Keychain | State kept in Credential Manager | S |
| 51 | Clear to see: the mascot's eyes are closed while off; Thambi still answers without the picture and says once that it cannot see | Menu bar icon and buddy | Tray icon and buddy | S |
| 52 | Optional: "off for 1 hour" as well as "off until I turn it on" | | | S |

## 6. Nothing leaves the device unless the student allows it

The app cannot answer with nothing going out today: every answer comes from Thambi Cloud. What can be built is that each thing that leaves is listed, has a switch, and is blocked in code when off.

**What leaves today**

| What | Goes to | Mac: can it be stopped? | Windows: can it be stopped? |
|---|---|---|---|
| The question, the screenshot, passages from notes | Thambi Cloud, then the AI provider | No | No |
| Your voice while the talk keys are held | AssemblyAI | Apple's on-device speech exists in the code; check there is a visible switch and that it stays on the Mac | Yes: "Hear questions on this PC". Not on Arm PCs, where Windows speech can send audio to Microsoft |
| Crash reports (error type and place in the code) | Sentry | Yes, a switch | Yes, a switch |
| Sign-in | Clerk | No, needed for an account | No |
| Online friends messages (sealed) and presence | Thambi Cloud | Off until turned on | Off until turned on |
| Same-Wi-Fi friends | The local network | Off until turned on | Off until turned on |
| Phone pairing and the list of phones | Thambi Cloud | Only when used | Only when used |
| Voice model download | GitHub, once | Nothing of yours is sent | Nothing of yours is sent |

**What to build**

| # | Item | Mac | Windows | Size |
|---|---|---|---|---|
| 53 | **"What leaves this device" page**: the table above, live, with a switch per row and when each was last used | to do | to do | M |
| 54 | **Private mode**, one switch: hearing on the device, screen eye off, no crash reports, friends and phone off. The page must say plainly that questions still go to Thambi Cloud until item 57 exists | to do | to do | S |
| 55 | **One door for all network calls**: a fixed list of allowed addresses, each refused when its switch is off, and a test that fails the build if other code opens a connection | to do; includes item 7 | to do | M |
| 56 | **Hearing on the device as a clear choice** | A visible switch for Apple's on-device speech | Exists; on Arm PCs goes with item 86 | S |
| 57 | **Answers on the device**, the only way to truly send nothing. Weaker answers, so offer it for Restricted mode over the student's own notes | Built, switched off: decide whether to ship it | Ollama if installed, a small model on ONNX Runtime, or Windows' own on-device model on PCs that have one | L |
| 58 | **Data on disk** | Owner-only folder at each launch (done); keep it out of iCloud-synced folders | Check folder permissions are not widened; keep it out of OneDrive-synced folders | S |
| 59 | **Log and clipboard**: logs hold counts and labels only; nothing goes on the clipboard without a press of Copy | Fix item 6 | Confirm; keep it out of cloud clipboard history | S |
| 60 | **Crash report check**: send a test crash and confirm it carries no names, paths, emails or tokens | to do | to do (checklist row T27) | S |
| 61 | **Privacy policy matches all of the above**, and its version number goes up | to do | to do, with item 18 | S |

## 7. Memory

**Nothing is measured yet on either side.** What the code will cost:

| What | Mac | Windows |
|---|---|---|
| App at rest | not measured | 40 to 60 MB estimated in the architecture note |
| Thambi's voice model (98 MB on disk) | Loaded when used; the code unloads it when idle | Stays loaded until the app quits; no idle unload found |
| On-device speech | Apple's, run by the system | Moonshine, 111 MB on disk; check whether it loads at launch or on first use |
| Each question's screenshot | The picture, its text form and the 1 to 3 MB request are built on the main thread | About 100 MB for a moment per 4K monitor: copied three times at full size |
| Draw while talking | to check | About 33 MB per 4K monitor on every key press, even if nothing is drawn |
| Library | Passages plus a meaning vector for each; check what stays in memory | Every passage of every material, plus the index |
| Drawing window | The 3D view may keep running while hidden (open item) | to check |
| Study window after closing | to check | to check |

| # | Item | Mac | Windows | Size |
|---|---|---|---|---|
| 62 | **Measure first**, at five moments: just started; study window open; after a spoken question; with a 200-file library; after 30 idle minutes. Suggested targets: under 80 MB at rest with no model loaded, under 250 MB while answering | Activity Monitor | Task Manager, into `WINDOWS-REPORT.md` | S |
| 63 | Unload the voice after 10 idle minutes, load on the first key press | Done; confirm in the measurement | to do | S |
| 64 | Load the speech model only when used, and unload it the same way | not applicable | to do | S |
| 65 | Stop copying screenshots: shrink first, reuse buffers | Build the picture and request off the main thread, release them as soon as sent | Read pixels in place; shrink to 1152 px before any other copy | M |
| 66 | Drawing surfaces made on first mouse-down, not on every key press | Check `StudentSketchController` | to do | S |
| 67 | Library on demand: keep the index in memory, read passages from disk when needed | to check, then do | to do | M |
| 68 | Free the study window when it closes; keep only the buddy, the keyboard listener and the overlay | to check | to do | M |
| 69 | Stop the hidden 3D view and release its scene when the drawing window closes | Open item | to check | S |
| 70 | Only capture the screens that matter (the cursor's screen, plus any with a mark) | to do | to do | S |
| 71 | Runtime settings | Check for leaks with Instruments over an hour of use | Try the memory-saving garbage collector settings; check whether trimming or ahead-of-time compilation works with this Windows App SDK | M |
| 72 | Crash report library and other bundled code: check what each adds at rest | to check | to check | S |

## 8. Speed

No timings exist for Windows. The Mac has ten open speed items in `FIXES-TO-BE-MADE.md`.

| # | Item | Mac | Windows | Size |
|---|---|---|---|---|
| 73 | **Measure first**, logged as numbers only: time to start, time from releasing the keys to the first spoken word, idle CPU. Suggested targets: start under 2 s, first word under 2.5 s, idle CPU near 0% | to do | to do | S |
| 74 | Start speaking the first sentence while the rest of the answer is still arriving | Check; the notes say the voice waits for the whole answer | Check the same | M |
| 75 | Take the screenshot the moment the keys are released, in parallel with finishing the transcript (or at key press) | Open item | Check `AskPipeline` | M |
| 76 | Warm up while the student is still talking: server connection, voice, speech pass | Warm-ups exist at launch; fire them on key press too | to do | S |
| 77 | Heavy work off the window's thread: picture encoding and building the request | Open item | to do | S |
| 78 | Long answers on the Ask page redraw everything on every word | Open item | Check; update at most 10 to 15 times a second | M |
| 79 | Things that run all the time for nothing | The 60-times-a-second mouse poll on every screen; the permission check every 1.5 s; the whole window redrawn each second during a focus session; the streak recomputed on every draw | The 16 ms overlay timer that never stops | M |
| 80 | Pointing map built for every answer, even with nothing to point at | Open item | Check | S |
| 81 | Library import | Check | Rebuilds the index for every file and holds the lock during disk writes | M |
| 82 | Start-up: show the window and icon first, load library, models and friends after | Check | to do; ahead-of-time compilation from item 71 helps | M |
| 83 | Quitting | Freezes for up to 1.5 s (six commands run one after another on the main thread) | Cancelling a sentence does not stop it being synthesised, so quit waits | S |
| 84 | Smaller ones | Speech passes fetched more often than needed | A new timer object per streamed line; stalled model downloads never retried | S |

## 9. Smaller bugs already known

Listed one by one in `FIXES-TO-BE-MADE.md` section 4; not repeated here.

| # | Platform | Count | Examples |
|---|---|---|---|
| 85a | Mac | 13 | The passage limit does not stop long PDFs; ticking a plan task twice inflates the stats; the Speaking state never shows; a failed audio player leaves Stop stuck; "today" goes stale after midnight |
| 85b | Windows | 3 | A replaced answer blanks the new caption; a failed microphone start leaks; the approval timer keeps running |

## 10. Release work

| # | Item | Mac | Windows | Size |
|---|---|---|---|---|
| 86 | Thambi's voice and on-device speech on Arm | not applicable | Only the x64 package is referenced; check for a win-arm64 package at the pinned version | M |
| 87 | Signed installer | Developer ID, hardened runtime, notarised, signed DMG with a checksum (needs the paid Apple programme) | Signed MSIX with a certificate matching the manifest | M |
| 88 | A way to ship fixes | None today; signed updates, with the policy changed first because it adds a network call | Store or App Installer gives updates with the MSIX | M |
| 89 | Legal: publisher name, address and contacts in the policy and terms; the security contact in `SECURITY.md`; the same text in both apps | to do | to do | S |
| 90 | Privacy policy updated for phone sync and notification tokens, version raised so everyone is asked again | to do | with item 18 | S |
| 91 | Release check: no debug hooks, test servers or keys in the shipped build | Exists in the automated checks | Add the same check | S |
| 92 | Capture border capability name and whether the Store accepts it | not applicable | to do | S |
| 93 | Documents that no longer match the app (`PUBLIC-RELEASE.md`, the server address in `CLAUDE.md`) | to do | | S |

## 11. Phone app

### What it does today

- **Link the phone**: scan the code the Mac or PC shows, type it, or sign in with a Thambi account in the browser ("No Mac? Use Thambi on your phone alone").
- **Today**: the next exam with a day countdown, where you stopped reading, recent notes.
- **Exams**: pick 1 to 3 screenshots of a timetable, Thambi reads them in one AI call, the student checks every row before saving. Reminders 7 days, 3 days and the day before, and the morning of.
- **Notes**: read notes, the reading place is remembered across devices, share as PDF or Word (made on the phone).
- **Write for me**: give a topic, Thambi plans and writes notes section by section.
- **Settings**: notifications, sync status, sign out.
- Works offline from its own copy and syncs when it can.

That is a useful companion, but there is little reason to open it every day. The features below are chosen to give one.

### Features that would make students open it daily

Ranked by how much they help against what they cost to build and run.

| # | Feature | Why a student would use it | Cost to run | Needs | Size |
|---|---|---|---|---|---|
| 94 | **Flashcard review** | Five minutes on the bus is where spaced review really happens. Cards due today, show answer, three buttons, works offline | Free | Cards sent from the desktop (item 40); the scheduling rules ported to Dart with the same tests | M |
| 95 | **Ask with the camera** | Photograph a textbook page, a board or a problem and ask about it. This is the phone's version of "see my screen" | One question and one picture from the daily allowance | The answer call already exists in the app | M |
| 96 | **Scan into my library** | Photograph notes or a whiteboard; the pages reach the library on the Mac or PC. Also the Windows answer to "From iPhone" (item 31) | Free | A new kind of synced item, and the desktop reading it | M |
| 97 | **Today's plan** | The day's tasks from the exam plan, tick them off, streak shown | Free | Plans and ticks sent from the desktop (item 40) | M |
| 98 | **Daily reminder: "12 cards due"** at a time the student picks | The nudge that builds the habit. Made on the phone, so no server and no text passing through Google | Free | Item 94 | S |
| 99 | **Home screen widget** | Next exam countdown and cards due, without opening the app | Free | | M |
| 100 | **Quick quiz on a note** | Five questions on what you just read; wrong ones become flashcards | About one question | Item 94 for the cards | M |
| 101 | **Ask about this note** | A question box under any note, answered from that note only | One question | | S |
| 102 | **Listen to a note** | Revision while walking, with the phone's own voice | Free, offline | | S |
| 103 | **Share into Thambi** | From any app: share a picture, PDF or text to make a note or ask a question. "Explain with Thambi" on selected text is already declared in the app's manifest but nothing handles it | One question when asking | | M |
| 104 | **Ask by voice** | Hold to talk, using the phone's own speech recognition | Free | Microphone permission; say in the policy whether speech stays on the phone | S |
| 105 | **Write and edit your own notes** | Quick notes in class that reach the Mac or PC | Free | Check what the notes screen already allows | S |
| 106 | **Search notes** | Find the note before the exam | Free | | S |
| 107 | **Focus timer** | 25 minutes, counts toward the streak | Free | Item 97 for the shared streak | S |
| 108 | **Exams, more useful** | Add one exam by hand from the Exams page, choose reminder times, add to the phone's calendar, a syllabus list per exam | Free | | S |
| 109 | **Answer language and marks format** | Tamil or Hindi answers; 2, 5 and 10 mark shapes, as on the Mac | Free | Port two small rule files | S |
| 110 | **Questions left today** | "38 questions left" stops surprise at the limit | Free | The server already sends it | S |
| 111 | **Welcome and a sample** | Three screens and one sample note and exam, so the app is not empty on first open | Free | | S |
| 112 | **Friends chat** | Online friends on the phone, sealed end to end like the desktop | Free | The sealing code ported to Dart and checked against the Mac | L |
| 113 | **Plan from a past paper photo** | Photograph a past paper; it joins the exam plan | A few questions | Items 96 and 97 | L |
| 114 | **Interface in Tamil and Hindi** | For students more at home in them | Free | | M |

### What the desktop and server must do first

| # | Item | Notes | Size |
|---|---|---|---|
| 115 | Desktop sends notes, exam dates, flashcards, plans and ticks | Item 40. The phone's notes screen already expects "Send to phone" from the Mac, which was not found in the Mac code | L |
| 116 | One written format for each synced kind, with tests in Swift, C# and Dart | A third copy of the rules is a third place to drift | M |
| 117 | Rules for two devices changing the same thing | A card reviewed on phone and Mac the same day; a task ticked on one and unticked on the other | M |
| 118 | Sync quota (20 MB per student) | Photos from item 96 will fill it quickly: shrink them on the phone and decide what happens at the limit | S |

### Privacy and safety on the phone

What leaves the phone today: notes, exams and reading places (stored on Thambi Cloud, unlike the desktop where notes stay on the device); timetable screenshots and "Write for me" topics (to the AI); a notification address and the time zone (to the server); reminder text (through Google's notification service). Already right: the token is in Android's secure storage, Android backup is off, and Firebase analytics is switched off in the manifest.

| # | Item | Notes | Size |
|---|---|---|---|
| 119 | **Privacy consent and the policy inside the app** | None today. Same text and version as the desktop | S |
| 120 | **Delete my account and all synced data**, from the phone | None today. The Play Store requires a way to do this | M |
| 121 | **Seal synced notes on the device** so the server stores only what it cannot read | Listed as a decision in `thingsforproduction.md`. Matters most here, because the phone is what puts notes on the server | L |
| 122 | **What leaves this phone** page, with a switch for sync and one for notifications | Matches items 53 and 54. With sync off the app still works from its own copy | M |
| 123 | **Reminder text on the lock screen** | Say "An exam is close" unless the student chooses to show the subject | S |
| 124 | **App lock** with fingerprint or PIN, and hide the app's contents in the recent-apps view | Phones get passed around in hostels | S |
| 125 | **Pictures**: shrink before sending, strip location data, never keep the original after it is read | Check what the timetable reader does now | S |
| 126 | **Crash reports** with the same scrubbing rules, off until the policy is agreed | None today | M |
| 127 | **A security review of the phone app** | It is in none of the earlier reviews: pairing, the browser sign-in hand-back, the stored server address, what is logged | M |
| 128 | **Camera permission** asked only when scanning, and explained | Check | S |
| 214 | **Report this answer**, inside the app | Google Play asks for it in every app whose main feature is AI-written answers. The student picks a reason; the question and the answer go to the server only then, and the sheet says so | S |

### Size, memory and speed

Not measured. `thingsforproduction.md` sets the targets: under 20 MB per processor type, and a cold start under 1 second on a mid-range phone.

| # | Item | Notes | Size |
|---|---|---|---|
| 129 | **Measure** install size, cold start, memory with a long note open, and battery use over a day with sync on | On a real mid-range Android phone | S |
| 130 | **Shrink the release build** | Code shrinking is not switched on in the build file; check the size each package adds (PDF, scanner, Firebase) | S |
| 131 | **Long notes** | Draw only the blocks on screen; build PDF and Word files off the main thread (the code says it does: confirm) | S |
| 132 | **Sync that is gentle on battery and data** | Sync on open, on a nudge and after edits is already the design; confirm nothing polls in the background | S |

### Release

| # | Item | Notes | Size |
|---|---|---|---|
| 133 | **Release signing key** | The release build still signs with the debug key (a "TODO" in `build.gradle.kts`). Make the key, back it up in two places, turn on Play App Signing | S |
| 134 | **Phone tests in the automated checks** | `checks.yml` runs Mac and Windows only | S |
| 135 | **Separate Firebase projects** for development and production | From `thingsforproduction.md` | S |
| 136 | **Play Store listing**: screenshots, description, content rating, data safety form, rules for users under 18 | From `thingsforproduction.md` | M |
| 137 | **Notification permission** flow tested on Android 13 and later, on a real phone | From `thingsforproduction.md` | S |
| 138 | **Placeholders**: `mobile/README.md` and the description in `pubspec.yaml` are still Flutter's defaults | | S |
| 139 | **iPhone version** | The folder exists but has no Firebase file. Needs the Apple developer membership, Apple's notification key and a TestFlight build | L |

## 12. Highlighting and animation on screen

### How it works today

- Thambi has a pointer arrow and three marks: box, underline, circle. Each is a thin blue line (2.5 px on the Mac, 3 px on Windows) that draws itself on in about a third of a second.
- The shapes are plain geometry: a rounded rectangle, an ellipse, a straight line. Nothing blinks or pulses, so a mark on a busy slide is easy to miss.
- Marks vanish 7 seconds after the voice stops, and the student's own strokes after 5. There is no way to keep them.
- At most 6 marks an answer, and Thambi mostly points with the arrow unless the student's words say "mark", "highlight", "circle" and so on.
- The pointer arrow bobs for as long as it is shown.
- Colours follow a written rule: blue is Thambi, amber is the student. Yellow is new, so that rule has to change (item 152).

All of this is one rule file plus the overlay on each side (`SpeechTimedTags.swift` and `OverlayWindow.swift`; `Core/Tags/TimedTags` and `Services/Rendering/OverlayRenderer`), so each item below is built twice, with the same tests.

### Shapes

| # | Item | Details | Size |
|---|---|---|---|
| 140 | **Highlighter band** over text | A see-through yellow stroke across a line or phrase, like a marker pen. The most natural mark on slides and PDFs, and it shows on white pages where a thin yellow line would not | S |
| 141 | **Arrow from one thing to another**, straight or curved | "This value goes into that box." Today's arrow only points at one spot | M |
| 142 | **Numbered badges** (1, 2, 3) | For steps in order, each appearing as the voice reaches it. "Compare 1 and 2" then works in a follow-up question | S |
| 143 | **Bracket** beside several lines, and a **callout** label with a leader line | For a paragraph, a block of code, a group of bullet points | S |
| 144 | **Spotlight** | Dim the whole screen slightly and leave the region clear. Strongest for "look only here" | M |
| 145 | **Tick and cross** | For "this step is right, this one is wrong" when checking a student's working | S |
| 146 | Keep box, underline and circle, redrawn in the new style | Rounder corners, a thicker line, the same dark edge so they show on any background | S |

### Drawn live

| # | Item | Details | Size |
|---|---|---|---|
| 147 | **Drawn along the path as the voice says it** | Length of the drawing matched to the length of the shape (a long box takes longer than a short underline), easing in and out, with a small pen tip leading the line | M |
| 148 | **The buddy does the drawing** | It flies to where the shape starts and traces it, so the eye follows it there. Today the buddy and the marks move separately | M |
| 149 | **Two styles to choose from**: clean (exact shapes) and hand-drawn (slightly uneven, like a teacher's pen) | Hand-drawn suits study; clean suits presenting | M |
| 150 | **In order, one at a time** | When an answer has several marks, earlier ones go a little fainter as the next is drawn, so the current one is always clear | S |

### Blink to draw the eye

| # | Item | Details | Size |
|---|---|---|---|
| 151 | **Two soft pulses when a mark appears**, then steady | The line thickens and brightens twice. Pulses again if the voice comes back to that mark. Never more than three flashes a second (the accessibility limit), and with Reduce Motion on it is a steady thicker line instead | S |

### Colour

| # | Item | Details | Size |
|---|---|---|---|
| 152 | **Yellow as the default highlight colour** | Change the colour rule in `DesignSystem.swift`, `DesignTokens.cs` and `CLAUDE.md`. Decide what the student's own strokes become, since amber and yellow look alike side by side: suggested, the student's strokes go to a clear second colour | S |
| 153 | **Readable on any background** | Plain yellow disappears on a white slide. Always draw the dark edge underneath, and read the brightness of the screenshot under the mark to choose a deeper or lighter yellow | M |
| 154 | **Colour choice**: yellow, blue, pink, green | For students who find yellow hard to see, and for dark slides | S |
| 155 | **High contrast** setting respected | Thicker line, stronger edge | S |

### Marks that stay until cleared

| # | Item | Details | Size |
|---|---|---|---|
| 156 | **"Keep marks on screen" option**: for 7 seconds (today's behaviour), until the next question, or until I clear them | Off by default, so nothing is left over a student's work unasked | S |
| 157 | **Clearing**: Escape, a "Clear marks" line in the menu bar and tray menu, a shortcut, and a small "clear" chip near the marks | Marks never block clicks; the overlay already lets them through | S |
| 158 | **When the page underneath changes** | A mark is tied to a place on the screen, not to the slide. On the next slide or after scrolling it would sit over the wrong thing. Notice the change (window moved, slide or scroll changed) and fade the marks, or show "marks are from the previous slide" | M |
| 159 | **Several answers' marks together**, up to a limit (suggested 20), keeping their numbers | So a diagram can be built up over a few questions | S |
| 160 | **Kept marks in the next screenshot, or not**: a decision | Thambi's own windows are left out of screenshots today. Including kept marks lets the student ask "what about number 2?"; leaving them out keeps the picture clean | S |
| 161 | **Save the marked screen as a picture** into Notes | A slide with Thambi's marks on it is a ready-made revision note | M |

### Works where students actually are

| # | Item | Details | Size |
|---|---|---|---|
| 162 | **Over a full-screen slideshow** (PowerPoint, Keynote, Google Slides, a PDF in full screen) | Check the overlay shows above each on Mac and Windows, on one and two screens. Games and protected video in exclusive full screen will not allow it; say so | M |
| 163 | **Over the desktop and home screen** | Marks on icons, the Dock or taskbar, and menus | S |
| 164 | **Marks that fit what they mark** | Much of the "odd" look is a box that is slightly off. Snap each mark to the real thing underneath: the text line found by on-device text recognition, or the button or picture found through accessibility. The control feature already has this for clicks (`snapToNamedControl`) | L |
| 165 | **Thambi marks without being asked** when a whole region matters | Today the student has to say "highlight". Add a setting "Prefer marks to the pointer", and raise the limit of 6 marks for walkthroughs. The extra instructions are cached, so the cost is small; measure it | S |

### The feel of every animation

| # | Item | Details | Size |
|---|---|---|---|
| 166 | **One set of timings and easings**, written down and used everywhere | Three durations (quick, normal, slow) and two curves, shared by the overlay, the study window, the phone and the drawing window. Today each animation picks its own numbers | M |
| 167 | **Things leave as gently as they arrive** | Marks fade and shrink slightly; today they are simply removed | S |
| 168 | **Calm the pointer arrow** | Two bobs when it lands, then still | S |
| 169 | **Labels arrive after their shape**, not with it | A short delay reads as "here, and this is what it is" | S |
| 170 | **Smooth without costing battery** | 60 frames a second while something moves, nothing running when nothing moves. Goes with items 79 and 84 | M |
| 171 | **Reduce Motion** version of every animation above | Already a project rule; each new item needs it | S |
| 172 | **Windows keeps up** | The Windows overlay draws finished frames; it needs a clock for drawing-on, pulses and fades so it matches the Mac | M |

### Settings, the student's own pen, and checking

| # | Item | Details | Size |
|---|---|---|---|
| 173 | **A "Highlighting" section in Settings** with a live preview | Style, colour, line thickness, blink on or off, how long marks stay | S |
| 174 | **The student's own strokes get the same care** | A rough circle becomes a clean one, Shift draws a straight arrow or a box, strokes are numbered, Escape undoes the last one (already ideas 48 to 50 in `IMPROVEMENTS-NOW.md`) | M |
| 175 | **Marks on the phone's camera answers** | When item 95 exists, draw the same marks on the photo | M |
| 176 | **Tests and a picture gallery** | Rule tests for every new tag in Swift and C#; the existing debug hooks render each shape and style over a sample slide so they can be reviewed by eye before release | M |

## 13. Cost: cheaper and smarter

### Where the money goes today

List prices for Claude models on Anthropic's own API, per million tokens (checked against Anthropic's price table dated 2026-12-10). Thambi buys through OpenRouter, which sets its own prices and adds a fee, so check the real bill.

| Model | Input | Output | Compared with Haiku 5.5 |
|---|---|---|---|
| Claude Haiku 5.5 (Thambi's default) | $0.10 | $0.50 | |
| Claude Sonnet 5.6 | $2.00 | $10.00 | 20 times dearer |
| Claude Opus 5.6 | $4.00 | $20.00 | 40 times dearer |

Haiku 5.5 is the right default: nothing else in the Claude family is close on price. The second model on the server (DeepSeek) is not in that table; compare it on the same questions before trusting it with more (item 205).

Rules that decide the cost of one question on Haiku 5.5:

- **Output costs 5 times input.** A 300-token spoken answer costs about $0.00015.
- **A picture costs (width ÷ 28) × (height ÷ 28) tokens.** A 1152 × 720 screenshot is about 1,100 tokens, about $0.00011. Two screens cost double.
- **Cached instructions cost about a tenth to read**, but 1.25 times to write (cache kept 5 minutes) or 2 times (kept 1 hour). The cache is dropped when no request uses it for that long.
- **Thambi's spoken-answer instructions are roughly 3,300 tokens** (estimated from their length in the code). Read from the cache they cost about $0.00003; written fresh after an idle gap they cost about $0.0004.

So the surprise is that **a cold cache costs more than the screenshot and the answer together**. A student who asks one question every ten minutes pays the write price almost every time. After that, answer length and the number of screenshots matter most. The speech service is billed separately by the minute and has not been compared at all (item 200).

These are estimates from list prices. Item 177 replaces them with real numbers.

### Measure first

| # | Item | Details | Size |
|---|---|---|---|
| 177 | **Cost per kind of request, from real records** | The server and the Mac's usage log already hold token counts. For each kind (spoken, typed, library, kept subject, drawing, quiz, cards, page reading, lecture, "Write for me") record the four counts: fresh input, cache written, cache read, output | S |
| 178 | **Cache hit rate, per day** | Share of input read from the cache. Alert when it drops: something changed the instructions and every request is paying full price | S |
| 179 | **A fixed test set**: 50 real questions with the right answer and the right place to point | Every idea below is kept only if cost per correct answer goes down. A cheaper answer that makes the student ask again is not cheaper | M |

### Keep the cache warm (likely the biggest saving)

| # | Item | Details | Size |
|---|---|---|---|
| 180 | **One cache shared by every student** | The cache belongs to the server's account, not to a student. If the instructions are the same bytes for everyone, any student's question keeps them warm for all the others. Check that nothing personal or changing (name, date, memory lines, settings) sits inside the cached part, on Mac, Windows and phone alike | S |
| 181 | **The same instructions from all three apps** | If the Swift, C# and Dart prompts differ by one character, they are three caches instead of one. Keep one source text and a test that compares them | S |
| 182 | **Pin one provider at OpenRouter** | Requests spread across providers land in different caches. Confirm the server asks for one provider, and that the cache counters in the reply are not zero | S |
| 183 | **Choose 5 minutes or 1 hour from real gaps** | With many students online, 5 minutes stays warm for free. At quiet hours, 1 hour pays only if at least three requests share it. Decide from the measured gaps between requests, and switch by time of day if they differ | S |
| 184 | **Keep-alive at quiet hours** | A request with no answer asked for (zero output) refreshes the cache for the price of a read. Worth it only if it is cheaper than the misses it prevents; work that out from item 178 | S |
| 185 | **Cache the conversation, not only the instructions** | A follow-up within 5 minutes re-sends the earlier turns at full price today. Mark the end of the previous turn as cacheable so follow-ups read it at a tenth. On Haiku 5.5 anything over about 512 tokens can be cached | M |
| 186 | **Follow-up on the same screen reuses the picture** | If the screen has not changed since the last question (compare a small fingerprint of the two screenshots), keep the earlier picture in the conversation, where item 185 makes it cheap, instead of sending a new one | M |
| 187 | **Buy from Anthropic directly: a decision** | Removes OpenRouter's fee, makes caching and the 1-hour option certain, and opens half-price batch work (item 198). Costs: a second account, and DeepSeek would need its own route | M |

### Send less

| # | Item | Details | Size |
|---|---|---|---|
| 188 | **No picture when the question is not about the screen** | Decide on the device from the words ("this", "here", "that", "slide", "error", a mark was drawn). When no picture was sent and the model needs one, it replies with a short tag and the app asks again with the picture. Measure how often that second trip happens | M |
| 189 | **The screen as text with positions, instead of a picture** | For slides, PDFs and web pages, on-device text recognition (free) gives every line and where it is. Send numbered lines; the model points by line number. Cheaper than a picture for text-heavy screens, and pointing lands exactly, which also serves item 164. Fall back to the picture when the screen is mostly images or diagrams | L |
| 190 | **Small picture first, detail on request** | Send a small screenshot; if the model needs to read fine print it names a region and gets only that region at full size | M |
| 191 | **Only the screens and windows that matter** | The cursor's screen, plus any with a student's mark; crop to the front window when it is small; crop around a student's circle and send the rest small | M |
| 192 | **Fewer, better passages from the library** | Send two passages when the top match is clearly ahead, more only when matches are close; never the same passage twice; trim page headers and footers before storing | S |
| 193 | **Kept subjects switch on by themselves** | A whole subject costs about ₹0.28 to load and ₹0.03 after (the README's figures), so it pays from about the third question in an hour. Start with passages and switch to the whole subject automatically once a session reaches that point | S |
| 194 | **A history that forgets on purpose** | Today the last 10 turns are always re-sent. Drop them when the topic or the screen changes (compare the new question with the old ones on the device), and keep a two-line summary of older turns | M |

### Ask for less back

| # | Item | Details | Size |
|---|---|---|---|
| 195 | **Short by default, more on request** | Spoken answers of two to four sentences, with "tell me more" continuing where it stopped. Length set by the kind of question and the marks format, not one cap for everything | S |
| 196 | **Stop really stops the bill** | When the student presses Stop, confirm the server ends the request to the AI at once, so no unheard words are paid for | S |
| 197 | **Answers in a fixed shape for quizzes, cards and timetables** | Ask for the exact structure so a malformed reply never has to be asked for again | S |

### Do not ask the AI at all

| # | Item | Details | Size |
|---|---|---|---|
| 198 | **Half price for work nobody is waiting for** | Anthropic's batch service is 50% off everything, results within a day. Fits cards for a whole subject, lecture notes, reading a 200-page scan, tonight's revision sheet. Offer "ready in a while, half the allowance". Needs item 187 | M |
| 199 | **Answer repeats from the device** | "Say that again", "slower", "repeat the last part" replay the saved answer. The same or nearly the same question about the same material (compared on the device) offers the earlier answer first | S |
| 200 | **Speech on the device as the default** | Apple's on the Mac, Moonshine on Windows, the phone's own. Use the paid speech service only where it is clearly better (noisy rooms, course words) or as a paid-plan extra. First compare its cost per question with the answer's cost: it may be the larger of the two | M |
| 201 | **Arithmetic and look-ups on the device** | Sums, unit conversions and graph crossings are already computed locally for drawings; do the same for "what is 12 times 8". "Define X" when X is a heading in the student's notes shows that passage | M |
| 202 | **Make once, use many times** | Quiz questions and cards are made once per document and stored. A class shares one deck (sharing cards already exists) instead of each student paying to make it | S |
| 203 | **Commands are not questions** | "Stop", "open my library", "start a focus timer", "next card" are matched on the device and never sent | S |

### One model, used more cleverly

| # | Item | Details | Size |
|---|---|---|---|
| 204 | **Think harder on the same model before changing model** | Haiku 5.5 can be told how much effort to spend, and thinking is switched off today. For the questions the router now sends to the second model ("step by step", "derive", "that's wrong"), try Haiku with thinking on at higher effort first. Same cache, and far below Sonnet's price. Thinking is billed as output, so measure it on item 179 | M |
| 205 | **Compare the second model fairly** | Haiku 5.5 with more effort against DeepSeek against Sonnet 5.6, on the hardest tenth of the test set, by cost per correct answer. Keep the winner as the "hard question" route | M |
| 206 | **Escalate on evidence, not on keywords** | Today a question over 40 words or containing "solve" goes to the stronger route. Better signals: the student says it was wrong; the model itself ends with an "unsure" tag; a quiz answer fails its check. Then retry once on the stronger route | M |
| 207 | **A learned router in place of word lists** | Label a few hundred real questions as easy or hard, and screen or no screen, and fit a small on-device classifier. No AI call, and it improves as labels are added | L |
| 208 | **Keep every prompt under 100,000 tokens** | Haiku 5.5 costs 5 times more above that size. The kept-subject limit (about 15,000 tokens) is safe; guard anything that could grow | S |

### Guard the bill on the server

| # | Item | Details | Size |
|---|---|---|---|
| 209 | **Allowance in cost, not in question counts** | 50 short questions and 50 long ones cost very different amounts. Give each student a daily budget in tokens, shown as "about 38 questions left" | M |
| 210 | **Spot odd use** | Flag an account spending far above its own average or everyone's, many accounts from one invite, the same request sent in a loop | M |
| 211 | **A price table with a date**, updated when prices change | The apps show cost per answer; a stale table gives wrong numbers | S |
| 212 | **What a student costs each month**, worked out from items 177 to 179 | At the README's ₹0.03 a question, 10 questions a day is about ₹9 a month and the full 50 a day about ₹45. Add speech, the server and the free tier to find the price a paid plan needs | S |
| 213 | **Name the current speech model** | The apps ask AssemblyAI for `u3-rt-pro`, which is retired. Such requests now go to a model at $0.45 an hour; `assemblyai-stt-3-7-realtime` costs $0.30. Ten seconds of speech cost about 12 paise, four times the answer. Change the name on the Mac and on Windows, after one live test that the messages look the same | S |

## Suggested order

1. **Get Windows running** (item 1) and measure all three apps (items 4, 62, 73, 129), and what each kind of request costs (items 177 to 179).
2. **Known security fixes** (items 6 to 9) on the desktop, and the phone's first review (item 127).
3. **Screen eye** (items 48 to 52) and the **network door** (item 55) on the desktop; **consent and delete my data** on the phone (items 119, 120) and its signing key (item 133).
4. **What a new Windows student meets first**: items 17, 18, 16, 20, 21, 34, 37, 38.
5. **Desktop to phone** (items 40, 115 to 118). Most of what makes the phone worth opening depends on it.
6. **Phone, daily use**: flashcards, camera questions, scanning, today's plan, the daily reminder (items 94 to 98), then items 99 to 111.
7. **Highlighting, first pass**: yellow with a dark edge, the highlighter band, pulses, marks that stay, clearing, and one set of timings (items 140, 146, 151 to 153, 156, 157, 166 to 168, 171, 172). Then the rest of section 12, with item 164 last because it is the largest.
8. **Cost, cheap wins first**: the shared warm cache (items 180 to 184), short answers and a real Stop (items 195, 196), repeats and commands answered on the device (items 199, 203). Then items 185, 186, 188, 191 to 194, 204 to 206. Items 187, 189, 198 and 207 are larger and need a decision.
9. **Memory and speed** fixes the measurements point at (items 63 to 72, 74 to 84, 130 to 132).
10. **Privacy controls**: items 53, 54, 56, 58 to 61, 121 to 126; then items 10 to 13.
11. **Daily study features on Windows**: items 19, 23, 24, 25, 28, 33, 35, 36.
12. **New on the desktop**: items 41 to 44.
13. **Large or needing a decision**: items 14, 26, 27, 29 to 32, 45 to 47, 57, 112 to 114, 139.
14. **Release work** (items 86 to 93, 134 to 138) and the smaller bugs (item 85).
