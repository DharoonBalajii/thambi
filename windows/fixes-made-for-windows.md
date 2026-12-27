# Windows fixes and release checks

Tested from main at `9cd7413` on Windows 11 x64 (build 26300), .NET SDK 10.0.404.
The x64 development build runs. Release sign-off still requires the device, account,
privacy and installation checks below.

## Changes

| Problem observed | Fix and regression check |
| --- | --- |
| WinUI stopped at WMC0055 on the Practice icon. | Use the supported RepeatAll symbol. Open Practice from the navigation pane. |
| The compiler flagged the navigation switch and a timer referenced before initialization. | Switch directly on the item tag and initialize the timer before subscribing to Closing. The app inherits warnings as errors again. |
| Switching from Notes to Library and back discarded typed text. | Keep the active draft in the window. Verified with two lines and Unicode characters. Drafts last for the session, until replaced by generated notes or the app exits. Save to Library for persistence. Note titles now handle CR, LF and CRLF. |
| Windows reset the Friends loopback connection after the invalid handshake. | Accept EOF or ConnectionReset. Keep the five-second deadline, fail on excessive data and verify no incoming request. No change to the production protocol. |
| A successful build could mask a failed test command. | Check each native exit code, restore the caller's directory and run the script in Windows CI. Removed the workflow's allowed failure. |
| The real speech test returned early on Windows. | Include the x64 native engine in Windows tests and allow the optional model test to run. Missing model folders fail when a test root is specified. |
| The original MSIX command required a separate .NET Desktop Runtime. | The documented x64 publish command bundles .NET. The manifest still requires Microsoft.WindowsAppRuntime.1.8. |

## Local evidence

- The first Debug run had 356 Core passes and 133 Services passes with one socket failure.
- Final Debug and Release runs each passed 356 Core and 134 Services tests (490 total, zero failures and zero reported skips). Both used the real model and rendering options. The PowerShell script also stopped on a simulated native build failure and restored the caller's directory.
- **Speech accuracy needs review.** Pocket TTS generated “Photosynthesis turns sunlight into chemical energy.” Moonshine recognized “sunlight” and “chemical energy” in both runs, meeting the existing assertions. Both transcriptions missed “photosynthesis”. Test subject vocabulary with real speakers before advertising offline recognition accuracy.
- The first PR run exposed a missing Linux Skia native library in the portable Windows suite and a key-shaped Swift test fixture. Added the Linux test dependency and generated synthetic input for the existing rejection check. The repository key scan is unchanged.
- Built x64 Debug packaged and unpackaged. Cross-built ARM64 Release unpackaged with zero warnings or errors. ARM64 hardware was unavailable.
- Opened Settings signed out, Ask, Library, Notes, Practice, Exam plan and Friends. Switched between Online and Same Wi-Fi. Closing hid the window. A second launch exited with code 0 and reopened the original window. Confirmed the voice model loaded on restart.
- Rendered and reviewed a contact sheet of 58 PNGs covering captions, overlays, marks and diagrams. These are off-screen renders.
- Published unsigned x64 Release MSIX. Inspected the manifest and archive for the executable, .NET runtime, Skia, ONNX, reference WAV, icon and license notices. No symbols package was produced because mspdbcmf.exe was unavailable.

## Reproduce from the windows directory

```powershell
./scripts/test.ps1
dotnet test Thambi.Portable.slnf -c Release
dotnet build src/Thambi.App -c Release -p:Platform=ARM64 -p:ThambiUnpackaged=true
dotnet publish src/Thambi.App -c Release -p:Platform=x64 -r win-x64 --self-contained true -p:GenerateAppxPackageOnBuild=true -p:AppxPackageSigningEnabled=false
dotnet run --project src/Thambi.App -p:Platform=x64 -p:ThambiUnpackaged=true
```

For rendering, set `THAMBI_RENDER_DIR` to a writable output directory before testing.
For local speech on x64, set `THAMBI_TEST_MODELS` to a writable test folder containing
both unpacked model directories named in LocalModels.cs. The test writes round-trip.wav
and round-trip.txt there. A default run without the variable omits model inference.

## Before launch

Use the [device checklist](WINDOWS-CHECKLIST.md) to track the remaining work.

1. Replace the development publisher with the release identity, sign the MSIX and verify install, upgrade, launch and uninstall on clean Windows 10 and 11 machines. Verify dependency installation, microphone permissions and ARM64 fallback on hardware.
2. Use a disposable Cloud account to verify sign-in, token storage and revocation, live answers, citations, streaming speech, billing limits and crash-report redaction. No production requests or credential changes were used for these checks.
3. Verify actual capture exclusions and password fields on mixed-DPI monitors, HDR and private windows. Exercise shortcuts, AltGr, dictation, drawing and control cancellation with a real keyboard and microphone. Run the hour-long hook check.
4. Test end-to-end imports, OCR, study workflows, live two-device Friends sessions and erase/restart using disposable data. Automated service tests use fixtures, loopback and fakes for these paths.
