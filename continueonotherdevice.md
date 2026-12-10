# Continue on another device

How to pick up Thambi on the Windows laptop (or any other machine) without the Mac and Windows
versions drifting apart. Written on the Mac on 2026-12-10, at the commit that added this file.

Read this first, then `windows.md` (the step-by-step Windows check and its rules),
`windows/README.md` (build and run), `windows/ARCHITECTURE.md` (why it is built this way) and
`windows/WINDOWS-CHECKLIST.md` (what still has to be checked on a real PC).

---

## 1. State of things at handoff

| | |
|---|---|
| Branch | `study-next` (GitHub `main` was the same commit before this one) |
| Mac rule tests | library 57, drawing all, core 211, study 290: all passing (`scripts/run-tests.sh`) |
| Windows portable tests | Core 356, Services 134: all passing on the Mac (`windows/scripts/test.sh`) |
| Windows app (WinUI) | **Never built or run on Windows yet.** Expect XAML compiler errors on the first build. |
| Open work | `FIXES-TO-BE-MADE.md` (code review, section 1 data-loss bugs ticked), `thingsforproduction.md` (release list), `ROADMAP.md` |
| New in this commit | Crash reports (Sentry, Mac and Windows), Thambi account sign-in on Windows (`CloudAccount`, `LoopbackSignin`), data-loss fixes, the Thambi Phone app in `mobile/` |

---

## 2. What the whole application is

Thambi is a study buddy. Hold the push-to-talk keys and speak: it takes a screenshot, sends it
with what you said to Thambi Cloud, speaks the answer with a local neural voice, and points at what
it is talking about. Around that sits a study window: Library (your PDFs, slides, notes),
Ask (answers with cited sources), Notes, Practice (flashcards, quizzes), exam plans, Friends.

There are four pieces. Only the first three are in this repository.

```
 ┌─────────────────────┐   ┌─────────────────────┐   ┌──────────────────┐
 │ Mac app (Swift)     │   │ Windows app (C#)    │   │ Phone app        │
 │ leanring-buddy/     │   │ windows/            │   │ (Flutter)        │
 │                     │   │                     │   │ mobile/          │
 └─────────┬───────────┘   └──────────┬──────────┘   └────────┬─────────┘
           │   https, Thambi Cloud token (never an AI key)    │
           └──────────────────────┬───────────────────────────┘
                                  ▼
                 Thambi Cloud  https://api.dhelix.site
                 (~/VPS/thambi-proxy on the VPS, not in this repo)
                 /v1/messages  /v1/speech/token  sign-in (Clerk)  friends  sync
                       │                    │
                  OpenRouter            AssemblyAI
             (Haiku 5.5, DeepSeek)   (speech to text)
```

### The pipeline (same on Mac and Windows)

| Stage | Mac | Windows |
|---|---|---|
| Hear | `GlobalPushToTalkShortcutMonitor` (Control + Option), AssemblyAI streaming with a token from `POST /v1/speech/token`, or Apple Speech | Low-level keyboard hook (Ctrl + Alt), AssemblyAI the same way, or Moonshine on the PC |
| See | ScreenCaptureKit, one screenshot on the hotkey | Windows Graphics Capture, one per monitor, cursor monitor first |
| Think | `ClaudeAPI` streams from Thambi Cloud `/v1/messages`; `ThambiModelRouter` | `AskPipeline` + `ModelRouter`, same request shape |
| Speak | Pocket TTS int8 through sherpa-onnx in-process (`PocketVoice.swift`) | Same model, same sherpa-onnx version, through `ThirdParty.SherpaOnnx` |
| Point | `[POINT:x,y:label]` and `[MARK:...]` tags, fired when the voice reaches that sentence | Same tags, Win32 overlay window |

### Layers on Windows (mirror of the Mac's "pure rules / store / page" split)

```
windows/
  src/Thambi.Core              pure rules + ask flow behind interfaces   net10.0, no packages
  src/Thambi.Services          cloud, AssemblyAI, voice, library, storage net10.0
  src/ThirdParty.SherpaOnnx    sherpa-onnx's C# wrapper, unchanged
  src/Thambi.Platform.Windows  keyboard hook, capture, mic, OCR, overlay  net10.0-windows10.0.22621.0
  src/Thambi.App               WinUI 3 window + MSIX manifest            net10.0-windows10.0.22621.0
  tests/Thambi.Core.Tests      xUnit
  tests/Thambi.Services.Tests  xUnit
```

`Core` and `Services` build and test on macOS too. That is the main guard against mismatch: the
same rule tests run on both machines.

`windows/ARCHITECTURE.md` §4 "Where each Mac file went" maps every Swift file to its C# file.
Use it whenever you change a rule on one side.

### Shared data formats (must stay identical)

The Windows app reads the Mac's files as they are. Both use the same JSON shapes:

| Data | Mac location | Windows location |
|---|---|---|
| Library | `~/Library/Application Support/Thambi/Library` (`materials.json`, `passages/<id>.json`) | `%LOCALAPPDATA%\Thambi\Library` |
| Notes | `.../Thambi/Notes/*.md` | `%LOCALAPPDATA%\Thambi\Notes` |
| Flashcards, attempts, plans, skills | `.../Thambi/Practice/` (`cards.json`, `attempts.json`, `plans.json`, `skills.json`) | `%LOCALAPPDATA%\Thambi\Practice` |
| Memory, dictionary | `memory.txt`, dictionary text file | same names |
| Friends | `.../Thambi/Friends/` | `%LOCALAPPDATA%\Thambi\Friends` |

If you add a field to any of these on one side, add it on the other side too, make it optional
when reading (old files must still load), and add a test on both sides.

---

## 3. Dependencies to install on the Windows laptop

### Required

| Tool | Version | Install |
|---|---|---|
| Windows | 10 build 19041 (2004) or later; 11 recommended | `winver` to check |
| Git | any recent | `winget install Git.Git` |
| .NET SDK | **10.0.100 or later** (pinned by `windows/global.json`, rolls forward to newer 10.0.x feature bands; the Mac has 10.0.301) | `winget install Microsoft.DotNet.SDK.10` |
| Visual Studio 2026 | only for the MSIX package and XAML debugging; workload **WinUI application development** (Windows App SDK C# templates, Windows 11 SDK 10.0.22621) | Visual Studio Installer |

Everything else comes from NuGet automatically on the first `dotnet restore`. Versions are pinned
in one place, `windows/Directory.Packages.props`; never put a version in a `.csproj`:

| Package | Version | Used by |
|---|---|---|
| Microsoft.WindowsAppSDK | 1.8.260921001 | App (WinUI 3) |
| Microsoft.Windows.SDK.BuildTools | 10.0.26100.9169 | App |
| org.k2fsa.sherpa.onnx.runtime.win-x64 | 2.0.3 | App (voice native libs) |
| org.k2fsa.sherpa.onnx.runtime.osx-arm64 | 2.0.3 | Services tests on the Mac only |
| NAudio.Wasapi | 2.2.1 | Platform (microphone) |
| SkiaSharp | 3.119.4 | Services (rendering overlay frames, drawings) |
| PdfPig | 0.1.16 | Services (reading PDFs) |
| Sentry | 7.1.0 | Services (crash reports) |
| QRCoder | 1.6.0 | Services (Connect phone QR code; keep 1.6.0, later versions pull in System.Drawing.Common) |
| Microsoft.NET.Test.Sdk / xunit / xunit.runner.visualstudio | 18.11.1 / 2.9.3 / 3.1.5 | tests |

Downloaded by the app at run time, not at build time (SHA-256 checked):
the Pocket TTS voice model (98 MB) and, if chosen, Moonshine speech (111 MB).

### Optional, only if you work on that part on Windows

| Part | Needs |
|---|---|
| Phone app (`mobile/`) | Flutter stable (the Mac has 3.47.2, Dart `^3.13.2` per `pubspec.yaml`), Android Studio + Android SDK. iOS builds need the Mac. Firebase config files are git-ignored: copy `android/app/google-services.json` across by hand, never commit it. |
| Crash reports in your build | A `sentry.env` at the repo root (copy `sentry.env.example`, fill `SENTRY_DSN_WINDOWS=`). Git-ignored. Without it the build simply sends no reports. Never commit or paste the DSN. |

### Mac app (for reference; it cannot be built on Windows)

Xcode 26.6, Swift 6.3, `scripts/fetch-sherpa-onnx.sh` and `scripts/fetch-sentry.sh` fill the
git-ignored `Vendor/`. Without `Vendor/` the app still builds, with the macOS voice and no crash
reports.

### Not needed

No API keys of any kind. The server address `https://api.dhelix.site` is built in; you sign in
with a Thambi account (browser opens, Clerk), and the only secret is the Thambi Cloud token, which
goes into Windows Credential Manager.

---

## 4. Getting the code onto the laptop

On the Mac, after this commit, push the branch (or make a bundle if you'd rather not push):

```bash
git push origin study-next
# or, offline:
git bundle create ~/Desktop/thambi.bundle study-next
```

On Windows:

```powershell
git clone https://github.com/DharoonBalajii/thambi.git
cd thambi
git switch study-next
git switch -c windows-check
git log -1 --oneline     # must match the Mac's latest commit
```

Line endings: keep `core.autocrlf` at `true` (Git for Windows default) or `input`. Do not let an
editor rewrite whole files to CRLF; the diff would touch every line and make merging back painful.
`scripts/*.sh` must stay LF.

---

## 5. Build, test and run on Windows

From `windows\`:

```powershell
./scripts/test.ps1      # builds Core, Services, Platform, runs all unit tests, then builds the WinUI app
dotnet test tests/Thambi.Core.Tests
dotnet test tests/Thambi.Services.Tests
dotnet run --project src/Thambi.App -p:Platform=x64 -p:ThambiUnpackaged=true    # ARM64 on Arm PCs
```

The counts must be at least Core 356, Services 134 with nothing failing. Fewer means tests were
not found.

MSIX package: open `Thambi.sln` in Visual Studio, platform `x64`, startup project `Thambi.App`,
F5. Or `dotnet publish src/Thambi.App -c Release -p:Platform=x64 -p:GenerateAppxPackageOnBuild=true`.

App data: `%LOCALAPPDATA%\Thambi` (log: `thambi.log`, counts and labels only).

Then follow `windows.md` from section 3 ("First launch") onward. It has the money rules (about 40
live questions for the whole check, stop and ask past 50) and the list of what may and may not be
changed.

---

## 6. Rules that keep Mac and Windows from drifting

1. **One branch of truth.** Work on Windows in `windows-check` (from `study-next`). Merge it back
   into `study-next` on the Mac. Pull before you start a sitting on either machine, push when you
   stop.
2. **Windows sittings change only `windows/`**, plus `windows/WINDOWS-REPORT.md`, and the
   **Tests to check** table and **Log** in `windows.md`. The Mac app (`leanring-buddy*`, `Tests/`,
   top-level `scripts/`, `Vendor/`, `docs/`) is changed only on the Mac.
3. **A rule change goes on both sides in the same piece of work.** If you change a pure rule in
   `Thambi.Core` (search, memory, dictionary, notes parsing, drawing language, routing, privacy,
   flashcard schedule), write in the `windows.md` Log what changed so the Mac side gets the same
   change, with the Swift file named from `ARCHITECTURE.md` §4. The reverse also holds.
4. **Every bug fix in a pure file gets a test** that fails before and passes after: Swift in
   `Tests/` (run by `scripts/run-tests.sh`), C# in the matching `windows/tests` file.
5. **File formats are shared** (section 2). Never rename a JSON key on one side only. New fields
   are optional when read.
6. **Package versions** live only in `windows/Directory.Packages.props`; the .NET SDK version only
   in `windows/global.json`. The sherpa-onnx version (2.0.3) must match `scripts/fetch-sherpa-onnx.sh`
   on the Mac, because both load the same voice model.
7. **Switched-off features stay off**: `ThambiFeatures.ComputerControl` (Windows) and
   `ThambiFeatures.computerControl` (Mac) are `false`.
8. **Privacy policy version**: if `leanring-buddy/Legal/PRIVACY.md` changes, raise
   `ThambiPrivacy.currentVersion` on the Mac. Windows has no consent-version check yet; if you add
   one, use the same number.
9. **Secrets never travel through git**: `sentry.env`, `*.env`, `thambi-keys.env`,
   `google-services.json`, `GoogleService-Info.plist`, `local.properties` are all git-ignored.
   Copy them by hand if needed (USB, not chat or email).
10. **Leave a Log entry** in `windows.md` at the end of every sitting on either machine: date,
    machine, what changed, test counts, what the other side has to do.

---

## 7. Where to start on the laptop

1. Install section 3's required tools.
2. Clone and switch to `windows-check` (section 4).
3. `./scripts/test.ps1`; fix the first WinUI build errors in `src/Thambi.App` with the smallest
   clear change, one commit each.
4. Run the app, sign in, and work through `windows.md` sections 3 to 9 with
   `windows/WINDOWS-CHECKLIST.md`.
5. Write `windows/WINDOWS-REPORT.md`, add the Log entry, push `windows-check`.
6. Back on the Mac: merge `windows-check` into `study-next`, port any rule changes the Log asks
   for, run `scripts/run-tests.sh` and `windows/scripts/test.sh`.
