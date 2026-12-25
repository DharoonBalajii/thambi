# Fixes to be made

Found in a whole-codebase review on 2026-12-09 (Mac app in `leanring-buddy/`, Windows port in `windows/src/`). Ticked items are fixed; the others are open. Tests were green at the time of the review: Mac rule tests (core 190, study 290, library, drawing) and Windows portable tests (350 + 127).

- **Checked**: the code was read again and the problem is confirmed.
- **Reported**: found by a reviewer, not yet re-checked line by line. Confirm before fixing.

Tick an item when it is fixed and has a test where the logic allows one.

---

## 1. Bugs that lose data or break a feature

- [x] **Mac: the last change can be lost on quit** (Checked)
  - Where: `leanring_buddyApp.swift:162` (`applicationWillTerminate`), `ThambiFiles.swift:33`, `ScreenPrivacy.swift:128-134`
  - `ThambiFiles.write` queues writes on a background queue and `waitForWrites()` is never called. Review a card, tick a task, or record an attempt, then Command + Q at once, and the write never lands. `eraseEverything` deletes the folder while queued writes can still recreate it, so erased data can come back.
  - Fix: call `ThambiFiles.waitForWrites()` in `applicationWillTerminate` and before `removeItem(baseDirectory)` in `eraseEverything`.

- [x] **Mac: unsaved note edits disappear when leaving the Notes page** (Checked)
  - Where: `NotesPage.swift:146, 163, 223-252`; `MainWindow.swift:152` (`.id(page)` destroys the page)
  - The draft lives only in `@State`. Only Save, picking another note, or New note saves it. Switching page, Command + W or Command + Q loses it. The 0.6 s `asyncAfter` re-select can also pick the wrong note if the read is slow, and the next save then overwrites it.
  - Fix: `if isDirty { save() }` on `.onDisappear` and on window close / terminate; ideally a debounced autosave about 2 s after the last edit.

- [x] **Mac: an unreadable save file starts the store empty, and the next save overwrites it** (Reported)
  - Where: `StudyPracticeStore.swift:111-113`, `StudyPlanStore.swift:71-73`, `StudyInsightsStore.swift:46`, `StudySkillStore.swift` (~48), `StudyLibraryStore.swift:325-336`, `StudySocialStore.swift:63-69`
  - Synthesized `Codable` makes every stored property a required key, so adding one field in an update makes the whole file fail to decode. The store stays `[]` and the next add writes over the old file. The library drops a material whose passages fail to decode, and the next list save makes that permanent.
  - Fix: on decode failure move the file aside to `*.corrupt-<date>`; give new fields `decodeIfPresent` or optionals; keep a material even when its passages can't be read.

- [x] **Mac: unordered detached saves can write an older snapshot over a newer one** (Reported)
  - Where: `StudyLibraryStore.swift:362-367` (`saveMaterialsList`), `StudySocialStore.swift:83-87`, `OnlineChatStore.swift:573-585`
  - `Task.detached` writes have no order. Two imports finishing close together can leave the older `materials.json` on disk; the newer material is gone on relaunch and its passages file is orphaned.
  - Fix: route these saves through `ThambiFiles.write` (serial queue, 0600 permissions).

- [x] **Windows: one damaged passages file empties the whole library** (Checked)
  - Where: `windows/src/Thambi.Services/Library/StudyLibraryStore.cs:195-239`
  - `Load()` builds locals and assigns them only after the loop, so one `JsonException` leaves `_materials` empty. The next import's `Save()` then rewrites `materials.json` with only the new item. `WritePassages` uses plain `File.WriteAllText` (not temp-then-move), which is how half-written files appear.
  - Fix: catch per material and skip only the bad one; write passages through temp-then-`File.Move`; rename an unreadable `materials.json` to `.bad` instead of overwriting it.

- [x] **Mac: voice questions break after a new user signs in** (Checked)
  - Where: `BuddyTranscriptionProvider.swift:38-57`, `BuddyDictationManager.swift:448-452, 488`
  - The speech service is picked once at launch. With no token at launch it picks Apple Speech, and the only reload is in `CompanionManager+Control.swift:35`. A user who signs in during onboarding stays on Apple Speech (which needs speech-recognition permission AssemblyAI does not) until relaunch. After sign-out AssemblyAI stays selected.
  - Fix: call `reloadTranscriptionProvider()` on `ThambiCloud.changedNotification` and `ThambiAccount.changedNotification`, or pick the provider per session.

- [x] **Windows: pressing the talk keys again quickly ruins the next question** (Reported)
  - Where: `windows/src/Thambi.Core/Ask/PushToTalkSession.cs:147`, `windows/src/Thambi.Platform.Windows/Hosting/ThambiHost.cs:187`
  - Signals run fire-and-forget, `FinishAsync` clears `_utterance` early, and one shared `AudioHandoffBuffer` is reset by the old finish while the new question records. The second question arrives empty or cut, and the first answer can speak over it.
  - Fix: a fresh `AudioHandoffBuffer` per utterance, or serialise the signal handlers; check `_utterance` is still this call's before asking.

- [x] **Mac: an offline question hangs for up to 5 minutes with no spoken error** (Checked)
  - Where: `ClaudeAPI.swift:46`
  - `waitsForConnectivity = true` stops the request timeout from starting while offline, so it waits for the 300 s resource timeout.
  - Fix: set it to `false`, or wrap the call in a ~15 s connect timeout.

- [x] **Windows: a 2-second screenshot timeout fails the whole question** (Checked)
  - Where: `windows/src/Thambi.Platform.Windows/Capture/WindowsScreenCapturer.cs:85, 127-129`
  - The 2 s timeout throws `OperationCanceledException`, which is rethrown as if the user cancelled, so BitBlt is never tried. Happens with a sleeping monitor, remote sessions or protected content.
  - Fix: `catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }` and let the timeout fall through to BitBlt.

- [x] **Windows: the on-device recogniser drops what it already heard** (Checked)
  - Where: `windows/src/Thambi.Platform.Windows/Speech/WindowsSpeechTranscriber.cs:68`
  - `WaitAsync(3 s)` throws `TimeoutException`; only `InvalidOperationException` is caught, so the session logs a failure and uses `""`.
  - Fix: catch `TimeoutException` and return the text gathered so far.

- [x] **Windows: AssemblyAI socket open has no timeout** (Reported)
  - Where: `windows/src/Thambi.Services/Transcription/AssemblyAITranscriber.cs:124-125`, `PushToTalkSession.cs:134`
  - A stalled connect leaves the buddy on "Thinking" and the fallback to on-device speech never runs.
  - Fix: link a `CancelAfter(~6 s)` in `OpenAsync`, or bound `await opening`.

- [x] **Mac: AssemblyAI websocket open has no timeout and can't be cancelled** (Reported)
  - Where: `AssemblyAIStreamingTranscriptionProvider.swift:328-350`, `BuddyDictationManager.swift:773-801`
  - If the server upgrades and then stays silent, `open()` never returns and the socket and task leak.
  - Fix: race `open()` against ~8 s and cancel the websocket task on timeout.

- [x] **Windows: the app can crash at launch with no window** (Reported)
  - Where: `windows/src/Thambi.Services/Security/EnvKeyImporter.cs:48-49`, `windows/src/Thambi.App/App.xaml.cs:49, 68-76`
  - A locked `.env`/keys file (antivirus) or a Credential Manager failure throws from the `ThambiHost` constructor. `Quit()` calls `Host.Dispose()` with no try/finally, so a throwing dispose leaves the single-instance mutex held.
  - Fix: try/catch and log around the import; try/finally around dispose that always reaches `Exit()`.

- [x] **Windows: a failed settings write leaves memory and disk out of step** (Reported)
  - Where: `windows/src/Thambi.Services/Storage/FileStores.cs:30-36, 137-150`
  - `SettingsStore.Update` sets `_current` before writing; a write failure skips `Changed`, so the UI shows the new value while the keyboard hook keeps the old one. `FileTextStore.Save` always uses `Path + ".tmp"` with no lock, so two saves collide.
  - Fix: write first, assign on success; use a unique temp name or a lock.

- [x] **Windows: Library import save can crash the app** (Reported)
  - Where: `windows/src/Thambi.App/Pages/LibraryPage.xaml.cs:69-95`, `StudyLibraryStore.cs:120`
  - `Save()` is outside the try/catch and `OnAddFiles` is `async void`, so a disk-full or locked-file `IOException` crashes the app.
  - Fix: wrap the save, or catch in the handler.

- [x] **Mac: the error apology keeps talking over the next question** (Checked)
  - Where: `CompanionManager.swift:159, 650`, `CompanionManager+Answers.swift:557-560`
  - `errorSpeechSynthesizer` is only stopped in `stopAnswer()`. Retrying straight after "Sorry, I couldn't get an answer" lets the microphone pick up the apology.
  - Fix: stop it in the push-to-talk press handler and at the start of `sendTranscriptToClaudeWithScreenshot`.

---

## 2. Security and privacy

- [x] **Type by voice can type into a password field** (Reported)
  - Where: `DictationTextInserter.swift:64-93`
  - The secure-field check runs once, then text is typed in 16-unit chunks with sleeps. Moving focus to a password field mid-typing sends the rest there.
  - Fix: re-check `isFocusedElementSecure` and the frontmost app every few chunks; abort on change.
  - Done: before every few characters, and before each line break, Thambi looks again where the keyboard is, and stops at a password field or another app (`DictationTextInserter.reasonToStop`, tested).

- [x] **Any same-user app can redirect the server** (Checked)
  - Where: `ThambiCloud.swift:38-44`
  - A saved `thambiCloudServer` default overrides `builtInServer` in release builds, so `defaults write` sends the bearer token and screenshots to any https host.
  - Fix: honour the override only in DEBUG builds (or when `builtInServer` is empty).
  - Done: a saved address counts only in builds made for testing (`ThambiCloud.resolvedServer`, tested).

- [x] **Spoken questions are printed to the log** (Checked)
  - Where: `CompanionManager.swift:770`
  - Contradicts the "words are never logged" rule used for dictation.
  - Fix: remove the print or log only the length.
  - Done: only the number of characters is printed.

- [ ] **Clerk sign-in key is a test key** (Checked)
  - Where: `ThambiAccount.swift:29` (`pk_test_…`)
  - Confirm this is intended before a public release; production should use a `pk_live_` instance.

---

## 3. Speed and efficiency

### Mac

- [x] **Streaming answers re-parse every visible message on every chunk** (Reported)
  - Where: `AskPage.swift:295-300, 487-545`, `StudyChat.swift:171`
  - Every `ChatMessageView` observes the whole chat, and `AnswerTextView.body` re-runs segment splitting, `StudyMath.pieces`, `NotesMarkdown.lines`, regex compiles and `AttributedString` markdown parsing per token.
  - Fix: pass plain values into `ChatMessageView`; make `AnswerTextView` equatable or cache parses by text; coalesce chunk updates to 10-15 Hz; hoist regexes to `static let`.
  - Done: messages are compared by their values, so only the one being written is drawn, at most twelve times a second and always up to its last piece (`StreamGathering.swift`). What was read from an answer is kept by its text (`AnswerParts.swift`), and patterns are compiled once.

- [x] **Screenshot path adds 0.3-0.8 s per question** (Reported)
  - Where: `CompanionManager+Answers.swift:135`, `CompanionScreenCaptureUtility.swift:24, 88-115`, `ClaudeAPI.swift:9, 238-263`
  - Capture starts only after the final transcript, displays are captured one at a time, and JPEG encoding, base64 and the 1-3 MB JSON body are built on the main actor.
  - Fix: start capture on key release in parallel with finalising the transcript; capture displays in a `TaskGroup`; encode and build the body off the main actor (`nonisolated` / `Task.detached`).
  - Done: the pictures are taken as the keys are let go, while the words are still being written down, only of the screens that matter, and are encoded off the main thread. The time saved is still to be measured.

- [x] **Whole window redraws every second during a focus session** (Reported)
  - Where: `StudyProgressStore.swift:64` (`@Published now`), `MainWindow.swift:132, 144`, `MainSidebar.swift:176`
  - Fix: drop `@Published` from `now`; drive the sidebar row and widget with `TimelineView(.periodic(from:by: 1))`; stop observing the timer in `MainWindowView`.
  - Done: only the clock in the sidebar follows the time (`FocusClock`); the window no longer watches the timer.

- [x] **Permission check republishes every 1.5 s when nothing changed** (Reported)
  - Where: `CompanionManager.swift:462-492, 560`, `WindowPositionManager.swift:82`
  - Fix: assign only when the value differs; write UserDefaults only on the false-to-true change.
  - Done: only a change is published or saved, and once everything is allowed the look comes every 10 s and when Thambi comes to the front.

- [x] **Overlay polls the mouse at 60 Hz on every screen, always** (Reported)
  - Where: `OverlayWindow.swift:465-496`
  - Fix: use `mouseMoved` global and local `NSEvent` monitors instead of polling.
  - Done: already gone with the highlighting work (`MouseFollower.swift`); it now also follows the mouse over Thambi's own open menus.

- [x] **Pointing map is built for every answer** (Reported)
  - Where: `CompanionManager+Answers.swift:139-146, 343`
  - It re-decodes the JPEG and runs an edge pass per screen even with no `[POINT]` tags, and isn't cancelled with the answer.
  - Fix: build it only after targets are parsed, from the original `CGImage`.
  - Done: it is built only when an answer names a place or marks are showing, off the main thread, and is cancelled with the answer.

- [x] **Quitting freezes the main thread for 0.3-1.5 s** (Reported)
  - Where: `ThambiShutdown.swift:60-65`, `CompanionManager.swift:804-805`
  - Six synchronous `Process.waitUntilExit` calls on the main actor.
  - Fix: run them off the main thread with a short overall deadline.
  - Done: the six commands run side by side off the main thread and share half a second. One that is slower finishes by itself after Thambi has quit.

- [x] **AssemblyAI tokens are minted more than needed** (Reported)
  - Where: `AssemblyAIStreamingTranscriptionProvider.swift:81-96, 168`
  - Each press and a 270 s loop (for 20 minutes after use) mint tokens without checking a fresh one is stored.
  - Fix: skip the prefetch when the stored token is under ~150 s old.
  - Done: a ready token is replaced only once it is 150 seconds old, and pressing the keys fetches none by itself.

- [x] **Hidden drawing panel may keep SceneKit running** (Reported)
  - Where: `DrawingPanelController.swift:47-49, 641`
  - Fix: in `close()`, clear `drawing` or set `isPlaying = false` and `scene = nil`.
  - Done: closing the drawing stops the scene and lets go of its views; opening it builds them again in the same place.

- [x] **Streak is recomputed on every render** (Reported)
  - Where: `StudyProgressStore.swift:23`, `PracticePage.swift` (~500), `TodayPage.swift:42`
  - Fix: store the streak and recompute it in `markActive`.
  - Done: it is stored, and counted again when something is studied, the day changes or the phone brings days.

### Windows

- [x] **Each screenshot is copied three times at full resolution** (Reported)
  - Where: `windows/src/Thambi.Platform.Windows/Capture/WindowsScreenCapturer.cs:130-138`
  - About 100 MB of temporary allocations per question per 4K monitor, before the model call.
  - Fix: read pixels in place with `LockBuffer` + `IMemoryBufferByteAccess`, or rent from `ArrayPool`.

- [x] **Draw-while-talking allocates full-screen bitmaps on every press** (Reported)
  - Where: `windows/src/Thambi.Platform.Windows/Overlay/SketchSurface.cs:84-95, 209-227`
  - A layered window, `SKBitmap` and DIB per monitor (about 33 MB each at 4K) even if nothing is drawn; every dirty frame redraws the whole bitmap at up to 60 Hz.
  - Fix: create surfaces on first mouse-down or cache them hidden; push only the stroke's bounding rectangle.
  - Done: the mouse is caught by a window without a picture; a monitor gets its picture at the first press of the mouse button, keeps it hidden for a minute, and only the part that changed is drawn and handed on (`SketchPaint.cs`, `MouseCatcher.cs`). Still to be tried on a Windows PC.

- [x] **Library import is quadratic and holds the lock during disk writes** (Reported)
  - Where: `windows/src/Thambi.Services/Library/StudyLibraryStore.cs:151-160`
  - A voice question during an import waits on disk I/O; N files rebuild the index N times.
  - Fix: write passages before taking the lock; rebuild the index once at the end of `AddFilesAsync`.
  - Done: passages are written before the lock is taken, an import makes one index at its end, and questions meanwhile use the index of before.

- [x] **Overlay timer ticks every 16 ms forever** (Reported)
  - Where: `windows/src/Thambi.Platform.Windows/Overlay/OverlayPresenter.cs:53, 159-195`
  - Each tick does monitor lookups, DPI queries and string allocations, against the docs' under-1% idle CPU target.
  - Fix: cache monitors and DPI; compare the cursor point before building the key; tick at ~100 ms when nothing animates.
  - Done: the clock runs only while something moves, the pointer is compared first, and monitors and their scale are remembered (`MonitorMemory`). Still to be measured on a Windows PC.

- [x] **A stalled model download is never retried and staging folders pile up** (Reported)
  - Where: `windows/src/Thambi.Services/Speech/LocalModels.cs:130, 137-139, 171-176`
  - `HttpClient.Timeout` covers only headers with `ResponseHeadersRead`; a stalled read hangs forever and stays in `_running`. Killed extractions leave ~200 MB GUID folders in `.download`.
  - Fix: per-read idle `CancelAfter` (~60 s); clear `.download\*` at the start of `FetchAsync`.
  - Done: a read that brings nothing for a minute ends the download, failed ones are tried again later and later (`DownloadPatience.cs`), and what an ended download left behind is cleared first.

- [x] **Cancelling a sentence doesn't stop native synthesis** (Reported)
  - Where: `windows/src/Thambi.Services/Speech/PocketVoice.cs:35-52`, `WindowsSpeechOutput.cs:103`
  - The next sentence and `Dispose` (on Quit, on the UI thread) wait for the stale one.
  - Fix: pass the token into `SpeakWav` and return `0` from the callback when cancelled.
  - Done: the engine is told to stop at its next piece of sound, a cancelled sentence that waits is never made, and quitting waits half a second at most. While the engine still thinks about a sentence it can't hear the stop.

- [x] **A new linked `CancellationTokenSource` per SSE line** (Reported)
  - Where: `windows/src/Thambi.Services/Ai/CloudAnswerModel.cs:81-82`
  - Fix: reuse one CTS with `CancelAfter` / `TryReset`.
  - Done: one for the whole answer, set again before each line.

---

## 4. Smaller bugs

### Mac

- [x] **Passage limit doesn't stop long PDFs** (Checked)
  - Where: `StudyLibraryStore.swift:430`
  - `break` only leaves the inner loop, so each later page still adds a passage (and gets a meaning vector).
  - Fix: label the outer loop and `break` it.
  - Done: the pages are cut into passages by one function that stops at the limit (`StudyLibrary.passages(ofPages:)`).

- [x] **Ticking and unticking a plan task inflates stats** (Checked)
  - Where: `StudyPlanStore.swift:145-150`
  - Every tick calls `recordReview()`, including re-ticks; unticking never reverts it.
  - Fix: record only when the id was not already in `doneTaskIDs`.
  - Done: a task counts the first time it is ticked, also when it is unticked and ticked again later.

- [x] **The Speaking state is overwritten with Idle straight away** (Reported)
  - Where: `CompanionManager+Answers.swift:436, 461-464, 560`, `CompanionManager+Control.swift:154-160`
  - The `.speaking` mascot mood and status never show during an answer.
  - Fix: skip the trailing `.idle` when `voiceState == .responding`; set idle in `onSpeechFinished`.
  - Done: the state stays with the voice until it has finished, for answers, control tasks and the spoken apology.

- [x] **Failed audio player leaves the Stop button stuck** (Reported)
  - Where: `SystemSpeechTTSClient.swift:186`
  - `guard let … try? AVAudioPlayer(data:) else { return }` never calls the finished handler.
  - Fix: fall back to the macOS voice or call the finished handler.
  - Done: the sentence is spoken by the macOS voice instead, which says when it is done.

- [x] **Accessibility checks on the main thread have no timeout** (Reported)
  - Where: `ScreenPrivacy.swift:80-89`, `DictationTextInserter.swift:27-36`
  - A hung front app can freeze Thambi for ~6 s and get the keyboard listener disabled.
  - Fix: `AXUIElementSetMessagingTimeout` of 0.25-0.5 s, as `OpenDocumentReader.swift:91` does.
  - Done: already done: half a second for every question, set once at the start (`leanring_buddyApp.swift`).

- [x] **Keyboard listener re-enable doesn't reconcile held keys** (Reported)
  - Where: `GlobalPushToTalkShortcutMonitor.swift:120-125`
  - Releasing Control + Option while the tap is disabled leaves recording on (up to 180 s).
  - Fix: on re-enable compare `CGEventSource.flagsState(.combinedSessionState)` and emit `.released` if needed.
  - Done: when the listener is switched on again it looks which keys are down, and ends what was let go meanwhile.

- [x] **Stale dictation session can kill or attach to a newer one** (Reported)
  - Where: `BuddyDictationManager.swift:794-830, 908-924`, `AssemblyAIStreamingTranscriptionProvider.swift:378-386, 574-589`
  - Fix: an `isCancelled` flag in the session; gate callbacks on a per-session token such as `startRequestIdentifier`.
  - Done: each recording has its own mark, a callback of an older one is ignored, and a cancelled AssemblyAI session stays cancelled.

- [x] **Overlay doesn't hide after a press with no speech** (Reported)
  - Where: `CompanionManager.swift:602`
  - `currentResponseTask` is never nil again after the first answer.
  - Fix: nil it at the end of the task (guarded by identity), or check `isAnswerInProgress`.
  - Done: it asks whether an answer is going on, not whether there ever was one.

- [x] **Concurrent import of the same file creates duplicates** (Reported)
  - Where: `StudyLibraryStore.swift` (~419-421)
  - Fix: track in-flight paths and skip or replace.
  - Done: already done with the phone work: a file that is being read is not read twice.

- [x] **Note rename ignores a failed move** (Reported)
  - Where: `StudyLibraryStore.swift:657`
  - Fix: check the move result and abort or fall back.
  - Done: already done with the phone work: the new file is written first, and the old one stays when that fails.

- [x] **Write failures are only printed** (Reported)
  - Where: `ThambiFiles.swift:19-22`
  - Fix: log with `os.Logger`, retry once, expose a `lastSaveError` for the UI.
  - Done: a failed save is tried again after a second, then the study window says so with "Try again" (`SaveProblem.swift`). It stays in memory and goes to the disk with the next save that works, or at quitting. The log names the kind of file only.

- [x] **"Today" values go stale after midnight** (Reported)
  - Where: `StudyProgressStore.swift:26-27`, `TodayPage.swift:34, 233`
  - A focus session across midnight credits all minutes to the finish day.
  - Fix: a midnight `TimelineView` tick on Today; split minutes across days.
  - Done: the day is watched, so Today, Plan and the streak change with it, and a session across midnight is split between the two days.

- [x] **Focus minutes lost on quit, over-credited after sleep** (Reported)
  - Where: `StudyProgressStore.swift:92-95`
  - Fix: stop the timer on terminate; cap credit by awake time.
  - Done: quitting ends the session and counts it, and only the time the Mac was awake counts.

### Windows

- [x] **Superseded `SpeakAsync` blanks the new caption and leaks a stream** (Reported)
  - Where: `windows/src/Thambi.Services/Speech/WindowsSpeechOutput.cs:72-76, 92`
  - Fix: clear the caption only when `_current == source`; await and dispose `next` in `finally`.
  - Done: the caption stays when a newer answer has begun, and the sound of the sentence after is always let go.

- [x] **Failed `StartRecording` leaks the capture object** (Reported)
  - Where: `windows/src/Thambi.Platform.Windows/Audio/WasapiMicrophone.cs:39-41`
  - Fix: try/catch around `StartRecording`; on failure null and dispose `_capture`.
  - Done: a microphone that does not start is let go before the next one is tried.

- [x] **Approval timeout timer keeps running after approval** (Reported)
  - Where: `windows/src/Thambi.Core/ComputerControl/ControlAgent.cs:337-340`
  - Fix: `timeout.Cancel()` after `WhenAny`.
  - Done: it is cancelled as soon as there is an answer.

---

## Checked and found fine

- Windows keyboard hook callback stays fast; injected-key and AltGr handling is correct.
- Credential Manager use is correct and no secrets are logged (Windows).
- `LoopbackSignin` listens on loopback only, compares state in constant time and caps request size.
- `LanTransport` frame limits and per-connection nonces look right.
- `StudySocialTransport` friend invitations are gated by a shared token.
- `ThambiDrawing` tree unwraps are safe (nodes capped at 24); `OpenDocumentReader` force cast is guarded by a type check.
