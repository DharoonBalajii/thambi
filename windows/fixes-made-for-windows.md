# Windows fixes and release checks

Tested from main at `9cd7413` on Windows 11 x64 (build 26300), .NET SDK 10.0.404.
The x64 development build runs. Release sign-off still requires the device, account,
privacy and installation checks below.

## Study tools and performance

### Smoother English speech

- Settings offers a Calm preset, installed English voices, Windows default and Pocket for screen answers. Preview a voice before asking a question. Calm prefers Hazel and falls back when she is unavailable.
- English Windows speech now trims excess silence at clip edges, keeps internal pauses and buffers up to two upcoming clips on a single WASAPI output. Captions and pointing actions fire when the audio reader reaches their clip. The playback speed setting also applies in Lite.
- Six sample sentences on this PC gave mean adjacent quiet intervals of 897 ms before trimming and 305 ms after trimming with Calm Hazel. Susan measured 911 ms and 346 ms. This compares raw and processed Windows audio at a 0.4% amplitude threshold. It excludes network time, device latency and the old app's additional gap. It does not measure Pocket or Kokoro.
- A WASAPI smoke test played three sentences with three caption callbacks and three cues. Cancellation during the first sentence prevented both later callbacks. The test did not measure visual timing with a camera.
- Two push-to-talk attempts hit a cloud recognition error before falling back. After a failed connection Thambi uses its fallback recognizer for two minutes before retrying. Cancelling a question does not trigger this delay.

### Voice preview

The new x64 Voice page combines Silero, streaming Zipformer, Moonshine final recognition and local playback. Windows speech is the default after measuring Kokoro on this machine. Voice includes an offline mic check and a text-only Cloud session. Release checks passed 374 Core, 162 Services and 3 Windows integration tests. See the [benchmark](tools/VoiceBench/README.md) for 30 synthetic utterances, the model comparisons and live hardware checks still needed.

### Browser shortcut

Previously Ctrl + Enter worked only in the Ask text box, so the browser received the keystroke. The Windows hook now handles a physical Ctrl + Enter press in six supported browsers, consumes repeats and release, and leaves injected keys and other apps alone. In Settings under Shortcut, choose **Answer the visible question** after signing in. The default opens setup. Choosing **Leave it to the browser** disables interception.

The browser request uses one masked image from the display with the largest browser overlap. It excludes the area outside the window bounds and applies existing privacy masks. Other content overlapping the window can appear. Avoid sensitive pages. Browser title markers are best-effort. The response appears as text in Ask without sending library sources or prior conversation.

Release tests passed across Core (371), Services (162) and Windows integration (3). The 13 new tests cover routing, repeats, cancellation, unavailable capture and a simulated model response. The live health endpoint returned 200 and the message endpoint rejected a request without credentials with 401. A signed-in live answer and physical keyboard checks across browsers still require verification.

### Board and offline tools

- Board supports pen and text, straight and curved arrows, dashed lines, comparisons, boxes, circles, brackets, highlights and underlines. Drag previews reuse the committed image. A pixel comparison checks that a curved arrow over an existing comparison matches a full redraw and leaves the original untouched.
- Undo also restores a cleared board. Scrub or pause and resume replay. Drawing at an earlier step replaces later steps. Export a 1920 × 1080 PNG before exiting. The editable history lasts for the session.
- Create a mind map, a two-column comparison or a bar chart. The native smoke test covered pen strokes, a curved arrow, undo and redo, a mind map, step playback and navigation.
- Ask can search saved material offline. Library pages through extracted text. Practice supports local cards, missed topics and teach-back prompts. Keyword matching can miss synonyms and cannot judge reasoning.
- Notes can append a timestamped transcript of a selected recording with consent. Windows Media Foundation decodes the file locally in short chunks. The model-enabled test produced timestamped text from the reference WAV. Accuracy on long lectures, MP3 and M4A still needs validation.
- Settings offers explanation depth, English, Tamil, Hindi and mixed-language prompts. Speech depends on installed voices. Check model readiness and retry downloads there.
- Screen marks support numbered steps and optional Windows UI Automation snapping to small controls. Low-power mode reduces work. Regression tests exercise all nine marks at four scales, denied microphone access and late replies from a superseded question.

## Original launch fixes

| Problem observed | Fix and regression check |
| --- | --- |
| WinUI stopped at WMC0055 on the Practice icon. | Use the supported RepeatAll symbol. Open Practice from the navigation pane. |
| The compiler flagged the navigation switch and a timer referenced before initialization. | Switch directly on the item tag and initialize the timer before subscribing to Closing. The app inherits warnings as errors again. |
| Switching from Notes to Library and back discarded typed text. | Keep the active draft in the window. Verified with two lines and Unicode characters. Drafts last for the session, until replaced by generated notes or the app exits. Save to Library for persistence. Note titles now handle CR, LF and CRLF. |
| Windows reset the Friends loopback connection after the invalid handshake. | Accept EOF or ConnectionReset. Keep the five-second deadline, fail on excessive data and verify no incoming request. No change to the production protocol. |
| A successful build could mask a failed test command. | Check each native exit code, restore the caller's directory and run the script in Windows CI. Removed the workflow's allowed failure. |
| The real speech test returned early on Windows. | Include the x64 native engine in Windows tests and allow the optional model test to run. Missing model folders fail when a test root is specified. |
| The original MSIX command required a separate .NET Desktop Runtime. | The documented x64 publish command bundles .NET. The manifest still requires Microsoft.WindowsAppRuntime.1.8. |

## Windows animation and rendering

| Interaction | Windows implementation |
| --- | --- |
| Moving between pages | WinUI entrance transitions, with transitions suppressed when Windows animations are off. |
| Following the cursor | Win32 moves the existing layered window when only its position changes. Changes to DPI, status or artwork trigger a redraw. |
| Flying to a target | Sample the current position before clearing it. Use a distance-dependent 180–520 ms flight with zero acceleration at each endpoint, then a 200 ms Skia arrow extension and label fade. Reduced motion goes straight to the final state. |
| Listening | Smooth microphone levels with a 35 ms attack and 120 ms release. Reduced motion keeps the bars still. |
| Marking a screen | Place labels above, below or beside each shape, minimizing overlaps and keeping text on screen. Truncate long labels at grapheme boundaries. |
| 3D illustration | The existing Skia scene renderer now targets up to 60 updates per second instead of 20. Skip busy ticks, discard superseded frames and write pixels without allocating a managed bitmap copy each frame. |

The Windows implementation uses WinUI, Win32 and Skia in place of SwiftUI, AppKit and SceneKit.
Verified navigation through Settings, Ask, Practice and Notes after enabling transitions.
Off-screen tests cover 24 arrow directions, interrupted flight geometry, five arrival frames,
reduced motion, edge labels, overlapping shapes, an unlabeled circle, a long label and an
underline at 100%, 125%, 150% and 200% scaling. Live multi-display timing and 3D frame rates
still require profiling on target hardware.

Local Release microbenchmark at 150% scaling, 40 warm-up frames and 500 timed frames per case.
The timer covered Skia rendering and bitmap disposal with pointer progress cycling over 16 steps.

| Scene | Median | 95th percentile |
| --- | ---: | ---: |
| Submit pointer in its own bounds | 0.247 ms | 0.420 ms |
| 640 × 360 logical pixels, same pointer plus labeled box, circle and underline | 1.792 ms | 2.639 ms |

These measurements exclude window presentation, capture, inference and input latency.

## Local evidence

- The latest Debug run passed 523 tests across Core (358), Services (162) and Windows integration (3). The Windows integration suite also passed all three Release cases with the local speech model enabled. These checks cover decoding and transcript format separately from the vocabulary checks below.

- The first Debug run had 356 Core passes and 133 Services passes with one socket failure.
- The initial fixes brought the suite to 501 passing tests. The PowerShell script also stopped on a simulated native build failure and restored the caller's directory.
- **Offline speech is inconsistent.** With models enabled, three of four round trips passed the keyword checks. One failed because “sunlight” became “some light”. All four missed “photosynthesis” at the start of “Photosynthesis turns sunlight into chemical energy.” The assertions remain unchanged. Test subject vocabulary with real speakers and isolate synthesis from recognition before launch.
- The first PR run exposed a missing Linux Skia native library in the portable Windows suite and a key-shaped Swift test fixture. Added the Linux test dependency and generated synthetic input for the existing rejection check. The repository key scan is unchanged.
- Built x64 Debug packaged and unpackaged. Cross-built ARM64 Release unpackaged with zero warnings or errors. ARM64 hardware was unavailable.
- Opened Settings signed out, Ask, Library, Notes, Practice, Exam plan and Friends. Switched between Online and Same Wi-Fi. Closing hid the window. A second launch exited with code 0 and reopened the original window. Confirmed the voice model loaded on restart.
- Rendered 67 PNGs and reviewed a contact sheet of the initial 58 images covering captions, overlays, marks and diagrams. These are off-screen renders.
- Published unsigned x64 Release MSIX. Inspected the manifest and archive for the executable, .NET runtime, Skia, ONNX, reference WAV, icon and license notices. No symbols package was produced because mspdbcmf.exe was unavailable.

## Reproduce from the windows directory

```powershell
./scripts/test.ps1
dotnet test Thambi.Portable.slnf -c Release
dotnet test tests/Thambi.Windows.Tests -c Release
dotnet build src/Thambi.App -c Release -p:Platform=ARM64 -p:ThambiUnpackaged=true
./scripts/package.ps1 -Unsigned -UpdateBase https://example.invalid/windows
dotnet run --project src/Thambi.App -p:Platform=x64 -p:ThambiUnpackaged=true
```

The inspection command generates a local MSIX, SHA-256 digest and App Installer manifest with a test URL. For distribution use `-Thumbprint` in place of `-Unsigned` with a trusted certificate matching the manifest publisher and an actual HTTPS update directory. The script does not upload files.

For rendering, set `THAMBI_RENDER_DIR` to a writable output directory before testing.
For local speech on x64, set `THAMBI_TEST_MODELS` to a writable test folder containing
both unpacked model directories named in LocalModels.cs. The test writes round-trip.wav
and round-trip.txt there. A default run without the variable omits model inference.

## Further product work

The following ideas still need implementation and measurement. Test moving targets and scroll tracking before adding a spotlight or magnifier. Measure frame pacing on high-refresh displays before selecting a GPU rendering path. Evaluate hands-free interruption, live lecture capture, action verification and cross-device study sync separately. The current tests do not establish sustained frame rates, battery life or long-session stability.

## Before launch

Use the [device checklist](WINDOWS-CHECKLIST.md) to track the remaining work.

1. Replace the development publisher with the release identity, sign the MSIX and verify install, upgrade, launch and uninstall on clean Windows 10 and 11 machines. Verify dependency installation, microphone permissions and ARM64 fallback on hardware.
2. Use a disposable Cloud account to verify sign-in, token storage and revocation, live answers, citations, streaming speech, billing limits and crash-report redaction. No production requests or credential changes were used for these checks.
3. Verify actual capture exclusions and password fields on mixed-DPI monitors, HDR and private windows. Exercise shortcuts, AltGr, dictation, drawing and control cancellation with a real keyboard and microphone. Run the hour-long hook check.
4. Test end-to-end imports, OCR, study workflows, live two-device Friends sessions and erase/restart using disposable data. Automated service tests use fixtures, loopback and fakes for these paths.
