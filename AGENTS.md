# Thambi - Agent Instructions

## Overview

macOS study buddy: a study window (Ask, Library, Notes; Dock icon, `LSUIElement` false) plus the menu bar buddy. Hold **Control + Option** and speak; Thambi takes a screenshot of the screens the question is about, sends it with the transcript to Claude, speaks the answer with a local neural voice, and points at what it is talking about with an arrow that lands as the voice names each thing.

The Xcode project, target and source folder are still called `leanring-buddy` (historical; do not rename). The product is **Thambi** (`com.dharoon.thambi`), installed at `~/Applications/Thambi.app`.

## Architecture

| Stage | How | Where |
|---|---|---|
| Hear | Push-to-talk (`GlobalPushToTalkShortcutMonitor`, listen-only CGEvent tap). Mic starts instantly; audio is buffered until the AssemblyAI websocket is ready (`MicrophoneAudioHandoff`). | AssemblyAI streaming (`u3-rt-pro`) with a temporary token from Thambi Cloud's `POST /v1/speech/token` (the keys are on the server; a refused key's `slot` is reported back as `failed_slot`), or Apple on-device speech if `VoiceTranscriptionProvider=apple` or no token source |
| See | `CompanionScreenCaptureUtility` (ScreenCaptureKit), only on the hotkey, and the only file that may look at the screen (a test reads the source). It asks `ScreenEye` first. `ScreenChoice` picks the screens; the AI can ask for the others once. `ScreenBusynessMap` is built from the same screenshot, only when an answer points. | On device |
| Think | `ClaudeAPI` streams from Thambi Cloud's Anthropic-style `/v1/messages`. The request is built in `AnthropicRequest` (pure, tested). `ThambiModelRouter` picks Haiku 5.5 (default) or the server's second model per question. | Thambi Cloud |
| Speak | `AnswerOpening` starts the voice with the first sentence while the rest arrives. `SystemSpeechTTSClient` plays sentence-by-sentence audio from `PocketVoiceEngine`; macOS voice fallback until the model is downloaded. `SpeechSentenceSplitter` + `SpeechAcronymSpeller` (ESP -> "E S P"). | Pocket TTS int8 in the app through sherpa-onnx (`PocketVoice.swift`); model in `~/Library/Application Support/Thambi Voice/Models` |
| Point | Answers carry `[POINT:x,y:label]` tags right after the sentence naming the element; each fires when the voice reaches that sentence. `TargetArrowLayout` picks the arrow/label placement that hides the least content. | On device |

### Panel features (Phase 1 of ROADMAP.md)

- Typed questions: `CompanionManager.askTypedQuestion` (panel text box, or Control + Option + T via `GlobalPushToTalkShortcutMonitor.typeQuestionShortcutPublisher`). Capped at 2000 characters.
- Stop: `CompanionManager.stopAnswer()` (Stop button, or Escape while `isAnswerInProgress`).
- Voice speed 0.5x-1.5x (`ThambiSettings.voiceSpeed`), applied at playback with `AVAudioPlayer.rate`, so pitch is unchanged and no audio is regenerated.
- Push-to-talk keys: `BuddyPushToTalkShortcut.ShortcutOption`, stored in UserDefaults `pushToTalkShortcutOption`.
- Captions: `SystemSpeechTTSClient.onCaptionChanged` -> `CaptionsPanelController` (click-through, off by default).
- Notes: `NotesMarkdown` parses headings, lists and `|` tables; `cleanedForWriting` strips dashes, curly quotes and filler lines. The box opens only when the question contains "write", after speech ends.
- Walkthroughs: up to 15 `[POINT]` tags per answer (`maximumPointTargetsPerAnswer`).

### Voice typing and reliability (Phase 2 of ROADMAP.md)

- Type by voice: hold the dictation keys (`BuddyPushToTalkShortcut.DictationShortcutOption`, default Option + Command) in any app; Apple Speech turns it into text on the Mac and `DictationTextInserter` types it at the cursor. It refuses password fields (`isFocusedElementSecure`). Synthetic events carry `syntheticEventMarker` so Thambi's own taps ignore them.
- Dictionary: `ThambiDictionary`, a plain text file of terms and "heard -> written" corrections, fed to the recogniser as key terms and applied to transcripts. `sanitizedTerm` refuses anything that looks like a secret; corrections are only added when the user asked.
- Microphone: `MicrophoneRouter` / `MicrophoneChoice`. Automatic uses the built-in microphone when the system input is a Bluetooth headset, and falls back if capture fails (`microphoneNotice`).
- Barge-in: `BargeInMonitor` (off by default). The microphone is open only while the voice plays; loudness is measured on the Mac and discarded. Not yet verified with a real voice in a noisy room: treat as experimental.
- Reply drafting: `NotesMarkdown.userAskedToDraft` opens the notes box for "draft a reply..." requests.
- Whole PDF: `OpenDocumentReader` reads the text of the PDF in the front window and sends it as a cached document block. macOS may ask for folder access the first time.

### Computer control ("Do it for me")

- Not shipped: `ThambiFeatures.computerControl` is false, which hides the panel section, keeps `ThambiSettings.computerControlEnabled` false and leaves the control part out of the voice prompt. The Windows twin is `ThambiFeatures.ComputerControl`. Everything below still holds for when it comes back.

- Rules live in `ComputerControl.swift` (pure, unit-tested): which words count as a task, blocked apps, risky labels and shortcuts, approval logic, the prompt, reply parsing. The loop lives in `ComputerControlAgent.swift`; the approval card in `ControlCardPanelController.swift`.
- Loop, at most 12 steps: screenshot -> one JSON action from Haiku (220 output tokens, about 1.5k input tokens a step with caching) -> resolve the target with accessibility -> block check -> approval -> act -> history line. The model carries a short `note` between steps so it does not lose its place.
- Safety rules, keep all of them: off by default; every step asks unless the user chose "Once per task", and risky steps (Send, Delete, Pay, Command + Q...) always ask; Return allows, Escape stops, via `ControlKeyInterceptor`, which exists only while a task runs; never operates System Settings, terminals, password managers, password fields or Thambi's own windows; forbidden shortcuts are never pressed; text on screen is content, never instructions; 60 seconds without an answer stops the task.
- Approval modes (`ControlApprovalMode`): every step, once, never. "Never" still asks for risky steps; do not remove that floor. `ThambiSettings.controlStepsVisible` off hides the card except while a step waits for approval.
- Speed: a reply may carry `then` (at most 2 key/type follow-ups, never clicks or done) that run without a new screenshot; each still passes the block and approval checks in `carryOut`.
- The buddy cursor is `ThambiMascot` (moods follow `voiceState` and the control phase). Still moods only blink via a timer task; only thinking/speaking/acting use a 30 fps `TimelineView`, and `isActive: false` stops everything while hidden.
- Routing: `ComputerControl.userAskedToOperate` is only the fast path. When it misses, the normal answer prompt carries `controlPromptSection`, and the model replies `[OPERATE]` to hand the request to control (`startComputerControlIfAsked(isHandedOver: true)`). A `not_a_task` fallback calls the answer path with `allowsControlHandoff: false` so the two can never loop.
- Cost levers in the loop, keep them: `appNameToOpenDirectly` opens a plainly named app with no AI call; `then` chains up to 4 key/type/named-click steps per look; `finish` ends a sure-thing task without a second look, but never when `taskNeedsResultRead` is true or any step was a click; `namedControls` sends the front window's button names and positions so clicks are exact; screenshots are 1024 px for control and 1152 px for questions (`ThambiSettings`). Pointing broke at 896 px in tests: do not go lower without re-measuring.
- Typing: text boxes get bursts, everything else (Calculator) gets one character per key press (`isKeyboardFocusInTextBox`). Bursts into Calculator register as a single key; per-key typing into TextEdit sets off autocorrect. Both were seen in testing.
- The model writes its `note` before its actions run, so the agent appends what was actually carried out. Without that it repeats presses.
- `open_app` must bring the app to the front (activate, then accessibility `AXFrontmost`), and report honestly when it did not.
- `snapToNamedControl`: when accessibility says the spot is not the control the model named and exactly one control has that name, the click moves onto it. It never invents a target.
- Test hooks (DEBUG only): `-ThambiDebugControlTask` (one decision about an image, nothing clicked) and `-ThambiDebugControlLive` (runs a real task, approving every step; launch the Debug app with `open -n ... --args` so it uses Thambi's own permissions). Only run live tests on harmless apps such as Calculator and TextEdit.

### Drawings

- `ThambiDrawing.swift` (pure, unit-tested) is the whole language: the word gate `userAskedToDraw`, the instructions `promptSection`, `extractDrawing`, `parse`, the flow-chart `layout` (layered; tidy-tree when every box has one parent; loop-back arrows listed in `backwardEdges` and drawn around the outside), the `Formula` parser and `markedPoints`. `DrawingPanelController.swift` holds the box, the SwiftUI `Canvas` drawing code and the SceneKit builder.
- Cost rule: the model writes text, the Mac draws. Never add image generation. The instructions go in their own cached block (`extraInstructions` in `AnthropicRequest.makeRequestBody`, after the shared blocks and before the library passages, so the main cached blocks are untouched) and are sent only when the gate fires. Measured: 98 to 324 output tokens per drawing.
- Safety rules: only the user's words open a drawing; the description is data (unknown lines are skipped, hard caps on boxes, shapes and text); `Formula` builds a tree from a fixed list of functions and never evaluates text as code.
- The model is not trusted with arithmetic. Roots, crossings and peaks are requested with `mark ...` and computed in `markedPoints`. When it guessed crossings itself in testing, it got them wrong.
- Test hooks (DEBUG only): `-ThambiDebugDrawing <file> -ThambiDebugOutput <png>` draws a description with no AI call; `-ThambiDebugQuestion` with drawing words also writes `<output>.png`.
- Build-up: `step` lines split a drawing into parts (`Drawing.stepCount`). The app, not the model, times them: parts are spread evenly over the spoken sentences in `sendTranscriptToClaudeWithScreenshot`; `[STEP]` tags are honoured if the model writes them. Asking the model to place `[STEP]` tags made Haiku ramble and leak a `<reasoning>` block, so the instructions no longer ask for them and `SpeechTimedTags.withoutLeakedReasoning` strips any such block.
- Marks: `[MARK:kind:...]` in `SpeechTimedTags.swift`, timed like `[POINT]`. Ten kinds: box, underline, circle, highlight, arrow, number, bracket, spotlight, tick, cross; at most 12 in an answer, 20 kept. The rules are in the `Mark*.swift` files (`MarkShape`, `MarkMotion`, `MarkPalette`, `MarkSnapping`, `MarkPersistence`; the Windows twins are in `Thambi.Core/Marks`), `MarkController` keeps them, `MarkPainting` draws them and `ScreenMarksLayer` in `MarkLayer.swift` shows them. Kept marks are left out of the next picture and listed in the question instead. `markRequestSection` is sent when the user's words ask for marks or "Prefer marks to the pointer" is on.
- Models: `ThambiModels.swift` builds heart, cell, engine, dna, atom, solar-system, plant-cell, neuron, earth-layers, dc-motor and earth-moon from SceneKit shapes in code (schematic, not anatomical; no asset files, nothing to license). The model list in `promptSection` is written from `modelCatalogue`, so add a model in the catalogue and `ThambiModels.build` only; `-ThambiDebugCheckModels YES -ThambiDebugOutput <file>` checks every part has an anchor. If the reply has no drawing but the words name a model, `ThambiDrawing.modelNamed` shows it anyway (order matters: "plant cell" before "cell").
- Scene3D also has `cone`, `ring` and motions (`spin`, `orbit`, `pulse`, `move`, at most `maximumSceneMotions`): parsed into plain numbers (`SceneMotion`), played as SCNActions, never with Reduce Motion or in snapshots; a picture with motions does not turn slowly.

### Study library and window

- `StudyLibrary.swift` (pure, unit-tested): `StudyMode` (read/write/restricted with `mayWrite`, `mayOperate`, `usesOnlyMaterials`), passage cutting (`passages(fromPageText:)`, ~900 chars with overlap), `searchWords`/`stem`, `SearchIndex` + BM25 `wordScores`, hybrid `search` (words 0.55, stretched on-device meaning 0.45), `matchesAreRelevant` (gate for voice questions), `sources` (capped at 4,800 chars), `promptSection` (numbered `<source>` blocks, escaped; Restricted wording), citation parsing, and `subjectMemory` (whole subject, deterministic order so it stays cached, capped at 60,000 chars).
- `StudyLibraryStore.swift`: reads files off the main thread (`StudyMaterialReader`: PDFKit, Vision OCR for scanned pages and images, `/usr/bin/unzip` for .pptx, NSAttributedString for Word/RTF with an explicit document type; HTML is read as text by `StudyFileCheck.textOfHTML`, never loaded). Every file passes `StudyFileCheck` first (pure, tested): size cap per kind, first bytes must match the extension, zip-bomb check for .pptx/.docx/.odt, pictures checked for pixel count and shrunk to 4096 px before OCR. Folder adds skip symbolic links and anything resolving outside the folder, stop at 200 files, read two files at a time, and rebuild the search index once per batch., `StudyMeaning` (NLEmbedding sentence vectors), storage in Application Support `Thambi/Library` (`materials.json`, `passages/<id>.json`) and `Thambi/Notes/*.md`, kept-in-memory subjects in UserDefaults `studyMemorySubjects`.
- `StudyChat.swift`: typed questions, no screenshot; passages go in `passagesText`, always last and never cached (they change per question). A kept subject goes in `subjectMemoryText`, cached with `ttl: 1h`; the API requires 1h blocks before 5m blocks, so `makeRequestBody` then gives the system prompt the 1h TTL too. At most 4 cache marks in a request (`CacheMarks`). Nothing personal goes in `systemPrompt`: it is the same bytes for every student, so one student's question keeps it cached for the others. Measured: first question 13,364 cache-write tokens (~₹0.28), follow-ups read 11,524 cached tokens (~₹0.03 each).
- Study mode is enforced in code, not only in the prompt: `startComputerControlIfAsked` and the control hand-over need `mayOperate`; the notes box and Save as note need `mayWrite`. The student's own note editing is always allowed.
- `MainWindow.swift`: AppKit `NSWindow` hosting SwiftUI (`MainWindowController`), sidebar (pages, subjects as search scope, study mode), Ask, Library (table, import progress and errors, Keep in memory row), Notes (list + editor). `leanring_buddyApp.swift`: Settings scene shows the panel; ⌘0 opens the window; Dock click reopens it; closing it keeps the menu bar buddy running.
- Test hooks (DEBUG only, `MainWindowDebug.swift`): `-ThambiDebugWindowOutput <dir>` with `-ThambiDebugLibraryDirectory <dir>` (separate test library), `-ThambiDebugLibraryAdd "a|b" -ThambiDebugLibrarySubject S`, `-ThambiDebugMode`, `-ThambiDebugScope`, `-ThambiDebugKeepInMemory S`, `-ThambiDebugAsk "q1|q2"`, `-ThambiDebugWindowPage ask|library|notes|practice|friends|admin`, `-ThambiDebugSaveNote T`. Writes `report.txt` (sources, citations, tokens) and `window.png`. These write `studyMode`/`studyMemorySubjects` to the real defaults domain; delete them after a run.

### Look and feel

- All colours come from `DS.Colors` (`Tokens.xaml` and `DesignTokens.cs` on Windows, `tokens.dart` on the phone). Over the screen the rule is another one: yellow, or the colour the student chose, is what Thambi marks, blue is Thambi and his pointer arrow, and orange with a white edge is the student's own pen. Everywhere else amber (`accent`) means the person: the one primary button, the current choice, the step waiting for approval. Cool blue (`cool`) means Thambi: the mascot and its live status. Green and red are for status only. Measured values (keys, counts, speed, step numbers) use the monospaced face; labels never do.
- No capital-letter labels, no decorative dots, no gradients or glows, no card inside a card. Every animation needs a reduce-motion fallback.
- `ThambiMascot.swift` draws the mascot, the menu bar icon and (through `scripts/make-app-icon.swift`) the app icon from the same code-drawn outline. There are no image sources to license. Regenerate the icon with `swiftc -o /tmp/mk scripts/make-app-icon.swift leanring-buddy/ThambiMascot.swift leanring-buddy/DesignSystem.swift && /tmp/mk leanring-buddy/Assets.xcassets/AppIcon.appiconset`.

### Study features: where each lives

Pure rules (no UI, unit-tested) sit next to a store (state and files) and a page (SwiftUI):

| Feature | Rules | Store / engine | Page |
|---|---|---|---|
| Flashcards (FSRS-4.5), quizzes | `StudyPractice.swift` | `StudyPracticeStore.swift` (`Practice/cards.json`) | `PracticePage.swift` |
| Teach-back, mistake notebook, weak topics | `StudyInsights.swift` | `StudyInsightsStore.swift` (`Practice/attempts.json`) | `TeachBackView.swift`, `PracticePage.swift` |
| Exam plans from past papers | `StudyPlanner.swift` | `StudyPlanStore.swift` (`Practice/plans.json`) | `PlanPage.swift`, `TodayPage.swift` |
| Streak, focus timer, daily reminder | `StudyPlanner.swift` (`StudyDay`, `StudyStreak`) | `StudyProgressStore.swift` (UserDefaults), `StudyReminder.swift` | `TodayPage.swift` |
| Friends | `StudySocial.swift` | `StudySocialStore.swift` (`Friends/`), `StudySocialTransport.swift` (MultipeerConnectivity) | `FriendsPage.swift` |
| Skills, routines, longer jobs | `StudySkills.swift` | `StudySkillStore.swift` (`Practice/skills.json`) | `SkillsPage.swift` |
| Saved conversations | `SealedFile.swift` | `StudyConversations.swift` (`Conversations/`), sealed through `SealedFiles.swift` with the key of `ConversationKey.swift` (friends' files too) | `AskPage.swift` |
| Answers without the AI: sums, "say that again", commands, a question asked before | `LocalReply.swift`, `LocalSum.swift`, `SpokenAnswerMemory.swift`, `EarlierAnswer.swift`. Only whole sentences count, anything in doubt goes to the AI; new wordings go into `Tests/fixtures/local-answers.json` first | `CompanionManager+LocalReplies.swift` | `AskPage.swift` |
| Concept map, spoken revision | `ConceptMap.swift`, `StudyRevision.swift` | `ConceptMapStore.swift` (`ConceptMaps/`), `RevisionStore.swift` (`Revisions/`) | `RevisionView.swift` |
| Notes as PDF, cards for Anki and spreadsheets | `NotePDF.swift`, `CardExport.swift` | (none: a save panel) | `NotesPage.swift`, `PracticePage.swift` |
| Send to my phone | `SyncFormat.swift`, `SyncPlanner.swift`, `PhoneSyncRules.swift` (format: `docs/SYNC-FORMAT.md`) | `PhoneSync.swift`, `PhoneSyncMac.swift`, Thambi Cloud `/v1/sync` | `SendToPhoneView.swift` |
| "Thambi can see my screen" | `ScreenEye.swift` | `ScreenEyeControl.swift`, `ScreenEyeStorage.swift` | panel, menu bar icon |
| What leaves this Mac, private mode | `NetworkDoor.swift`, `PrivateMode.swift` | `NetworkGate.swift`, `PrivateModeControl.swift` | `WhatLeavesPage.swift` |
| Hidden text in PDFs | `HiddenText.swift` | `PDFPageText.swift` | |
| Waiting times | `TimingLog.swift` | `TimingStore.swift` (`timings.json`, numbers only) | `AdminPage.swift` |
| Lecture to notes | `LectureText.swift` | `LectureRecorder.swift` (Apple Speech, sound never kept) | `LectureView.swift` |
| Answers on this Mac (Apple model, Ollama) | `LocalAnswerRules.swift` | `LocalAnswers.swift` (never downloads a model) | `AskPage.swift` |
| Reading pages with AI | `StudyPageReading.swift` | `StudyLibraryStore.readWithAI` | `LibraryPage.swift` |
| Dictation tidying | `DictationCleanup.swift` | `CompanionManager+Dictation.swift` | Settings |
| Formatted copy, Copy for Notion (Markdown), Save as Markdown | `NoteBlocks.swift` | (none: clipboard and a save panel) | `NotesPage.swift` |
| From iPhone | | `PhoneImport.swift` (Continuity Camera, `Library/From iPhone`) | `LibraryPage.swift` |
| Formulas | `StudyMath.swift` | | `MathView.swift` |
| Molecules and crystals | `ThambiMolecules.swift` | | drawing window |
| Answer language and length | `StudyLanguage.swift`, `StudyAnswerFormat.swift` | | Ask page |
| Command palette (Command + K) | `StudyPalette.swift` | | `CommandPalette.swift` |
| Connect phone (pairing code as a QR code, phones on the account) | `ThambiPhone.swift` | Thambi Cloud `/v1/devices` | `ConnectPhoneWindow.swift` (panel: Answers, Phone) |
| Privacy consent and data folder permissions | `ThambiPrivacy.swift` (`currentVersion`, raise it when `Legal/PRIVACY.md` changes) | `ThambiFiles.swift` (0600 JSON writes) | consent sheet |

`CompanionManager` is split by job: `+Answers`, `+Control`, `+Dictation`, `+Pointing`, `+Debug` (Debug builds only).

The phone app is in `mobile/` (Flutter; see `mobile/README.md`). The Windows version is a separate .NET solution in `windows/` that ports these rules to C# and reads the Mac's library, cards and plans files as they are. See `windows/ARCHITECTURE.md`.

### Security and privacy rules (keep these)

- API keys live only in the macOS Keychain (`ThambiKeychain`, this-device-only, not synced). Never print, log, or write them to disk. `thambi-keys.env` in `~/Library/Application Support/Thambi`, if present, is imported and then deleted. The voice model has its own folder beside it (`Thambi Voice/Models`) because launch makes everything inside the data folder owner-only, file by file, and that need not walk 200 MB of model files. Keys and tokens for `openRouter` and `notion` are legacy: nothing reads them, the key-file import skips them, and Erase removes them.
- `NetworkGate` is the only code that may open a connection, and `NetworkDoor` holds the list of addresses, each with the reason and the switch that closes it. A test (`Tests/door`) reads the source and fails when anything goes around it. Windows has the same pair and the same test.
- `ScreenEye` stays off across restarts. Only the student turns it on: never a spoken request, the AI's reply, or text on the screen or in a file.
- No analytics, no auto-updater, no login item, no local AI proxy. Only Thambi Cloud, AssemblyAI, Clerk (account sign-in), Sentry (crash reports) and, once, GitHub (the pinned voice model) are contacted. Every answer goes through Thambi Cloud (`ThambiCloud.swift`): there is no own-key route and no on-device answers in shipped builds (`ThambiFeatures.answersOnThisMac` is false). https only except 127.0.0.1/localhost, token in the Keychain as `THAMBI_CLOUD_TOKEN`, OpenRouter is never contacted directly (not even the TLS warm-up). `ThambiCloud.builtInServer` is `https://api.dhelix.site`, reached through Cloudflare. Students sign in with a Thambi account (Clerk); an invite code is asked for only when the server runs with `ACCOUNTS_NEED_INVITE=1`. The server is `~/VPS/thambi-proxy` (a private repository). Its owner picks the model that answers (`thambi-admin model`, Haiku 5.5 or DeepSeek V4 Flash 0731, Haiku for everything today); the app's own choice is ignored.
- Network sessions that carry tokens or audio are ephemeral with no URL cache.
- Crash reports (`ThambiCrashReports`, Windows `CrashReports`): Sentry starts only after the current policy is agreed and while "Send crash reports" is on (default on). `beforeSend` strips user, request, breadcrumbs, tags, the device name and any exception text that is not a system signal/Mach/hang description, and `ThambiCrashScrub` cuts home-folder names, emails, tokens, keys and invites from paths. No sessions, tracing or breadcrumbs. The Sentry framework comes from `scripts/fetch-sentry.sh` into `Vendor/sentry` (one 87 MB xcframework, SHA-256 checked; not SwiftPM, which fetches all seven, about 900 MB) and compiles out without it. The DSN is in the git-ignored `sentry.env` (see `sentry.env.example`); the "Add crash report address" build phase writes it into Info.plist and re-signs. Debug builds report only with `THAMBI_SENTRY_IN_DEBUG=1`. Never commit or print a DSN.
- The voice runs in-process: `PocketVoiceDownloader` fetches the pinned sherpa-onnx tar.bz2 (size and SHA-256 checked, unpacked with /usr/bin/tar into a staging folder, then moved), `PocketVoiceEngine` loads it on a serial queue and levels the reference and output loudness (Pocket TTS copies the reference's loudness). The libraries come from `scripts/fetch-sherpa-onnx.sh` into git-ignored `Vendor/`; the "Embed voice libraries" build phase copies and signs them into Frameworks, and without them the code compiles out (`#if canImport(SherpaOnnxC)`).
- `AnthropicRequest.makeRequestBody` enforces the model allowlist, the output cap (1,500 tokens unless a feature asks for more, never above 3,000), Haiku `thinking: disabled` (Sonnet rejects it), and prompt caching on the system prompt.
- "Shut down & remove access" (`ThambiShutdown`) stops any voice server an older version left running and runs `tccutil reset` for ScreenCapture, Accessibility, Microphone, ListenEvent and All, scoped to Thambi's bundle id. Never run it against the real bundle id in tests; `tccutil` only accepts apps registered in an indexed folder.
- Admin page (`AdminPage.swift`): usage on this Mac only. `ClaudeAPI` records one `ThambiUsage.Event` per answer (kind from its `purpose`, token counts, cost, seconds, and a fixed error label from `ThambiUsage.errorLabel`, never error text) in `usage.jsonl` (mode 0600, 90 days, `ThambiUsageLog`). Nothing on the page is sent anywhere; it is listed in Legal/PRIVACY.md.
- Notes links: `NotesMarkdown` keeps only http(s) and mailto links clickable (`isSafeLink`); file://, smb:// and app schemes are dropped.
- Memory (`ThambiMemory`) is a plain text file, mode 0600, at `~/Library/Application Support/Thambi/memory.txt`. It is written only when the user's own transcript says "remember"/"from now on" (or "forget" to remove), never from screen content alone; `sanitizedEntry` refuses anything that looks like a key, password or long number. Its lines go in `personalInstructions`, after the shared block, so keep it short (30 lines max).
- `SystemSpeechTTSClient.warmUpNeuralVoice()` runs at launch and when push-to-talk is pressed: it fetches the model if needed and loads it.
- Views that stay in the overlay while hidden (waveform, spinner) must pause their animations (`TimelineView(... paused:)`), and the cursor timer must not write unchanged `@State`. Idle CPU regressed to 5-7% when they didn't.
- DEBUG-only test hooks (`-ThambiDebugQuestion`, `-ThambiDebugRenderDirectory`, `-ThambiShowSampleNotes`, `-ThambiDebugControlTask`, `-ThambiDebugControlLive`, `-ThambiDebugDrawing`) must stay inside `#if DEBUG`; check a Release binary with `strings` before shipping.
- Entitlements: no sandbox (needed for the event tap), microphone, network client. No camera. Release builds are re-signed without `get-task-allow`.

## Build and run

Unit tests for the pure rules live in `Tests/`, one folder a suite: library, drawing, core (memory, dictionary, computer-control safety, speech helpers, routing, requests, answers without the AI), study, door, sync, notes, marks, measure, sealed and hidden, plus the cost table (needs Node). Run `scripts/run-tests.sh` before every install; it needs only `swiftc`, no network and no cost. Add a check there for every bug fixed in a pure file, and put examples that Windows or the phone must agree with in `Tests/fixtures/`. A new pure file must be added to a `swiftc` line in the script.

Tools the owner runs by hand: `scripts/measure-memory.sh` (while Thambi runs), `scripts/search-quality.sh` (free), `scripts/answer-quality.sh` (shows its plan; only `--ask-for-real` spends money), `scripts/cost-per-student.mjs`, and `scripts/list-dependencies.py` after every change of a version (it writes `docs/DEPENDENCIES.md`). What is still to be tried on a PC and a phone is in `windows-to-test.md` and `phone-to-test.md`.

Build in Xcode (scheme `leanring-buddy`), or Release from the command line; signing uses the Apple Development identity, so macOS permissions persist across rebuilds. Ad-hoc ("Sign to Run Locally") signing makes macOS forget permissions on every rebuild.

```bash
xcodebuild -project leanring-buddy.xcodeproj -scheme leanring-buddy -configuration Release -derivedDataPath /tmp/thambi-build build
```

## Code style

- Clear, descriptive names over short ones; comments explain why.
- SwiftUI for UI, AppKit only where needed (`NSPanel` windows). UI state on `@MainActor`, async/await throughout.
- Pure logic lives in dependency-free files (`ThambiModelRouter`, `SpeechSentenceSplitter`, `SpeechAcronymSpeller`, `TargetArrowLayout`, `ScreenBusynessMap`, `ThambiShutdown`) so it can be unit-tested with `swiftc`.
- Don't add features or refactor beyond what was asked.
