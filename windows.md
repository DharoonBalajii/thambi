# Thambi on Windows: full check

> **Rule 1: this file is how the Mac and the Windows PC talk to each other.**
> - Claude on Windows tests by **running the real Windows app** (built from `windows/`), not by
>   reading code or relying on unit tests alone. A check counts only once it was seen working in
>   the running app (by you, or by the owner when it needs a voice, keys or ears).
> - After every check, or group of checks, update the **Tests to check** table below and add an
>   entry to the **Log** at the end of this file. Commit `windows.md` with the fix or result
>   (`git add windows.md`), then give the owner the bundle command from section 9 so the Mac can
>   read it.
> - Claude on the Mac reads the log, answers in the same log (new entry marked `Mac`), changes the
>   table when it adds or fixes something, and sends the file back the same way.
> - Before starting, read the whole Log from the bottom up: the newest entry says what to do next.
>   Answer every open question addressed to `Windows` before starting new work.
> - Never write keys, tokens, invite codes, email addresses, the owner's questions or Thambi's
>   answers in this file. Describe them instead ("asked about a slide", "token from Settings").

## Tests to check

Status: `todo`, `pass`, `fail`, `not tested` (say why in the log), `n/a`.
Each row is checked in the running Windows app.

| # | Check | Where | Status | Last log entry |
|---|-------|-------|--------|----------------|
| T1 | Builds; all 485 unit tests pass (355 Core, 130 Services) | §2, §2b | todo | |
| T2 | First launch: window, tray mascot, single instance, log clean | §3 | todo | |
| T3 | Every page looks right (light/dark, 100/150 %, contrast) | §4 | todo | |
| T4 | Account sign-in or pasted token, key saved/removed, no secrets in log | §5 | todo | |
| T5 | Push-to-talk (Notepad/Explorer/browser menu-bar check) | §6, checklist §3 | todo | |
| T6 | Screen reading never includes Thambi's own windows | checklist §4 | todo | |
| T7 | Overlay pointing lands on target at 150 % | checklist §5 | todo | |
| T8 | Your notes: pptx, PDF, scanned PDF, docx | checklist §6 | todo | |
| T9 | Voice: Windows voice, then Thambi voice, no media session | checklist §7 | todo | |
| T10 | Drawings and 3D in step with voice | checklist §9 | todo | |
| T11 | "Do it for me" stays off | checklist §10 | todo | |
| T12 | Type by voice and captions | checklist §11 | todo | |
| T13 | Practice quiz and calendar export | checklist §12 | todo | |
| T14 | Friends off by default, private networks only | checklist §13 | todo | |
| T15 | Sleep/wake, monitors, no Wi-Fi, quitting, speed | §7 | todo | |
| T16 | MSIX package (only with the owner's OK) | checklist §8 | todo | |
| T17 | Sign in with a Thambi account in the browser from Settings, daily limit shown | §6b | todo | ported by the Mac on 2026-12-08, see the log |
| T18 | Unit tests by area all pass, and each fix comes with a test | §2b | todo | |
| T19 | Built-in server: no address to type, answers come from `https://api.dhelix.site` | §6b | todo | changed by the Mac on 2026-12-08, see the log |
| T20 | No model choice in Settings; the server's model answers | §6b | todo | changed by the Mac on 2026-12-08, see the log |
| T21 | Daily limits (questions and pictures left) shown and they go down | §6b | todo | |
| T22 | Screenshot privacy: password managers, private windows, "Never capture", password fields | checklist §4b | todo | |
| T23 | Draw while talking (Ctrl + Alt drag) | checklist §4c | todo | |
| T24 | Hearing on the PC with Moonshine (111 MB download, checked, then offline) | §6b | todo | |
| T25 | Online friends between Windows and the Mac | checklist §13 Online | todo | needs the owner's Mac |
| T26 | Erase everything | checklist §9b | todo | do it last |
| T27 | Crash reports: switch in Settings, Privacy; a test crash reaches Sentry with no personal data | §6b | todo | needs `sentry.env` on the PC, see the 2026-12-09 log |
| T28 | Connect phone: Settings, Phone shows a QR code and a typed code with a countdown; the phone app pairs; the phone appears in the list and Remove signs it out | §6b | todo | added by the Mac on 2026-12-10, see the log |

Instructions for Claude Code on the owner's Windows laptop. The owner will say something like
"follow windows.md". Read this whole file first, then work through it in order.

## Your job

Thambi's Windows app (the `windows/` folder) was written and unit-tested on a Mac. **It has never
been built or run on Windows.** Your job is to:

1. build it and run every automated test,
2. fix whatever stops it from building or starting,
3. check every feature by hand together with the owner,
4. write down what works, what doesn't and why, in `windows/WINDOWS-REPORT.md`.

Background you should read before starting: `windows/README.md` (what the app does, how to
build), `windows/WINDOWS-CHECKLIST.md` (the detailed checks, by section) and, when you need to
understand a part, `windows/ARCHITECTURE.md`.

## Rules

**Keys and secrets**
- Never ask for, read, print or type an API key. The owner types keys into Thambi's Settings page
  themselves. Don't open `.env` files, don't read Windows Credential Manager values, and don't
  paste anything that looks like a key into chat, files or commits.
- If you see a key by accident (in a log, a file, an error), don't repeat it. Tell the owner which
  file it is in so they can remove it.

**Money**
- Every live question costs real money on the owner's Thambi server (its OpenRouter key has a small
  spending cap), and every spoken question uses the owner's AssemblyAI credit through the server.
- Before the first step that asks Thambi a real question, tell the owner, and keep a running count
  of live questions. Aim for about 40 in the whole check. Stop and ask before going past 50.
- Never write a script or loop that sends questions on its own.

**Git**
- Work on a branch called `windows-check`, made from `study-next`.
- Commit each fix on its own, with a short plain message that says what was wrong and what changed.
- Don't put "Claude", "Co-Authored-By" or any AI attribution in commits.
- Never push, never force anything, never rewrite history.

**What you may change**
- Only files inside `windows/`, plus the report and this file's **Tests to check** table and
  **Log**. Don't rewrite the rest of `windows.md`; ask for changes in the log instead.
- Never touch the Mac app: `leanring-buddy*`, `Vendor/`, `Tests/`, the top-level `scripts/`,
  `docs/`, `LICENSE`, `README.md`.
- Fix bugs, don't redesign. Keep behaviour, wording, privacy rules and costs as they are unless a
  fix needs a change, and then say so in the report.
- Don't add network calls, analytics or new packages. Don't switch on features that are switched
  off on purpose: `ThambiFeatures.ComputerControl` stays `false`.

**The owner's PC**
- Don't install anything, change system settings, add certificates or use an administrator shell
  without asking first and saying exactly what and why.
- Thambi keeps its data in `%LOCALAPPDATA%\Thambi`. Don't delete anything there without asking.
- Screenshots: ask once whether you may take them to check how things look. If yes, save them in
  a temporary folder, look at them, and delete them at the end. Never send them anywhere.

**Checks the owner has to do**

You can't hold keys, speak or hear. For those checks:
- Give the owner at most three small steps at a time, saying exactly what to do and what should
  happen.
- Wait for their answer: pass, fail, or what they saw.
- Record each result.

If something fails:
- Read `%LOCALAPPDATA%\Thambi\thambi.log` and the relevant code, and find the cause.
- If the fix is small and clear, make it, rebuild, ask the owner to try again, and commit it.
- If the fix isn't small and clear, record it with steps to reproduce.

## 0. Get the code

The newest code is on the `study-next` branch. Use whichever way the owner has.

**A. From a bundle file** (the owner copied `thambi.bundle` from the Mac):

```powershell
git clone C:\path\to\thambi.bundle thambi -b study-next
cd thambi
git switch -c windows-check
```

**B. From GitHub**, if the owner has pushed `study-next`:

```powershell
git clone https://github.com/DharoonBalajii/thambi.git
cd thambi
git switch study-next
git switch -c windows-check
```

Check that `windows\` exists and that `git log -1 --oneline` matches the commit the owner expects.
GitHub's `main` and `study-next` were the same on 2026-12-08; either works.

## 1. Check the machine

Run these and note the results for the report:
- Windows version and build (`winver`, or `[Environment]::OSVersion`). Build 19041 or later is
  needed.
- Processor: x64 or Arm (`$env:PROCESSOR_ARCHITECTURE`). Use `-p:Platform=x64` or
  `-p:Platform=ARM64` in every build command below to match.
- `dotnet --list-sdks`: needs a 10.0 SDK (10.0.100 or later). If it is missing, ask the owner
  before installing it (for example `winget install Microsoft.DotNet.SDK.10`).
- `git --version`.
- Displays: how many, and the scale of each (Settings, System, Display). Note them; some checks
  need two monitors at different scales.

Visual Studio is only needed for the MSIX package (section 9). Everything else uses the .NET SDK.

## 2. Automated checks

You do these alone, from `windows\`:

1. Run `./scripts/test.ps1`.
   - It builds the portable layers and runs the unit tests: 347 Core tests and 119 Services tests,
     466 in all, every one passing (counted on the Mac on 2026-12-08). More is fine; fewer means
     something was skipped or not found, so find out why.
   - Then it builds the WinUI app.
2. **The WinUI build is the first time the XAML compiler has ever seen this app**, so expect
   errors in `src/Thambi.App`. Fix them with the smallest change that is clearly right, and commit.
3. Build once more and read the warnings:
   - `windows/WINDOWS-CHECKLIST.md` §1 says to set `TreatWarningsAsErrors` back to `true` in
     `src/Thambi.App/Thambi.App.csproj` once the build is clean.
   - Fix the warnings that are real problems, then set it back.
4. Pictures from the tests:
   - Set `$env:THAMBI_RENDER_DIR` to a new empty folder and run the Services tests again
     (`dotnet test tests/Thambi.Services.Tests`).
   - Look at every PNG: the overlay frames, captions and drawings.
   - Check that text isn't cut off, and that Hindi, Tamil and Urdu letters join correctly (Windows
     shapes text differently from the Mac).
   - Note anything that looks wrong.

## 2b. Unit testing

The portable layers (`Thambi.Core`, `Thambi.Services`) build and test on the Mac too, so a test
that passes on Windows and fails on the Mac (or the other way round) is a real finding: log it.

Run one project, or one area, while you work (from `windows\`):

```powershell
dotnet test tests/Thambi.Core.Tests
dotnet test tests/Thambi.Services.Tests
dotnet test tests/Thambi.Core.Tests --filter "FullyQualifiedName~Chat"
```

The areas, by test file, so a failure points at the right code:

| Area | Core tests | Services tests |
|------|------------|----------------|
| Thambi Cloud (tokens, invites, replies, limits) | `CloudTests` | `CloudClientTests` |
| Online friends (sealed messages, format) | `ChatCryptoTests`, `ChatFormatTests` | `OnlineFriendsTests` |
| Screenshot privacy | `PrivacyTests` | |
| Draw while talking | `SketchTests` | |
| Voice and hearing on the PC (downloads, checksums) | | `LocalSpeechTests` |
| Everything else (library, drawings, practice, overlay, routing) | the other files | the other files |

Rules for tests:
- Run the whole of `./scripts/test.ps1` before every commit. Never commit with a failing test.
- Every bug you fix in `Thambi.Core` or `Thambi.Services` gets a unit test that fails before the
  fix and passes after it, in the matching test file above, in the same commit. Fixes in
  `Thambi.App` or `Thambi.Platform.Windows` (WinUI, Win32) usually can't be unit-tested: say in the
  log how you checked them in the running app instead.
- Never delete, skip or weaken a test to make it pass. If a test is wrong, say why in the log and
  in the commit message.
- Tests make no network calls and spend nothing. If one tries to, that is a bug: log it.
- Note the counts (passed, failed, skipped) in the log after each sitting.

## 3. First launch

Start the app in the background so you can keep working:

```powershell
dotnet run --project src/Thambi.App -p:Platform=x64 -p:ThambiUnpackaged=true
```

Check:
- The study window opens and the mascot appears in the notification area (near the clock).
- Starting it a second time only brings the existing window forward.
- `%LOCALAPPDATA%\Thambi\` now exists, with `settings.json` and `thambi.log`.
- The log has no errors or exceptions.

If it crashes on start, the cause is usually in `App.xaml.cs` or `ThambiHost`; the log and the
console output say where.

## 4. Look and feel (no cost)

With the owner (or screenshots, if allowed), visit every page of the study window: Ask, Library,
Notes, Practice, Plan, Friends and Settings. On each one, check:
- Nothing overlaps or is cut off, at the window's smallest size and when maximized.
- Empty pages say what to do next.
- The Tab key moves through every control, and the focused one is clearly marked.
- It looks right in both light and dark mode (Settings, Personalization, Colors).
- It looks right at 100 % and 150 % display scale.
- It is readable with a Windows contrast theme switched on (Settings, Accessibility, Contrast
  themes). Switch it off again afterwards.

The tray menu and the Settings page should work without any key entered.

## 5. Keys

Ask the owner to open Settings in Thambi and press **Sign in** (it opens their browser), or paste
a test Thambi Cloud token under "I have an access token". Remember: you never see or type their
email, password or token. There are no other keys. Then check WINDOWS-CHECKLIST §2:
- Settings shows "saved".
- Credential Manager, Windows Credentials, Generic credentials has a `Thambi/...` entry (only
  check that the entry exists).
- Remove deletes it. The owner adds the key back afterwards.
- `thambi.log` contains no key, transcript or answer text. Search it for `sk-`, for the first words
  of a question the owner asked, and for words from an answer.

## 6. Feature checks

Go through `windows/WINDOWS-CHECKLIST.md` sections 3 to 13 in order, with the owner. Live
questions start here, so tell the owner and start counting. Notes for each section:

- **§3 Push-to-talk:**
  - Do the Notepad, File Explorer and browser check (releasing the keys must not open a menu bar)
    carefully. It is the riskiest part of the Windows design.
  - Test AltGr only if the owner can add a German or French keyboard layout, and only with their
    OK. Remove the layout afterwards.
  - Skip the one-hour hook check unless the owner keeps using the app. Ask them at the end whether
    push-to-talk still worked.
- **§4 Screen reading:**
  - The overlay and the study window must never appear in what is sent. Ask Thambi "what do you
    see?" while the study window is open; the answer must not describe the study window.
  - Do the BitBlt fallback check only by a temporary code change. Revert it afterwards and don't
    commit it.
- **§5 Overlay and pointing:**
  - Use a simple page, like a Notepad window with a few words, or a website with clear buttons.
  - On a 150 % display, check the arrow lands on the thing, not beside it.
  - Watch idle CPU in Task Manager for a minute with the buddy resting.
- **§6 Your notes:**
  - Ask the owner for a few real course files: a .pptx with speaker notes, a PDF with text, a
    scanned PDF and a .docx.
  - Don't download files from the internet for this.
  - Copying a library from the Mac is optional.
- **§7 Voice:**
  - Thambi's voice downloads once (98 MB) on first launch; check the Windows voice before that and
    Thambi's own voice after. On an ARM64 PC only the Windows voice is expected.
  - The voice must not show up as a media session in the volume flyout.
- **§8 Packaging:** do this after §13. It needs Visual Studio and a test signing certificate.
  Installing a certificate changes the PC, so ask first, and skip it if the owner says no.
- **§9 Drawings and 3D:**
  - Check that parts appear in step with the voice.
  - Check that the 3D model turns with the mouse.
  - Check that the window can be moved, resized and closed.
- **§10 Do it for me:** it is switched off on purpose (`ThambiFeatures.ComputerControl` is
  `false`). Check only that:
  - there is no setting for it;
  - "open Notepad and type hello" gets an answer but nothing is clicked or typed;
  - nothing in the app offers it.
  Don't switch it on.
- **§11 Type by voice and captions:** never test typing into a real password field that holds a
  real password. Make a test login page or skip that line.
- **§12 Practice and exam plan:**
  - A quiz costs a few live questions; one quiz is enough.
  - Calendar export: check that the .ics file opens. Don't save events to the owner's real
    calendar without asking.
- **§13 Friends:**
  - It needs a second Windows PC on the same Wi-Fi. If there isn't one, check only that it is off
    by default and that turning it on asks for private networks only. Mark the rest as not tested.
  - Turn it off again at the end.

## 6b. Thambi Cloud, the server's choices, and hearing on the PC

These follow what the Mac app does since 2026-12-08. The Mac made the changes in `windows/` for
T17, T19 and T20 (see the last log entry); check them in the running app:

- **T17 Account sign-in:** Settings, Thambi account, **Sign in** opens the default browser at
  `https://api.dhelix.site/account/windows?port=...&state=...`. The owner signs in there (never
  you). After **Continue to Thambi** the tab says "Signed in. You can close this tab and go back to
  Thambi." and Settings shows "Signed in as <username>." and today's limits. Check: Windows
  Firewall asks nothing (Thambi listens on 127.0.0.1 only); closing the browser without signing in
  leaves Settings saying "Sign-in didn't finish in time" after 5 minutes, and a second Sign in
  works; Sign out removes the token from Credential Manager; signing in again in the browser shows
  "Signed in as <email>" with Continue and "Use another account". Note which browser was used.

- **T19 Built-in server:** Settings and first-run setup ask for no server address; questions go to
  `https://api.dhelix.site`. A token pasted in Settings still works. A saved old address (a
  `trycloudflare.com` one) is no longer used for questions.
- **T20 No model choice:** Settings has no model list. Answers still come, and the log names the
  model the server used (it is whatever the owner chose on the server; Haiku on 2026-12-08). An
  old `settings.json` with a `SelectedModel` value still loads without an error.
- **T21 Daily limits:** after setup, Settings shows the questions and pictures left today. Ask one
  question and check the number goes down by one (one live question).
- **T27 Crash reports:** only with the owner's OK. The owner copies `sentry.env.example` to
  `sentry.env` at the repository root on the PC and fills in `SENTRY_DSN_WINDOWS` themselves (never
  you; the file is git-ignored and never goes in a bundle). Rebuild. Settings, Privacy shows "Send
  crash reports", on. For one test crash run a Debug build with `THAMBI_SENTRY_IN_DEBUG=1`, make it
  crash once on purpose (a throwaway local change, not committed), and ask the owner to check in
  Sentry that the report has the exception type and stack, and no message, user, PC name, IP
  address or breadcrumbs. Turn the switch off and check nothing more arrives.
- **T24 Hearing on the PC (Moonshine):** turn it on in Settings. It downloads once (111 MB, ask the
  owner first if they are on a metered connection), then works with Wi-Fi off. Check that a
  spoken question is heard right, that nothing about the audio is in the log, and that turning it
  off goes back to the server's speech. On ARM64, note what happens.

## 7. Things the checklist doesn't cover

- **Sleep and wake:** put the laptop to sleep, wake it, then check that push-to-talk, the overlay
  and the tray icon still work.
- **Monitors:** plug in or unplug an external monitor while Thambi runs (if the owner has one),
  then check pointing on each display.
- **Errors:**
  - Turn Wi-Fi off and ask a question: Thambi should say plainly that it can't reach the service,
    not hang or crash. Turn Wi-Fi back on.
  - With the key removed in Settings, a question should say a key is needed.
- **Quitting:**
  - Quit from the tray. No Thambi process should be left in Task Manager.
  - Start it again: settings, notes and cards are still there.
- **Speed:** time how long the app takes to start, and from releasing the keys to the first word
  of the answer.

## 8. The report

Write `windows/WINDOWS-REPORT.md` with:
- **The machine:** Windows version and build, processor, displays and scales, .NET SDK version,
  and the commit you started from.
- **Results:** one line per checklist item, marked pass, fail, not tested or not applicable, with a
  short note. Use the checklist's section numbers.
- **Fixes made:** each with its commit hash and one sentence on what was wrong.
- **Open problems:** most serious first, each with steps to reproduce, what happened, what should
  happen and the relevant log lines (never keys or the owner's text).
- **Cost:** live questions used, and the approximate cost if Thambi showed it.
- **Not tested:** anything not checked and why (no second PC, no certificate, and so on).

Write it in short plain sentences. Commit it on `windows-check`.

## 9. Finish

1. Leave the PC as you found it:
   - Friends off.
   - Extra keyboard layouts and contrast themes removed.
   - Temporary screenshot and render folders deleted.
   - No Thambi process left running, unless the owner wants to keep using it.
2. Tell the owner, in a few lines:
   - how many checks passed and failed;
   - the three most important problems;
   - what you fixed.
3. Give the owner the command that carries your work back to the Mac, from the repo folder:

   ```powershell
   git bundle create windows-check.bundle study-next..windows-check
   ```

   On the Mac, `git fetch /path/to/windows-check.bundle windows-check:windows-check` brings the
   branch in. Push only if the owner asks.

## Log

Newest entry at the bottom. One entry per sitting or per group of checks. Format:

```
### <YYYY-MM-DD HH:MM> — <Windows|Mac>
- Did: what was checked or changed (test ids, commit hashes).
- Result: pass/fail per test id, one line each.
- Live questions used: <n> this time, <total> so far.
- Open questions for <Mac|Windows|owner>: ...
- Next: what the other side should do first.
```

### 2026-12-08 — Mac
- Did: added Rule 1, the Tests to check table and this log.
- Result: nothing tested on Windows yet.
- Live questions used: 0 this time, 0 so far.
- Open questions for Windows: none.
- Next: Windows starts at section 0 and works down the table from T1.

### 2026-12-08 — Mac
- Did: deleted the `clerk-signin` branch (merged into `main` and `study-next`). Added T18–T26,
  section 2b (unit testing) and section 6b. Ran the Windows unit tests on the Mac: 347 Core and
  119 Services, all passed.
- Result: nothing tested on Windows yet.
- Live questions used: 0 this time, 0 so far.
- Open questions for Windows: none.
- Requests for Windows (allowed changes, all in `windows/`):
  - T19: set `ThambiCloud.BuiltInServer` in `src/Thambi.Core/Cloud/ThambiCloud.cs` to
    `"https://api.dhelix.site"` and hide the server address field when it is set (the Mac did the
    same in `ThambiCloud.swift`). Keep a pasted token working.
  - T20: remove the model list from the Settings page. The server ignores the app's model now,
    so `AskPipeline` should send a fixed placeholder (Haiku) instead of `ModelRouter.ChooseModel`;
    keep reading old `settings.json` files that have `SelectedModel`.
  - `WINDOWS-CHECKLIST.md` §13 Online still says Tailscale Funnel: the server is reached through
    Cloudflare at `api.dhelix.site` now. Fix that line.
- Next: Windows starts at section 0 and works down the table from T1; do T19 and T20 before §5.

### 2026-12-08 — Mac
- Did: ported the Mac's account sign-in to `windows/` (T17, T19, T20):
  - `ThambiCloud.BuiltInServer` is `https://api.dhelix.site` and is the only address used; the
    server address field is gone from Settings.
  - Settings, Thambi account: **Sign in** opens the browser at the server's new page
    `/account/windows` (Clerk sign-in). On Continue the page posts a short-lived Clerk pass to
    `http://127.0.0.1:<port>/thambi-callback` (`LoopbackSignin`, random state, 127.0.0.1 only), and
    `CloudAccount` trades it at `POST /v1/account/token`. Today's limits come from `/v1/me`. Invite
    and username fields appear only if the server asks for an invite. "I have an access token" still
    works (and forgets the username, since it may be another account); Sign out forgets the token and username. A Cancel button stops a sign-in that is waiting.
  - Model list removed; `AskPipeline` always sends the placeholder (`ModelRouter.ServerChosen`).
    Old `settings.json` files with `SelectedModel` still load.
  - Server: the sign-in page is live behind nginx (backup taken first).
  - Tests: 350 Core and 127 Services pass on the Mac, including a loopback sign-in with a fake
    server. `Thambi.App` (XAML) can't be compiled on a Mac, so the Settings page is unchecked by
    any compiler: build it first.
- Result: nothing tested on Windows yet.
- Live questions used: 0 this time, 0 so far.
- Open questions for Windows: does the default browser hand the sign-in back to 127.0.0.1 without
  a prompt (Chrome's local network access, Edge, Firefox)? Say which browser and what it showed.
- Next: build `Thambi.App` and fix any compile error in `SettingsPage`, then T1 onwards; T17, T19
  and T20 in §6b.

### 2026-12-09 — Mac
- Did: crash reports to Sentry in both apps (T27). Windows: `Sentry` 7.1.0 NuGet in Services,
  `Services/Diagnostics/CrashReports` (scrubs every report: no exception messages, user, PC name,
  tags or breadcrumbs; home-folder names cut from paths by `Core/Privacy/CrashReportRules`),
  started in `App.xaml.cs`, WinUI's unhandled exceptions sent at once, "Send crash reports" in
  Settings, Privacy (default on, `CrashReportsEnabled` in settings.json). The DSN comes from the
  git-ignored `sentry.env` at build time (`Thambi.App.csproj`, assembly metadata). Privacy policy v9.
  Tests: 355 Core and 130 Services pass on the Mac. `Thambi.App` (XAML) is still uncompiled.
- Result: nothing tested on Windows yet.
- Live questions used: 0 this time, 0 so far.
- Open questions for Windows: none.
- Next: build `Thambi.App` first; T27 only after the owner has made `sentry.env` on the PC.

### 2026-12-09 — Mac
- Did: data-loss fixes from `FIXES-TO-BE-MADE.md`. Windows part: `StudyLibraryStore.Load()` reads
  each passages file on its own, so one damaged file no longer empties the library; an unreadable
  `materials.json` or passages file is renamed `*.bad-<time>` instead of being overwritten;
  `materials.json` and passages files are written to a unique temp file, then moved into place.
  Two new tests in `StorageAndLibraryTests`. Services tests: 132 pass on the Mac.
- Result: nothing tested on Windows yet.
- Live questions used: 0 this time, 0 so far.
- Open questions for Windows: none.
- Next: unchanged; build `Thambi.App` first.

### 2026-12-09 — Mac
- Did: the rest of section 1 of `FIXES-TO-BE-MADE.md`, Windows part:
  - `PushToTalkSession`: a fresh `AudioHandoffBuffer` per question; an older question still
    finishing when a new one starts is dropped instead of answered over it.
  - `WindowsScreenCapturer`: the 2 s frame timeout falls back to BitBlt (and doesn't turn
    Graphics.Capture off for good); a real cancel still cancels.
  - `WindowsSpeechTranscriber.FinishAsync`: a timeout returns the words heard so far.
  - `AssemblyAITranscriber.OpenAsync`: 6 s connect timeout, then Windows speech takes over.
  - `EnvKeyImporter` never throws at launch (file kept unless all keys were saved); `App.Quit`
    always releases the mutex and exits.
  - `SettingsStore.Update` writes first, then changes memory; temp files have unique names.
  - Library list save logs a disk error instead of throwing; the Add files handler catches too.
  - Tests: 356 Core and 134 Services pass on the Mac. `Thambi.Platform.Windows` compiles on the
    Mac with `EnableWindowsTargeting`; `Thambi.App` (`App.xaml.cs`, `LibraryPage.xaml.cs`) is
    still uncompiled.
- Result: nothing tested on Windows yet.
- Live questions used: 0 this time, 0 so far.
- Open questions for Windows: none.
- Next: build `Thambi.App` first; then in T5 press the talk keys twice quickly and check the
  second question is heard whole.

### 2026-12-10 — Mac
- Did: Connect phone for the Thambi Phone app (the Mac got the same today).
  - `Thambi.Core/Cloud/ThambiPhone.cs` (port of `ThambiPhone.swift`): addresses, reading the
    pairing code (a malformed code is refused, a lifetime over 5 minutes is not trusted), the QR
    text `thambi-pair:CODE`, countdown, phone list, "last active" wording. 21 tests in
    `PhoneTests`.
  - `Thambi.Services/Cloud/PhoneDevices.cs`: pair code, list and remove through Thambi Cloud
    `/v1/devices` with the token from Credential Manager; `QrPng` makes the picture with QRCoder
    1.6.0 (MIT, no dependencies on net6+; later versions pull in System.Drawing.Common, so keep
    1.6.0). 8 tests in `PhoneDevicesTests`. A QR PNG from it was decoded on the Mac and read back
    exactly.
  - `Thambi.App/Pages/ConnectPhoneDialog.cs` (built in code) and a Phone section in
    `SettingsPage.xaml` (shown once signed in). Remove asks in a flyout, because WinUI allows one
    ContentDialog at a time. The dialog file compiled against Windows App SDK 1.8 on the Mac with
    no C# errors; the XAML change is uncompiled.
  - Tests: 377 Core and 142 Services pass on the Mac.
- Result: nothing tested on Windows yet.
- Live questions used: 0 this time, 0 so far.
- Open questions for Windows: none.
- Next: build `Thambi.App` first; then T28 with the phone app (an Android phone or the emulator:
  type the code if the camera can't see the screen).
