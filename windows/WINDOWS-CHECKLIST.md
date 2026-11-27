# Windows checklist

Everything here was written on a Mac. The portable layers and `Thambi.Platform.Windows` compile
there and the unit tests pass, but **no Windows code has run and the WinUI project has not been
compiled**. Work through this list on a real PC, in order; each step depends on the ones above it.
Use a test OpenRouter key with a small spending limit while doing it.

## 1. Build

- [ ] `./scripts/test.ps1` passes (portable build, 133 tests, then the WinUI build).
- [ ] `dotnet build src/Thambi.App -p:Platform=x64` has no errors. Expect small fixes in XAML or
      code-behind: this is the first time the XAML compiler sees it.
- [ ] Once it is clean, set `TreatWarningsAsErrors` back to true in `src/Thambi.App/Thambi.App.csproj`.
- [ ] `dotnet run --project src/Thambi.App -p:Platform=x64 -p:ThambiUnpackaged=true` opens the
      window and puts the mascot in the notification area. A second launch only brings the
      window forward.

## 2. Keys

- [ ] Saving a key in Settings shows "saved" and creates `Thambi/OpenRouter` under Windows
      Credential Manager → Generic credentials. Remove deletes it.
- [ ] A `.env` in the run folder is imported on launch and then deleted.
- [ ] `%LOCALAPPDATA%\Thambi\thambi.log` contains no key, transcript or answer text.

## 3. Push-to-talk (priority 1)

- [ ] Holding Ctrl + Alt shows the listening bars at once; letting go asks.
- [ ] In Notepad, File Explorer and a browser, releasing the keys does **not** open the menu bar
      (the injected 0xE8 key). If it does, try injecting on press instead of on release.
- [ ] Ctrl + Alt + Del, then cancel: nothing is asked, and the next hold works (stuck-key resync).
- [ ] On a keyboard layout with AltGr (German, French, InScript), typing AltGr letters never starts
      listening. Ctrl + Right Alt held on purpose does.
- [ ] Ctrl + Alt + T opens the Ask box with the cursor in it.
- [ ] Escape during an answer stops the voice and the buddy goes back to the pointer.
- [ ] Over Task Manager (elevated) the shortcut does nothing. That is expected (UIPI).
- [ ] The hook survives an hour of normal use (Windows drops slow hooks silently). If it
      disappears, check `LowLevelHooksTimeout` and anything slow in `HookCallback`.
- [ ] Microphone: with "Let desktop apps access your microphone" off, the log says why and nothing
      crashes. With a USB headset plugged in mid-session, the next hold uses it.
- [ ] AssemblyAI: transcripts arrive and the dictionary keyterms help. With no AssemblyAI key,
      Windows speech recognition is used (needs Online speech recognition on).

## 4. Screen reading (priority 2)

- [ ] One monitor at 100 %: the screenshot is 1152 px wide and the model describes the screen.
- [ ] Two monitors at different scales (for example 100 % laptop + 150 % 4K): both are sent,
      cursor monitor first, labelled "screen 1 of 2 — cursor is on this screen".
- [ ] The overlay and the study window are **not** in the screenshot (WDA_EXCLUDEFROMCAPTURE).
- [ ] Windows 11 yellow capture border: unpackaged it flashes briefly; packaged with
      `graphicsCaptureWithoutBorder` it should not appear. Check that capability's name and
      whether the Store accepts it; drop it from `Package.appxmanifest` if not.
- [ ] Force the BitBlt fallback (set `_graphicsCaptureFailed = true`) and check it works too,
      including monitors left of or above the primary (negative coordinates).

## 5. Overlay and pointing (priority 3)

- [ ] The buddy rides next to the pointer on every monitor, at the right size per monitor, and
      clicks pass straight through it.
- [ ] "Where is the Save button?" — the buddy flies there, the arrow points at the button and the
      label is readable; on a 150 % monitor the arrow is not offset.
- [ ] Boxes, underlines and circles land on what they describe and clear about 7 s after speech.
- [ ] With Settings → Accessibility → Visual effects → Animation effects off, the buddy jumps
      instead of flying.
- [ ] Idle CPU with the buddy resting stays near 0 % (the Mac regressed to 5–7 % once; the
      presenter skips unchanged frames, but the 16 ms timer still runs).
- [ ] Full-screen video and games: the overlay stays above and does not steal focus.

## 6. Answers from your notes (priority 4)

- [ ] Add a .pptx with speaker notes, a text PDF, a scanned PDF and a .docx. The scanned pages say
      "read from pictures". Slide 10 comes after slide 9.
- [ ] "Ask my notes" cites the right page; Restricted mode refuses to go beyond the materials.
- [ ] A library folder copied from the Mac (`~/Library/Application Support/Thambi/Library`) loads
      as is.
- [ ] Keeping a subject in memory makes the second question within the hour cheaper (cached
      tokens in the Ask page's cost line).

## 7. Voice

- [ ] With no voice server, the Windows voice speaks and pointing is timed to its sentences.
- [ ] With the Thambi voice server running on 127.0.0.1:8789, it is used instead.
- [ ] The speed slider changes the speed; the voice never shows up as a media session.

## 8. Packaging

- [ ] The MSIX installs (with a test certificate), asks for the microphone once, and works
      without the .NET SDK installed.
- [ ] Decide whether Thambi should start with Windows (not done yet: a startup task in the
      manifest for the package, a Run key for unpackaged).

## 9. Drawings and 3D

- [ ] "Draw the steps of mitosis" opens the drawing window; parts appear as the voice reaches them.
- [ ] "Show me a 3D heart" draws the model and it can be turned with the mouse.

## 10. Do it for me

- [ ] Off by default. With it on, "open Notepad and type hello" asks before each step; Enter
      allows, Escape stops everything at once.
- [ ] It refuses a password box, a bank site, Settings, a terminal, and any app run as
      administrator.
- [ ] Typing into File Explorer always asks, even when the approval mode is set to ask less.

## 11. Type by voice and captions

- [ ] With a dictation shortcut chosen, holding it types into Notepad, Word and a browser box;
      a short tap types nothing; a password field is never typed into.
- [ ] Captions show at the bottom; Hindi, Tamil and Urdu join their letters correctly.

## 12. Practice and exam plan

- [ ] Practice: review a card, the next one comes; a blank quiz answer is marked wrong without an
      AI call; a wrong answer becomes a card.
- [ ] Exam plan: with two past papers, a repeated question shows "Asked 2x"; ticks survive making
      the plan again; Add to calendar opens in Outlook or Google Calendar.
- [ ] `Practice\cards.json` and `plans.json` copied from the Mac open as they are.

## 13. Friends

- [ ] Off by default. Turned on, Windows asks once to allow Thambi on private networks (allow
      private only).
- [ ] Two PCs on the same Wi-Fi see each other within 10 seconds; a request, accept, a message
      and "delivered" all work; a message sent while the friend is away arrives when they return.
- [ ] Focus together starts the timer on both. Shared cards, notes and a drawing open on the other
      PC.
- [ ] A college or public network that blocks broadcast: nobody is found. Note it; a typed-in
      address may be needed.

## Later, deliberately not done blind

- Move to Windows App SDK 2.x: bump the version in `Directory.Packages.props`, read its release
  notes, rebuild, repeat sections 1, 3 and 5.
- Barge-in, reading an open PDF, teach-back, lecture capture, iPhone import, and friends between
  a Mac and a PC (ARCHITECTURE.md §7).
- Meaning search: an ONNX sentence model behind `IMeaningEncoder`, once a model with a suitable
  licence is chosen.
