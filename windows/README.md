# Thambi for Windows

The Windows version of Thambi, the study buddy that sees your screen, answers out loud, points at
what it is talking about and answers from your own notes. Hold **Ctrl + Alt**, ask, let go.

This folder is a separate .NET solution next to the Mac app. Why it is built the way it is
(C# / .NET 10, WinUI 3, Win32 overlay, the alternatives considered) is in
[ARCHITECTURE.md](ARCHITECTURE.md). What still has to be checked on a real PC is in
[WINDOWS-CHECKLIST.md](WINDOWS-CHECKLIST.md).

> **Status:** written and unit-tested on a Mac. The portable layers and the Windows platform
> layer compile there and 354 tests pass. The app itself has not yet been built or run on Windows.

## What it does today

| | |
|---|---|
| Push-to-talk | Hold Ctrl + Alt (or Shift + Ctrl, or either with Space) anywhere; Thambi listens while held and answers when you let go. Any other key while holding cancels, so Ctrl + Alt + Del and AltGr letters never ask anything. |
| Typed questions | Ctrl + Alt + T opens the Ask box. "Ask about my screen" answers out loud like the shortcut; "Ask my notes" gives a written answer with numbered sources. |
| Screen reading | One screenshot per monitor, cursor monitor first, sent with the question. Thambi's own windows are left out. |
| Pointing | The buddy flies to what it is talking about, points with an arrow and a label, and draws boxes, underlines and circles, each timed to the sentence that mentions it. |
| Your notes | Add PDFs (scans are read with Windows OCR), .pptx slides with speaker notes, .docx, text and pictures in Library. Answers cite them; Restricted mode answers only from them. |
| Voice | The local Thambi voice server on `127.0.0.1:8789` if it is running, otherwise the Windows voice. |
| Memory and dictionary | "Remember that…" / "forget…", and a dictionary that fixes names and course words in what you said. Plain text files. |
| Drawings and 3D | Ask for a diagram, a graph or a 3D model (heart, cell, engine and more) and it is drawn in its own window, part by part as Thambi explains. |
| Do it for me | Off by default. When on, Thambi can click and type for you, asking first. Enter allows a step, Escape stops everything. |
| Type by voice | Off by default. Hold the chosen keys in any app and your words are typed where the cursor is. |
| Captions | What Thambi says, at the bottom of the screen. |
| Practice | Flashcards on a spaced schedule (free), quizzes from your own notes and answers checked by the AI (a few paise each). |
| Exam plan | Units and past papers in, a day-by-day plan out, with the questions that keep coming back. Exports to your calendar. |
| Friends | Off by default. Friends on the same Wi-Fi see what you are studying, chat, focus together and share notes, drawings and cards. PC to PC, encrypted, no server. Works between PCs only for now. |

Not yet on Windows: barge-in, reading an open PDF, teach-back, lecture capture and iPhone import.
See ARCHITECTURE.md §7.

## What you need

- Windows 10 version 2004 (build 19041) or later; Windows 11 recommended.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (10.0.100 or later).
- To build the app: Visual Studio 2026 with the **WinUI application development** workload, or
  the .NET SDK alone for an unpackaged `dotnet run`.
- An OpenRouter API key (answers). An AssemblyAI key is optional: without one, questions are
  heard by Windows speech recognition (turn on Settings → Privacy & security → Speech → Online
  speech recognition).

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
dotnet publish src/Thambi.App -c Release -p:Platform=x64 -p:GenerateAppxPackageOnBuild=true
```

A package needs a signing certificate whose subject matches `Publisher` in
`src/Thambi.App/Package.appxmanifest` before it can be installed.

### Keys

Paste your keys into **Settings** in the app. They go straight into Windows Credential Manager
(this account, this PC, not roamed) and are never shown, logged or written to a file.

If you prefer a file: copy `.env.example` to `.env` in the folder you run `dotnet run` from, or to
`%LOCALAPPDATA%\Thambi\thambi-keys.env`, and fill it in. On the next launch Thambi moves the keys
into Credential Manager and **deletes the file**. `.env` is git-ignored. Never paste keys into
chat, issues or commits.

### Where Thambi keeps things

`%LOCALAPPDATA%\Thambi`: `settings.json`, `memory.txt`, `dictionary.txt`, `Library\` (your
materials' text and an index, in the same format as the Mac app), `Notes\`, `Practice\`
(flashcards and exam plans in the Mac's format, and study progress), `Friends\` (your name,
friends and messages, only if you turn friends on) and `thambi.log` (counts and labels only: no
keys, transcripts or screen text).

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
computer-control rules with a fake screen, dictation, captions, flashcards, plans, and two friends
talking over loopback with real encryption).
No test touches the network or spends API credit. Set `THAMBI_RENDER_DIR` to a folder to save the
overlay test frames as PNGs.

## Layout

```
src/Thambi.Core              pure rules and the ask flow, behind interfaces (net10.0, no packages)
src/Thambi.Services          OpenRouter, AssemblyAI, voice server, library, storage, rendering (net10.0)
src/Thambi.Platform.Windows  keyboard hook, capture, microphone, voice, OCR, overlay, tray, ThambiHost
src/Thambi.App               WinUI 3 study window and MSIX manifest
tests/                       xUnit tests for Core and Services
```
