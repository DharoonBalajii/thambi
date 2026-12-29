# Thambi for Windows

The Windows version of Thambi, the study buddy that sees your screen, answers out loud, points at
what it is talking about and answers from your own notes. Hold **Ctrl + Alt**, ask, let go.

This folder is a separate .NET solution next to the Mac app. Why it is built the way it is
(C# / .NET 10, WinUI 3, Win32 overlay, the alternatives considered) is in
[ARCHITECTURE.md](ARCHITECTURE.md). What still has to be checked on a real PC is in
[WINDOWS-CHECKLIST.md](WINDOWS-CHECKLIST.md).

> **Status:** Built and smoke-tested on Windows 11 x64. See the
> [Windows test report](fixes-made-for-windows.md) for coverage and outstanding release checks.

## What it does today

| | |
|---|---|
| Push-to-talk | Hold Ctrl + Alt (or Shift + Ctrl, or either with Space) anywhere; Thambi listens while held and answers when you let go. Any other key while holding cancels, so Ctrl + Alt + Del and AltGr letters never ask anything. |
| Typed questions | Ctrl + Alt + T opens the Ask box. "Ask about my screen" answers out loud like the shortcut; "Ask my notes" gives a written answer with numbered sources. |
| Screen reading | One screenshot per monitor, cursor monitor first, sent with the question. Thambi's own windows are left out, and so are password managers, programs you add to "Never capture", private browser windows and the program you are typing a password into (painted over, and the AI is told why). |
| Draw while talking | While you hold the talk keys, drag the mouse to circle or underline what you mean. Your marks go into the screenshot in amber and nothing underneath is clicked. |
| Pointing | The buddy flies to what it is talking about, points with an arrow and a label, and draws boxes, underlines and circles, each timed to the sentence that mentions it. |
| Your notes | Add PDFs (scans are read with Windows OCR), .pptx slides with speaker notes, .docx, text and pictures in Library. Answers cite them; Restricted mode answers only from them. |
| Voice | Thambi's own voice (Kyutai's Pocket TTS, on the CPU through sherpa-onnx), downloaded once (98 MB) and checked by SHA-256. The Windows voice speaks until it is ready, and on ARM64 PCs for now. |
| Hearing you | Spoken questions go to AssemblyAI with a short-lived pass from Thambi Cloud, so there is no key to add. Or hear them on the PC with Moonshine (downloaded once, 111 MB), which dictation uses too. |
| Memory and dictionary | "Remember that…" / "forget…", and a dictionary that fixes names and course words in what you said. Plain text files. |
| Drawings and 3D | Ask for a diagram, a graph or a 3D model (heart, cell, engine, pendulum, gears, lungs and 14 more) and it is drawn in its own window, part by part as Thambi explains. |
| Type by voice | Off by default. Hold the chosen keys in any app and your words are typed where the cursor is. |
| Captions | What Thambi says, at the bottom of the screen. |
| Practice | Flashcards on a spaced schedule (free), quizzes from your own notes and answers checked by the AI (a few paise each). |
| Exam plan | Units and past papers in, a day-by-day plan out, with the questions that keep coming back. Exports to your calendar. |
| Friends | Off by default. **Online**: add friends anywhere by friend code and chat through your Thambi server, encrypted end to end (the server can't read messages), with who is online and a safety code to check. Works with Thambi on a Mac too. **Same Wi-Fi**: see what friends are studying, chat, focus together and share notes, drawings and cards, PC to PC with no server (PCs only). |
| Thambi Cloud | Sign in with a Thambi account in Settings (it opens your browser), or paste an access token. Answers come through the Thambi server, which chooses the model. No AI key on your PC. |
| Erase everything | Settings, Privacy: removes your online friends profile from the server, every token and key from Credential Manager, and the whole Thambi folder, then closes. |
| Board | Draw with a pen, text and nine marks. Replay your steps, make a mind map, comparison or chart, and export a PNG. Export before closing the app to keep a copy. |
| Recorded lectures | In Notes, choose a WAV, MP3 or M4A file you have permission to transcribe. Windows decodes it locally and Moonshine adds timestamps. Save the draft to Library. |
| Offline study | Search saved material, read extracted text, make cards and compare a teach-back response with the answer's keywords. Rate your own answer. |

Settings includes explanation depth, language, optional target snapping and low-power mode.

### Voice preview for Windows x64

In **Settings → English voice**, use **Preview voice** to compare the installed voices. Calm prefers Microsoft Hazel, then another installed female English voice, then the Windows default. Calm slightly lowers pitch and pace. The speed slider still applies. Lite and English screen answers use one continuous playback stream per answer. Pocket remains selectable for screen answers.

Open **Voice** and choose **Test mic locally** to see your transcript without a Cloud account. Sign in for **Start voice**. Lite uses Windows speech. Balanced tests Kokoro first. Use headphones to interrupt by speaking. On speakers, listening pauses during playback. Escape ends the session. The Voice page sends only text to the answer service. Existing push-to-talk and screen answers keep their own settings.

Read the [voice benchmark and remaining checks](tools/VoiceBench/README.md).

### Ask from a browser

Sign in through Settings. Under **Shortcut → Ctrl + Enter in browsers**, choose **Answer the visible question**. In Chrome, Edge, Firefox, Brave, Vivaldi or Opera, focus a regular page and press **Ctrl + Enter**. Thambi sends an image of the browser area on its main display to Thambi Cloud and shows the answer in Ask. Keep sensitive content and floating windows out of that area. Press Escape to cancel.

The default **Show setup** opens Settings without sending an image. Choose **Leave it to the browser** to restore normal browser behavior. Ctrl + Enter inside the Thambi question box still submits typed text.

Live lecture capture, hands-free interruption, reading an open PDF and iPhone import remain open.
See ARCHITECTURE.md §7.

## What you need

- Windows 10 version 2004 (build 19041) or later; Windows 11 recommended.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (10.0.100 or later).
- To build the app: Visual Studio 2026 with the **WinUI application development** workload, or
  the .NET SDK alone for an unpackaged `dotnet run`.
- A Thambi account (made when you first sign in). The server address is built in, and there are
  no API keys to add.

## Build and run

From this folder (`windows/`):

```powershell
dotnet run --project src/Thambi.App -p:Platform=x64 -p:ThambiUnpackaged=true
```

This builds and starts Thambi without installing a package (the Windows App SDK runtime is
bundled). Use `-p:Platform=ARM64` on Arm PCs.

To build the MSIX package instead, open `Thambi.sln` in Visual Studio, pick the `x64` platform,
set **Thambi.App** as the startup project and press F5 (Visual Studio deploys the package). From
the command line:

```powershell
dotnet publish src/Thambi.App -c Release -p:Platform=x64 -r win-x64 --self-contained true -p:GenerateAppxPackageOnBuild=true
```

This bundles .NET. The package still requires Windows App Runtime 1.8.
For local package inspection only, add `-p:AppxPackageSigningEnabled=false`.
Installation needs a trusted signing certificate whose subject matches `Publisher` in
`src/Thambi.App/Package.appxmanifest` before it can be installed.

### Keys

Press **Sign in** in **Settings** in the app. Your browser opens the Thambi server's sign-in page
(Clerk); once you are signed in there and press Continue, the page hands a short-lived pass to
Thambi on this PC only (127.0.0.1), and Thambi trades it for an access token. Your email stays
with Clerk. You can also paste a Thambi Cloud token under "I have an access token". The token
is the only secret. They go straight into Windows Credential Manager (this account, this PC,
not roamed) and are never shown, logged or written to a file. The online friends key is made on
this PC, kept there, and only its public half is sent.

### Crash reports

Builds send crash reports to Sentry only if the repository root has a `sentry.env` (git-ignored;
copy `sentry.env.example`) with `SENTRY_DSN_WINDOWS=` filled in. The address is built into the app
as assembly metadata. Debug builds send nothing unless `THAMBI_SENTRY_IN_DEBUG=1` is set. Reports
hold the error's type and stack only (no messages, user, PC name or breadcrumbs), and students can
turn them off in Settings, Privacy.

### Key file

If you prefer a file: copy `.env.example` to `.env` in the folder you run `dotnet run` from, or to
`%LOCALAPPDATA%\Thambi\thambi-keys.env`, and fill it in. On the next launch Thambi moves the keys
into Credential Manager and **deletes the file**. `.env` is git-ignored. Never paste keys into
chat, issues or commits.

### Where Thambi keeps things

`%LOCALAPPDATA%\Thambi`: `settings.json`, `memory.txt`, `dictionary.txt`, `Library\` (your
materials' text and an index, in the same format as the Mac app), `Notes\`, `Practice\`
(flashcards and exam plans in the Mac's format, and study progress), `Friends\` (your name,
friends and messages, only if you turn friends on; online friends in `Friends\Online`) and
`thambi.log` (counts and labels only: no keys, transcripts or screen text).

## Tests

```bash
./scripts/test.sh          # macOS / Linux
```

```powershell
./scripts/test.ps1         # Windows: also builds the WinUI app
```

They build Core, Services and the Windows platform layer and run the unit tests: the Mac's rules
(library search, memory, dictionary, notes, speech, routing), plus the Windows-only parts
(keyboard state machine with AltGr and Ctrl + Alt + Del, PCM conversion, AssemblyAI turns, request
building, DPI mapping, the ask flow with fakes, library storage in the Mac format, overlay frames,
computer-control rules with a fake screen, dictation, captions, flashcards, plans, two friends
talking over loopback with real encryption, online friends against a fake server, the chat
encryption against RFC test vectors and a box sealed by the Mac, screenshot privacy, and draw
while talking).
No test touches the network or spends API credit. Set `THAMBI_RENDER_DIR` to a folder to save the
overlay test frames as PNGs.

## Layout

```
src/Thambi.Core              pure rules and the ask flow, behind interfaces (net10.0, no packages)
src/Thambi.Services          Thambi Cloud, AssemblyAI, Pocket TTS voice, Moonshine, model downloads, library, friends, storage, rendering (net10.0)
src/ThirdParty.SherpaOnnx    sherpa-onnx's C# wrapper, unchanged (Apache-2.0)
src/Thambi.Platform.Windows  keyboard hook, capture, microphone, voice, OCR, overlay, tray, ThambiHost
src/Thambi.App               WinUI 3 study window and MSIX manifest
tests/                       xUnit tests for Core and Services
```
