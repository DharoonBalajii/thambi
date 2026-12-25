# Thambi for Windows

The Windows version of Thambi, the study buddy that sees your screen, answers out loud, points at
what it is talking about and answers from your own notes. Hold **Ctrl + Alt**, ask, let go.

This folder is a separate .NET solution next to the Mac app. Why it is built the way it is
(C# / .NET 10, WinUI 3, Win32 overlay, the alternatives considered) is in
[ARCHITECTURE.md](ARCHITECTURE.md). What to do on a real PC, step by step, is in
[windows-to-test.md](../windows-to-test.md); the longer list of the older features is in
[WINDOWS-CHECKLIST.md](WINDOWS-CHECKLIST.md).

> **Status:** written on a Mac. An early version of the layers without windows was compiled and
> tested there. Everything added since (December 2026) has been read against the types it uses, but
> not compiled, and none of its tests has run. The app has not yet been built or run on Windows.

## What it does today

| | |
|---|---|
| Push-to-talk | Hold Ctrl + Alt (or Shift + Ctrl, or either with Space) anywhere; Thambi listens while held and answers when you let go. Any other key while holding cancels, so Ctrl + Alt + Del and AltGr letters never ask anything. |
| Typed questions | Ctrl + Alt + T opens the Ask box. "Ask about my screen" answers out loud like the shortcut; "Ask my notes" gives a written answer with numbered sources. |
| Screen reading | A screenshot of the monitors your question is about: the one with the cursor, the one with the window in front, and any you drew on. The others follow when you mention them or the AI needs them. Thambi's own windows are left out, and so are password managers, programs you add to "Never capture", private browser windows and the program you are typing a password into (painted over, and the AI is told why). |
| Draw while talking | While you hold the talk keys, drag the mouse to circle or underline what you mean. Your marks go into the screenshot and nothing underneath is clicked. A rough circle becomes a clean one, Shift draws a straight line, Escape takes the last stroke back. |
| Pointing | The buddy flies to what it is talking about, points with an arrow and a label, each timed to the sentence that mentions it. |
| Highlighting | Ten kinds of marks drawn live on your screen: highlighter, box, circle, underline, arrow, numbers, bracket, spotlight, tick and cross. Four colours, clean or hand-drawn, and you choose how long they stay. Ctrl + Alt + X clears them; "Save as picture" keeps the page. |
| Thambi's eyes | "Thambi can see my screen" in the menu of the icon near the clock: off for an hour, or until you turn it on. |
| What leaves this PC | A page with every outside address, what goes there, when it was last used and a switch for each. Private mode closes them all. |
| Free answers | Sums, "say that again", "open my notes", a focus timer, and a question you asked before are answered on the PC. |
| Your notes | Add PDFs (scans are read with Windows OCR), .pptx slides with speaker notes, .docx, text and pictures in Library. Answers cite them; Restricted mode answers only from them. |
| Voice | Thambi's own voice (Kyutai's Pocket TTS, on the CPU through sherpa-onnx), downloaded once (98 MB) and checked by SHA-256. The Windows voice speaks until it is ready, and on ARM64 PCs for now. |
| Hearing you | Spoken questions go to AssemblyAI with a short-lived pass from Thambi Cloud, so there is no key to add. Or hear them on the PC with Moonshine (downloaded once, 111 MB), which dictation uses too. |
| Memory and dictionary | "Remember that…" / "forget…", and a dictionary that fixes names and course words in what you said. Plain text files. |
| Drawings and 3D | Ask for a diagram, a graph or a 3D model (heart, cell, engine, pendulum, gears, lungs and 14 more) and it is drawn in its own window, part by part as Thambi explains. |
| Type by voice | Off by default. Hold the chosen keys in any app and your words are typed where the cursor is. |
| Captions | What Thambi says, at the bottom of the screen. |
| Notes | Write, edit, search, copy into Word, save as PDF or Markdown, and a small box that stays on top. |
| Today | Cards due, today's plan tasks, streak, focus timer, and one reminder a day if you want it. |
| Practice | Flashcards on a spaced schedule (free), quizzes from your own notes, answers checked by the AI (a few paise each), explaining it back, a mistake notebook, and export for Anki or a spreadsheet. |
| Concept map, spoken revision | A subject drawn as a map; a file read to you as a short revision. |
| Skills, routines, longer jobs | Your own instructions, things done at a set time, and a question bank worked through with the price shown first. |
| Lectures | Written down on the PC while you listen, then made into notes. The sound is not kept. Not on Arm PCs yet. |
| Send to my phone | Off by default. Notes, cards, plans and exam dates through your Thambi server. |
| Exam plan | Units and past papers in, a day-by-day plan out, with the questions that keep coming back. Exports to your calendar. |
| Friends | Off by default. **Online**: add friends anywhere by friend code and chat through your Thambi server, encrypted end to end (the server can't read messages), with who is online and a safety code to check. Works with Thambi on a Mac too. **Same Wi-Fi**: see what friends are studying, chat, focus together and share notes, drawings and cards, PC to PC with no server (PCs only). |
| Thambi Cloud | Sign in with a Thambi account in Settings (it opens your browser), or paste an access token. Answers come through the Thambi server, which chooses the model. No AI key on your PC. |
| Erase everything | Settings, Privacy: removes your online friends profile from the server, every token and key from Credential Manager, and the whole Thambi folder, then closes. |

Not on Windows: reading the PDF that is open in another program (drop it on the Ask page instead)
and iPhone import (scan with the phone app instead). See ARCHITECTURE.md §7.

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
dotnet publish src/Thambi.App -c Release -r win-x64 -p:Platform=x64 -p:GenerateAppxPackageOnBuild=true
```

`-r win-x64` is what puts ready-made machine code in, so that it starts faster. Before handing out a
build, let `scripts/check-release.ps1` look through it (with `-Build` it also takes the `.msix`).

A package needs a signing certificate whose subject matches `Publisher` in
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
(flashcards, exam plans, mistakes and skills in the Mac's format, and study progress), `Conversations\`
(sealed: only your Windows account on this PC can open them), `Friends\` (your name,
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
