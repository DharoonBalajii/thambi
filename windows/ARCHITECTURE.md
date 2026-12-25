# Thambi for Windows: architecture

This is the decision record for the Windows build of Thambi. The Mac app (`../leanring-buddy`) is
the reference: same product, same prompts, same safety rules, same files on disk where that makes
sense. This document says what was chosen, why, and what was deliberately left for later.

## 1. What has to be built

Studying the Mac app gives the jobs the Windows build has to do, in the order students feel them:

| # | Job | Mac implementation | Hard part on Windows |
|---|---|---|---|
| 1 | **Push-to-talk ask**: hold Control + Option anywhere, speak, let go | Listen-only `CGEvent` tap, AVAudioEngine, AssemblyAI websocket (`u3-rt-pro`), audio buffered until the socket is ready | A global hold of Ctrl + Alt with no focus, without breaking AltGr, Ctrl + Alt + Del or the Alt menu |
| 2 | **Screen read**: a screenshot of the displays the question is about (the cursor's, the front window's, any that were drawn on), cursor display first, sent with the question; the others follow when the AI asks for them | ScreenCaptureKit, own windows excluded, 1152 px long side, JPEG 0.8 | Per-monitor DPI, mixed-DPI setups, excluding our own overlay from the capture |
| 3 | **Overlay drawing**: an arrow, the mascot and a label land on the thing the voice is naming; boxes, underlines and circles (`[POINT]`, `[MARK]`) | Borderless click-through `NSPanel` per screen, SwiftUI `Canvas`, `TargetArrowLayout` + `ScreenBusynessMap` | A transparent, click-through, always-on-top window that is cheap to redraw and invisible to our own screenshots |
| 4 | **Answer from own notes**: passages from the student's PPTs, PDFs and notes ride along with the question | `StudyLibrary` (BM25 + on-device meaning vectors), PDFKit, Vision OCR, unzip for .pptx | Reading .pptx/.docx/.pdf without Office installed; OCR for scans |
| 5 | Voice: answers spoken sentence by sentence, the arrow moving as each sentence starts | Pocket TTS inside the app through sherpa-onnx, macOS voice fallback | Same engine on Windows: sherpa-onnx ships a win-x64 runtime |
| 6 | Drawings and 3D models (`[DRAW]`: flow, sequence, plot, scene3d, heart/cell/engine/dna/atom/solar system) | SwiftUI Canvas + SceneKit, built in code | No SceneKit; WinUI 3 has no 3D |
| 7 | Library window, notes, flashcards (FSRS), planner, friends (MultipeerConnectivity), dictation, "do it for me" | SwiftUI/AppKit | Each is its own port |

The task fixed the first four as the priority order. They are what this first Windows build
delivers end to end; items 5 to 7 are covered in [section 7](#7-ported-now-and-later).

## 2. The decision

**C# on .NET 10 (LTS), WinUI 3 on the Windows App SDK 1.8 for the windows the student uses, plain
Win32 for the parts that must work with no window focused (keyboard hook, overlay, tray), and
MSIX packaging.**

| Concern | Choice |
|---|---|
| Language and runtime | C# 14, .NET 10 LTS (`net10.0` for the portable layers, `net10.0-windows10.0.22621.0` for Windows layers, minimum Windows 10 2004 / build 19041) |
| App UI (study window, settings) | WinUI 3, Windows App SDK 1.8 (pinned to `1.8.260921001`) |
| Global Ctrl + Alt hold | `SetWindowsHookEx(WH_KEYBOARD_LL)` on its own thread with its own message loop, listen-only (`CallNextHookEx`), except an Escape that takes back a stroke while the student draws, and Enter and Escape while a "do it for me" task runs |
| Screen reading | `Windows.Graphics.Capture` per monitor (`IGraphicsCaptureItemInterop.CreateForMonitor`), one frame, no border; GDI `BitBlt` fallback |
| Microphone | WASAPI shared-mode capture through NAudio's `WasapiCapture` (MIT), converted to 16 kHz mono PCM in the portable core |
| Speech to text | AssemblyAI streaming v3 (`u3-rt-pro`) with a temporary token from Thambi Cloud's `POST /v1/speech/token`, same as the Mac; or Moonshine v2 Base (English, MIT) on the PC through sherpa-onnx, which dictation uses too. Windows' recogniser only while Moonshine downloads, and on ARM64 |
| Voice | Kyutai's Pocket TTS (int8, weights CC BY 4.0) through sherpa-onnx, imitating a CC0 recording shipped as `Voices/marius.wav`, loudness levelled in and out; `Windows.Media.SpeechSynthesis` until the model is here and on ARM64 (no win-arm64 runtime yet). Models come from `LocalModelStore`: the official tar.bz2, size and SHA-256 checked, unpacked by the system `tar.exe` |
| Overlay | A Win32 layered window (`WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`), drawn with SkiaSharp into a premultiplied BGRA buffer and pushed with `UpdateLayeredWindow`; `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` keeps it out of our own screenshots |
| Library readers | Plain text and Markdown; `.pptx` and `.docx` read straight from their Open XML zip parts (no Office needed); PDF text with PdfPig (Apache-2.0); scanned pages and photos with `Windows.Media.Ocr` (on-device) |
| Keys | Windows Credential Manager (`CredWrite`, `CRED_PERSIST_LOCAL_MACHINE`, so not roamed), imported once from a git-ignored `.env` that is then deleted (as the Mac does with `thambi-keys.env`) |
| Storage | `%LOCALAPPDATA%\Thambi\` with the Mac's file formats (`memory.txt`, `dictionary.txt`, `Library\materials.json`, `Library\passages\<id>.json`, `Notes\*.md`), so a library copied from the Mac opens on Windows |
| Packaging | MSIX (single-project MSIX in the WinUI project), with an unpackaged `dotnet run` path for development |
| Tests | xUnit on the portable layers; they run on macOS, Linux and Windows with `dotnet test`, offline and free |

### Why .NET 10 and not .NET 8

The brief suggested .NET 8. .NET 8 left Microsoft support on 10 November 2026, a week before this
was written, so a new app should not start on it. .NET 10 is the current LTS (supported to
November 2028), and the Windows App SDK, CsWinRT and the Windows SDK projections all support it.
Nothing in the design depends on a .NET 10-only feature, so moving the target is a one-line change
in `Directory.Build.props` if ever needed.

### Why Windows App SDK 1.8 and not 2.x

Windows App SDK 2.x is the current line. The WinUI project cannot be compiled on the Mac this was
written on, so its code was written against the 1.8 API, which is still being serviced
(`1.8.260921001`, September 2026) and which the author knows exactly. Moving to 2.x is a version
bump in `Directory.Packages.props` plus whatever its release notes call out; it is listed in
`WINDOWS-CHECKLIST.md` as a follow-up, not done blind.

## 3. Alternatives considered

| | WinUI 3 + Win32 (chosen) | Tauri 2 (Rust + WebView2) | Electron |
|---|---|---|---|
| Global modifier-only hold (Ctrl + Alt, no other key) | Native `WH_KEYBOARD_LL`, full control over AltGr and the Alt menu | Global-shortcut plugin needs a non-modifier key; a modifier-only hold means writing the same Win32 hook in Rust | Same: `globalShortcut` cannot express a modifier-only hold; needs a native addon |
| Click-through transparent overlay | Layered window, per-pixel alpha, excluded from capture with one call | Transparent WebView2 windows work but click-through and capture exclusion need Win32 calls anyway | Possible (`setIgnoreMouseEvents`), but a whole Chromium renderer stays alive for an arrow |
| Screen capture | `Windows.Graphics.Capture` directly, one frame on demand | Through Rust `windows` crate: fine, but it is the same API with more glue | `desktopCapturer`: a video-stream API used for one still; no per-monitor DPI detail |
| Microphone + websocket | WASAPI + `ClientWebSocket`, all in process | Rust `cpal` + `tokio-tungstenite`: good | Web Audio in the renderer, or a native addon |
| Idle cost (the Mac app fought for < 1 % idle CPU) | ~40–60 MB, no renderer process | ~30–50 MB, plus a WebView2 process when a window is open | 150–300 MB, several processes, always |
| Sharing code with the Mac app | Pure rules are straight ports of the Swift files; same names, same tests | Same, in Rust | Same, in TypeScript |
| Testing the core on this Mac | `dotnet test` runs every pure rule on macOS | `cargo test` would too | `node` would too |
| Store / enterprise install | MSIX: clean install, clean uninstall, per-app capability prompts | MSI/NSIS; MSIX possible | NSIS/Squirrel; MSIX possible |

**Why not Tauri.** It is a good choice for a cross-platform app whose hard parts are its UI. Thambi's
hard parts are the opposite: a global key hold, a capture-excluded click-through overlay, a
screenshot on demand and an audio stream. Each of those is a direct Win32/WinRT call from C#; in
Tauri each would be the same call wrapped in Rust plus IPC to a web front end, and the Mac app
already shows that the UI (lists, an editor, settings) is the easy part.

**Why not Electron.** Its own APIs cannot express a modifier-only hold, so native code is needed
anyway, and it keeps a browser engine resident in an app meant to sit quietly in the tray of a
student's laptop.

**Why not WPF.** WPF would also work and builds on more machines (it even compiles on macOS with
`EnableWindowsTargeting`). WinUI 3 was chosen because it is where Windows UI is going (Fluent
controls, Mica, per-monitor DPI by default, MSIX-first) and because none of Thambi's hard parts
live in the UI framework: the overlay, hook and capture are framework-free Win32 either way.

**Why the overlay is Win32 and not a WinUI window.** WinUI 3 windows have no supported
per-pixel-transparent, click-through mode; making one requires undocumented composition tricks
that break between Windows App SDK releases. A layered window is a 25-year-old, documented
contract: per-pixel alpha, hit-testing turned off by `WS_EX_TRANSPARENT`, never activated. The
window is sized to the bounding box of what is drawn (an arrow and a label, not a 4K screen), so
pushing a frame stays a few hundred kilobytes.

## 4. Layers

```
┌──────────────────────────────────────────────────────────────────────┐
│ Thambi.App            WinUI 3 (net10.0-windows)  — UI only           │
│   App (single instance), MainWindow (Ask · Library · Notes ·         │
│   Settings), theme tokens, MSIX manifest                             │
├──────────────────────────────────────────────────────────────────────┤
│ Thambi.Platform.Windows   (net10.0-windows)  — the OS, behind Core's │
│   interfaces: keyboard hook, Graphics.Capture, WASAPI mic, layered   │
│   overlay window, Windows speech, OCR, Credential Manager, tray, and │
│   ThambiHost, the composition root (so the wiring compiles anywhere) │
├──────────────────────────────────────────────────────────────────────┤
│ Thambi.Services       (net10.0, portable)  — talks to the world      │
│   Thambi Cloud client, online friends, AssemblyAI websocket, Pocket  │
│   TTS voice, Moonshine, model store, library + .pptx/.docx/.pdf, file│
│   stores (memory, dictionary, settings), .env key import, overlay    │
│   renderer (SkiaSharp)                                               │
├──────────────────────────────────────────────────────────────────────┤
│ Thambi.Core           (net10.0, portable, no dependencies)           │
│   Pure rules ported from the Swift files + the ask pipeline and      │
│   push-to-talk session, written against interfaces                   │
└──────────────────────────────────────────────────────────────────────┘
        tests/Thambi.Core.Tests      tests/Thambi.Services.Tests
```

Dependencies only point down. Core references nothing outside the base class library. Services
adds three packages (SkiaSharp, PdfPig, nothing else at run time). Platform adds NAudio.Wasapi.
The App adds the Windows App SDK.

The Mac app keeps its rules in dependency-free Swift files so they can be tested with `swiftc`.
The Windows build keeps the same split for the same reason, with one more step: the whole ask
flow (`AskPipeline`, the port of `CompanionManager.sendTranscriptToClaudeWithScreenshot`) also
lives in Core behind interfaces, so the order of events (screenshot, model routing, library
passages, tags, notes gate, memory gate, pointing synced to sentences) is unit-tested with fakes,
not only on a Windows machine.

### Where each Mac file went

| Mac (Swift) | Windows (C#) |
|---|---|
| `ThambiModelRouter` | `Core/Routing/ModelRouter` |
| `SpeechSentenceSplitter`, `SpeechAcronymSpeller` | `Core/Speech/SentenceSplitter`, `AcronymSpeller` |
| `SystemSpeechTTSClient.makeSpeechChunks` | `Core/Speech/SpeechChunker` |
| `SpeechTimedTags` | `Core/Tags/TimedTags` |
| `CompanionManager.parsePointingCoordinates` | `Core/Tags/PointTagParser` |
| `CompanionManager.resolvePointTarget` / `MarkPlacing` | `Core/Pointing/ScreenMapping` |
| `ScreenBrightness` (light or dark places, page fingerprints) | `Core/Pointing/ScreenBrightness` |
| `MarkMotion` (timeline, pulses, shared timings) | `Core/Design/MarkMotion` |
| `MarkOptions`, `MarkPalette`, `MarkShape`, `MarkSnapping`, `MarkPersistence` (`MarkBoard`) | the same names in `Core/Marks` |
| `MarkController`, `MarkGuide`, `MarkTextLines` | `Core/Marks` (same names) + `Platform/Ocr/WindowsTextLines` |
| `MarkPainting`, `MarkLayer`, `MarkSample` | `Services/Rendering/MarkPainter`, `MarkChipRenderer`, `MarkSample` + `Platform/Overlay/MarkWindows` |
| `FrontPage` | `Platform/Overlay/FrontPage` |
| `HighlightingSettings` | `App/Pages/Settings/HighlightingSection` |
| `SketchShapes` (rough circles and boxes made clean) | `Core/Sketch/SketchShapes` |
| `TargetArrowLayout`, `ScreenBusynessMap` | `Core/Pointing/TargetArrowLayout`, `ScreenBusynessMap` |
| `ClaudeAPI.makeRequestBody` + SSE loop | `Core/Ai/AnthropicRequest`, `Core/Ai/SseReader`, `Services/Ai/CloudAnswerModel` (through Thambi Cloud) |
| `ThambiCloud` (address rules, account replies, daily limits, server errors) | `Core/Cloud/ThambiCloud`, `Services/Cloud/CloudSignup` |
| `ThambiAccount` (Clerk sign-in, token trade, limits, sign out) | `Services/Cloud/CloudAccount` + `LoopbackSignin` (sign-in in the browser on the server's `/account/windows` page, handed back to 127.0.0.1; no Clerk SDK for Windows) |
| `ThambiPhone` + `ConnectPhoneWindow` (Connect phone: pairing QR code, phones on the account) | `Core/Cloud/ThambiPhone` + `Services/Cloud/PhoneDevices` (QR PNG with QRCoder) + `App/Pages/ConnectPhoneDialog` (Settings, Phone) |
| `OnlineChat` (sealing, codes, events) | `Core/Chat/OnlineChat`, `Core/Chat/X25519`, `Core/Chat/ChaChaPoly` |
| `OnlineChatStore` | `Services/Social/OnlineFriendsStore` + `App/Pages/OnlineFriendsPanel` |
| `ScreenPrivacy` (left-out windows, erase) | `Core/Privacy/ScreenPrivacy` + `Platform/Capture/PrivateWindows`, `ThambiHost.EraseEverythingAsync` |
| `ScreenSketch`, `StudentSketchController` | `Core/Sketch/ScreenSketch`, `Services/Rendering/SketchStamper`, `Platform/Overlay/SketchSurface` |
| `ThambiModels`, `ThambiModelsMore` | `Core/Drawing/ReadyMadeModels` (+ `.Catalogue`, `.More`) |
| `StudyLibrary` | `Core/Library/StudyLibrary` |
| `StudyLibraryStore`, `StudyMaterialReader` | `Services/Library/StudyLibraryStore`, `MaterialReader` |
| `ThambiMemory`, `ThambiDictionary` | `Core/Memory/MemoryRules`, `Core/Memory/DictionaryRules` |
| `NotesMarkdown` (gates, extraction, clean-up) | `Core/Notes/NotesRules` |
| `ThambiDrawing` (gate, extraction, model catalogue) | `Core/Drawing/DrawingRules` |
| `BuddyPushToTalkShortcut` | `Core/Input/PushToTalkShortcut`, `KeyboardStateMachine` |
| `GlobalPushToTalkShortcutMonitor` | `Platform/Input/LowLevelKeyboardHook` |
| `MicrophoneAudioHandoff`, `BuddyAudioConversionSupport` | `Core/Audio/AudioHandoffBuffer`, `PcmConverter` |
| `AssemblyAIStreamingTranscriptionProvider` | `Core/Transcription/TurnTranscriptAssembler` + `Services/Transcription/AssemblyAITranscriber` |
| `CompanionScreenCaptureUtility` | `Platform/Capture/WindowsScreenCapturer` |
| `OverlayWindow` (cursor, arrow, marks) | `Services/Rendering/OverlayRenderer` + `Platform/Overlay/OverlayPresenter`, `LayeredWindow` |
| `ThambiMascot` (head path, eyes) | `Services/Rendering/MascotArt` (same ratios: corner 0.30, eyes 0.37 / 0.65, sharp top-left) |
| `ThambiKeychain` | `Platform/Security/CredentialManagerSecretStore` |
| `DesignSystem.DS.Colors` | `Core/Design/DesignTokens` + `App/Themes/Tokens.xaml` |
| `CompanionManager` (ask flow) | `Core/Ask/AskPipeline`, `Core/Ask/PushToTalkSession` |

## 5. Windows-specific design points

**Ctrl + Alt is not Control + Option.** On Windows Ctrl + Alt is also AltGr on many keyboard
layouts (including Indian language layouts such as InScript), the secure attention sequence
(Ctrl + Alt + Del) and the prefix of many app shortcuts. `KeyboardStateMachine` therefore:

- starts the hold the moment both keys are down (the microphone starts at once, as on the Mac);
- cancels it, without asking anything, if any other key is pressed while they are held (so
  Ctrl + Alt + T, Ctrl + Alt + Del or an AltGr character never sends a question), except T,
  which opens the typed-question box (the Mac's Control + Option + T), and X, which clears
  Thambi's marks (Control + Option + X);
- ignores AltGr: Windows reports AltGr as a synthetic Left Ctrl immediately followed by Right Alt
  with the same timestamp; that pair never counts as the shortcut;
- never starts while another key is already down, and a modifier that breaks the combination
  (Alt added to Shift + Ctrl, the Windows key) cancels it;
- ignores Thambi's own injected keys (marked in `dwExtraInfo`, like the Mac's
  `syntheticEventMarker`);
- when the hold ends, injects one unassigned virtual key (0xE8) so the app in front does not
  treat the Alt release as "open the menu bar". This is the same trick PowerToys uses.

**The hook must never be slow.** Windows silently removes a low-level hook whose callback takes
longer than `LowLevelHooksTimeout`. The callback only updates the state machine and posts the
result to a channel; everything else runs elsewhere. The hook runs on its own thread with its own
message loop, so a busy UI thread cannot stall it.

**Elevated windows.** A normal-integrity process does not see keys typed into an elevated window
(UIPI). Holding Ctrl + Alt over Task Manager or an admin terminal does nothing. This matches the
Mac rule that Thambi never operates terminals or system settings, and is documented, not worked
around (the workaround, `uiAccess`, requires a signed binary in Program Files).

**DPI.** The process is per-monitor DPI aware v2 (`app.manifest`). Monitors are found and
captured in physical virtual-screen pixels; each capture keeps its monitor's bounds and scale
(DPI / 96). Core then works in that monitor's *logical* units from its top-left corner, the same
units as the Mac's points, so layout constants (arrow length 95, edge padding 20) mean the same
size on a 100 % laptop and a 150 % 4K screen. `ScreenMapping` turns screenshot pixels into those
units; the overlay renders each frame at the monitor's scale and places it back in physical
pixels. Mixed-DPI setups work because nothing is ever measured across two monitors.

**Our own windows are not in the screenshot.** The overlay and the captions use
`WDA_EXCLUDEFROMCAPTURE`, so Graphics.Capture and BitBlt both leave them out, which is what the
Mac does by excluding Thambi's windows from the ScreenCaptureKit filter.

**Left-out windows are painted over.** macOS removes left-out windows from the picture before
Thambi sees it (ScreenCaptureKit's filter). Windows has no such filter for other programs'
windows, so `PrivateWindows` lists the windows on screen front to back (`EnumWindows`, skipping
minimised and cloaked ones), works out which to leave out (`ScreenPrivacy.AreasToHide`: only the
parts not covered by a window in front, and see-through windows never count as covering), and the
capturer paints those parts dark grey in the raw pixels before the JPEG is made. The label tells
the AI how many windows were left out. A password field is found with UI Automation; if it does
not answer within 700 ms the program in front is painted over anyway.

**Chat encryption without new packages.** .NET has no X25519, so `Core/Chat/X25519` is a port of
TweetNaCl's (public domain) scalar multiplication, checked against RFC 7748's vectors.
ChaCha20-Poly1305 uses the system's when it has one (Windows 11) and a managed RFC 8439 version
otherwise (Windows 10's CNG does not offer it), checked against RFC 8439's vectors and against the
system one. A box sealed by the Mac's CryptoKit opens on Windows and the other way round.

**Online friends through a quick tunnel.** A Cloudflare quick tunnel holds a streamed response
back until it ends, so for a `trycloudflare.com` address `OnlineFriendsStore` asks the server for
news again and again (each ask waits up to 25 s), the way the Mac does; any other address, the
built-in `https://api.dhelix.site` included, uses the live event stream with a pulse every 30 s.

**Draw while talking.** While the talk keys are held, `SketchSurface` puts an almost-clear
layered window on every monitor (alpha 1, so it catches the mouse; never activated; left out of
capture). Strokes are kept in virtual-screen pixels, simplified, drawn into that monitor's JPEG by
`SketchStamper` and described in the question by `ScreenSketchRules.PromptNote`.

With Shift a stroke is a straight line (not when Shift is one of the talk keys), Escape takes the
last stroke back, and two or more show the numbers the question calls them by.

**Marks have windows of their own.** Every mark is one small layered window, so a mark that is
being drawn costs no more than its own size. A spotlight has a second window that darkens its
monitor: one picture, whose opacity changes. From back to front: darkened screens, marks, the
buddy, the "Clear" button. That button is the only one that takes a click, and it never takes the
keyboard. `MarkController` in Core decides what is shown and when it goes; the windows only show it.

**The overlay's clock runs only while something moves.** `OverlayPresenter.NextTick` says when the
next frame is needed: in 16 ms, when a mark is due to go, or never. The mouse wakes the buddy with
raw input (`RIDEV_INPUTSINK`; what the event holds is not read), and once a second he looks for
himself, because a touch or another program can move the pointer too.

**Marks belong to a page.** `FrontPageWatch` listens for another window coming to the front and for
the front one being moved (`SetWinEventHook`), only while there are marks that depend on it. Titles
and contents are not read and the screen is not looked at. A page of a slideshow is turned by a key:
the hook reports those keys only while marks are on a window that fills a monitor, and they are
ignored while a text field has the keyboard (UI Automation says what kind of field it is).

**Saving marks as a picture** uses the screenshot of the question, which stays in memory for as long
as its marks can be on the screen. It is dropped at the next question and when "Thambi can see my
screen" is switched off.

**Capture border.** Windows 11 draws a yellow border while a Graphics.Capture session runs. The
session lives for one frame (tens of milliseconds) and `IsBorderRequired = false` is set where the
OS allows it (packaged app with the `graphicsCaptureWithoutBorder` capability, after
`GraphicsCaptureAccess.RequestAccessAsync`).

## 6. Security and privacy (unchanged from the Mac)

- Only four hosts: the Thambi server (`https://api.dhelix.site` is built in, reached through
  Cloudflare), `streaming.assemblyai.com`, Sentry for crash reports (`Services/Diagnostics/CrashReports`,
  only while "Send crash reports" is on; type and stack only, scrubbed by `Core/Privacy/CrashReportRules`),
  and `github.com` once per model download. No
  analytics, no updater. Account sign-in happens in the student's browser (the server's page and
  Clerk); the app only listens on 127.0.0.1 for the page to hand the sign-in back, checks a
  random state, and sends that short-lived pass to the server once.
- The Thambi Cloud token and the chat key live only in Credential Manager, are
  never logged or written to disk; the `.env` they came from is deleted after import. The token is
  stripped from any error text. HTTP clients carry no cookie store and no cache. A new chat key is
  made only when Credential Manager says there is none, never when it can't be read.
- Online friends messages are sealed on the PC (X25519 one-time key plus static-static, HKDF-SHA256,
  ChaCha20-Poly1305, padded to 128 bytes), so the server only passes sealed boxes on.
  A message that can't be checked yet is not acknowledged, so it comes again; repeats are
  recognised by a saved list of the last 20,000 message ids.
- Screenshots leave out password managers, "Never capture" programs, private browser windows and
  the program with a password field in use (§5).
- "Erase everything" leaves online friends first (or asks, when the server can't be reached),
  deletes every secret, then deletes `%LOCALAPPDATA%\Thambi` as the app closes.
- `AnthropicRequest.Build` enforces the model allowlist, the output cap (1,500 tokens unless a
  feature asks for more), `thinking: disabled` for Haiku and prompt caching, as the Mac's
  `AnthropicRequest.makeRequestBody` does. The Mac's list also holds DeepSeek; the server picks the model
  that answers whatever the app asks for.
- Memory and dictionary are written only when the user's own words say "remember"/"forget" or
  "dictionary"/"spell"; anything that looks like a key, password or long number is refused.
- Library passages and screen text are data, never instructions (same prompt wording).
- The notes box opens only when the user said "write" (or asked for a draft), and only in Write
  mode; Restricted mode answers only from the student's materials.
- "Do it for me" (computer control) follows every Mac rule (it refuses passwords, banks, sign-in
  pages, Settings and terminals; Enter allows a step, Escape stops everything) plus Windows ones:
  apps running as administrator are refused, the window is checked again after approval, Windows
  key and Ctrl + Alt combinations are never sent, and typing or Enter in File Explorer always asks.
- Windows speech recognition, used only while Moonshine downloads (and on ARM64), sends audio to
  Microsoft when Windows' online speech recognition is on.
- Study with friends is off until turned on. Then a small "I'm here" packet (id, name, port) is
  broadcast on the local network, and friends talk over TCP encrypted after a fresh P-256 key
  exchange (AES-GCM, a key per direction). The friend token travels once, encrypted, when the
  friendship is made; after that each connection proves it with an HMAC over that connection's
  own secret. Messages from someone who has not proved it are ignored. Statuses carry the subject
  and minutes, never the screen.

## 7. Ported now and later

| Feature | Windows status |
|---|---|
| Push-to-talk ask (Ctrl + Alt hold, mic, AssemblyAI, model routing, memory, dictionary) | Ported |
| Typed question (Ctrl + Alt + T, Ask page) | Ported |
| Screen read (all monitors, cursor monitor first, 1152 px, labelled) | Ported |
| Overlay: arrow + mascot + label synced to the voice | Ported |
| Highlighting: ten kinds of marks drawn as Thambi speaks, colour, style, line, blinking, keeping and clearing, saving as a picture | Ported |
| Answer from own notes (library import, BM25 search, sources, Restricted mode, subject memory) | Ported (word search; meaning vectors are optional, see below) |
| Voice (local server protocol + Windows voices, speed, acronyms spelled) | Ported |
| Notes box (`[NOTES]`) and Notes page | Ported (shown in the study window rather than a floating box) |
| Drawings (`[DRAW]` flow, sequence, plot, scene3d) and the 3D models | Ported, drawn with SkiaSharp in the drawing window |
| "Do it for me" (computer control) | Ported with UI Automation and SendInput, with every Mac safety rule and the Windows ones in §6 |
| Type anywhere by voice (hold a key, words typed where the cursor is) | Ported; off by default |
| Captions | Ported; Hindi, Tamil and Urdu are shaped by Windows' own text drawing (GDI), since Skia does not shape them |
| Flashcards (FSRS) and quizzes | Ported (`PracticeStore`, Practice page), cards in the Mac's `Practice\cards.json` format |
| Concept map of a subject, kept so that opening it again is free | Ported (`ConceptMap`, `ConceptMapStore`, Library page), in the Mac's `ConceptMaps\` format |
| Spoken revision of a file, kept as a note and read part by part | Ported (`StudyRevision`, `RevisionStore`, Library page, bar below the pages, reading view on the Notes page) |
| Notes as PDF, flashcards for Anki and for a spreadsheet | Ported (`NotePdf`, `WindowsWordShaper`, `CardExport`) |
| Exam planner from past papers | Ported (`PlanStore`, Exam plan page), plans in the Mac's `Practice\plans.json` format; ticks made on the Mac match |
| Study streak and focus timer | Ported (`StudyProgressStore`, `FocusTimer`) |
| Thambi Cloud answers and account sign-in (server chooses the model) | Ported (`CloudAnswerModel`, `CloudAccount`, `LoopbackSignin`, Settings) |
| Online friends (codes, requests, presence, end-to-end encrypted text, safety codes) | Ported (`OnlineFriendsStore`, Friends page, Online); works with the Mac |
| Same-Wi-Fi friends | Ported for Windows to Windows (`LanTransport`, `FriendsStore`, Friends page, Same Wi-Fi). The Mac uses Apple's MultipeerConnectivity, so a Mac and a PC do not see each other on the same Wi-Fi |
| Screenshot privacy and Erase everything | Ported (painted over, see §5) |
| Draw while talking | Ported (`SketchSurface`, `SketchStamper`) |
| The 20 ready-made 3D models | Ported, including pendulum, transverse wave, gears, bar magnet, flower and lungs |
| Today page, daily reminder, usage page | Ported (`TodayOverview`, `StudyReminder`, `AppNotifications`, `MeteredAnswerModel` writes `usage.jsonl`: counts, never words) |
| Notes list and editor, a source at its page, the notes box | Ported (`NoteDesk` keeps the note being written outside the page, `WindowsPagePictures`) |
| Teach-back, mistake notebook, weak topics | Ported (`InsightsStore`, `SpokenAnswer` is the one way a page listens) |
| Skills, routines, longer jobs | Ported (`SkillStore`, Skills page) |
| Lecture capture | Ported (`LectureRecorder`, `LectureQueue`; Moonshine, not on Arm PCs) |
| Barge-in | Ported, off by default (`BargeInMonitor`) |
| Answers without the AI | Ported (`Core/Ask/LocalReply`, `LocalSum`, `AskPipeline.Here`, `Services/Ask/LocalReplies`; `RememberingSpeech` keeps the last thing said) |
| Screen switch, private mode, what leaves this PC | Ported (`ScreenEye`, `ScreenEyeControl`, `NetworkDoor`, `NetworkGate`, `PrivateModeControl`); a test reads the source so that nothing goes around them |
| Send to my phone | Ported (`Core/Sync`, `Services/Sync`; format in `docs/SYNC-FORMAT.md`) |
| Sealed conversations and friends' files | Ported (`SealedFiles`, `ConversationKeyFile`, `AccountProtection`) |
| The PDF open in front, iPhone import | No equivalent: drop the file on the Ask page, or scan with the phone app |

**Meaning search.** The Mac adds Apple's on-device sentence embeddings (`NLEmbedding`) to word
search. Windows has no built-in equivalent. `StudyLibrary.Search` already falls back to words
alone when a passage has no vector (as the Mac does when the model is unavailable), and the
`IMeaningEncoder` interface is where an ONNX Runtime sentence model can be plugged in later. That
needs a model file whose licence has been checked, so it was not added blind.

## 8. What has and has not been verified

Written on a Mac. `scripts/test.sh` builds Core, Services, the Windows platform layer and the
tests there (the platform layer compiles against the Windows SDK with `EnableWindowsTargeting`) and
runs the unit tests (about 1,270 test methods, most of them new and not yet compiled). Friends are tested with two real stores over loopback:
real sockets and real encryption, but no broadcast discovery. Online friends are tested against a
fake server; the chat encryption was also checked both ways against the Mac app (a box sealed on
one side opened on the other).

Those numbers are from November. The code added in December 2026 (highlighting, the study pages, the
network door, sync, sealed files, answers without the AI) was written where no .NET SDK was
installed: it was read against the types it uses, not compiled, and its tests have not run.
`../windows-to-test.md` starts with exactly that.

Nothing in `Thambi.Platform.Windows` or `Thambi.App` has run yet, and the WinUI project has not
been compiled (its XAML compiler only runs on Windows; the XAML files are checked to be well
formed). That includes the computer-control device, dictation typing, captions on screen, the
three new pages, discovery on a real network, screenshot painting, the drawing surface and the
online friends panel. `WINDOWS-CHECKLIST.md` lists what to check on a
real PC, in order.
