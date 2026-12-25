# Windows checklist

Start with [windows-to-test.md](../windows-to-test.md): building, the tests and everything new. This
longer list is for the older features.

Everything here was written on a Mac. **No Windows code has run and the WinUI project has not been
compiled**; what was added in December 2026 has not been compiled at all. Work through this list on a real PC, in order; each step depends on the ones above it.
Use a test Thambi Cloud token with a small daily allowance while doing it.

## 1. Build

- [ ] `./scripts/test.ps1` passes (portable build, all tests, then the WinUI build).
- [ ] `dotnet build src/Thambi.App -p:Platform=x64` has no errors. Expect small fixes in XAML or
      code-behind: this is the first time the XAML compiler sees it. Most likely spots: the
      `SelectorBar` on the Friends page (Windows App SDK 1.5 or later) and the code-built
      `Pages/OnlineFriendsPanel.cs` used from XAML as `local:OnlineFriendsPanel`.
- [ ] Once it is clean, set `TreatWarningsAsErrors` back to true in `src/Thambi.App/Thambi.App.csproj`.
- [ ] `dotnet run --project src/Thambi.App -p:Platform=x64 -p:ThambiUnpackaged=true` opens the
      window and puts the mascot in the notification area. A second launch only brings the
      window forward.

## 2. Thambi Cloud and keys

- [ ] Settings has no server address field and no model list.
- [ ] Sign in opens the browser at the Thambi server's sign-in page; after Continue the tab says
      to go back to Thambi, Settings says "Signed in as <username>." with today's limits, and
      `Thambi/ThambiCloud` appears under Windows Credential Manager → Generic credentials. Sign out
      deletes it. Windows Firewall asks nothing.
- [ ] Pasting a token under "I have an access token" shows "saved"; Forget deletes it.
- [ ] A question is answered through the server; a wrong token says so in plain words and the
      token never appears in the log.
- [ ] If the server asks for an invite (only with `ACCOUNTS_NEED_INVITE=1` on the server), the
      invite and username fields appear; a used invite or a taken name shows the server's sentence.
- [ ] A `.env` with `THAMBI_CLOUD_TOKEN=` in the run folder is imported on launch and then deleted.
- [ ] `%LOCALAPPDATA%\Thambi\thambi.log` contains no key, transcript or answer text.
- [ ] Settings, Privacy has "Send crash reports", on. With `sentry.env` filled in by the owner, a
      test crash shows in Sentry with type and stack only (no message, user, PC name, breadcrumbs);
      with the switch off nothing arrives.

## 3. Push-to-talk (priority 1)

- [ ] Holding Ctrl + Alt shows the listening bars at once; letting go asks.
- [ ] In Notepad, File Explorer and a browser, releasing the keys does **not** open the menu bar
      (the injected 0xE8 key). If it does, try injecting on press instead of on release.
- [ ] Ctrl + Alt + Del, then cancel: nothing is asked, and the next hold works (stuck-key resync).
- [ ] On a keyboard layout with AltGr (German, French, InScript), typing AltGr letters never starts
      listening. Ctrl + Right Alt held on purpose does.
- [ ] Ctrl + Alt + T opens the Ask box with the cursor in it.
- [ ] Escape during an answer stops the voice and the buddy goes back to the pointer.
- [ ] Escape with no answer running clears Thambi's marks. Ctrl + Alt + X does too, also during an answer,
      which goes on.
- [ ] Over Task Manager (elevated) the shortcut does nothing. That is expected (UIPI).
- [ ] The hook survives an hour of normal use (Windows drops slow hooks silently). If it
      disappears, check `LowLevelHooksTimeout` and anything slow in `HookCallback`.
- [ ] Microphone: with "Let desktop apps access your microphone" off, the log says why and nothing
      crashes. With a USB headset plugged in mid-session, the next hold uses it.
- [ ] AssemblyAI through Thambi Cloud: with only an invite-code sign-up (no AssemblyAI key on the
      PC), transcripts arrive and the dictionary keyterms help.
- [ ] First launch: the log says the voice (98 MB) and speech recognition (111 MB) models are
      fetched once, and `%LOCALAPPDATA%\Thambi\Models` holds both folders afterwards. `tar.exe`
      is in System32 (Windows 10 1803+).
- [ ] "Hear questions on this PC" on: a question is understood by Moonshine with Online speech
      recognition off in Windows. Dictation works the same way.
- [ ] An ARM64 PC: no models are fetched, and the Windows voice and recogniser are used.

## 4. Screen reading (priority 2)

- [ ] One monitor at 100 %: the screenshot is 1152 px wide and the model describes the screen.
- [ ] Two monitors at different scales (for example 100 % laptop + 150 % 4K): "what is this" sends
      the cursor's monitor, and the front window's when that is another one. "Compare both screens"
      sends both, cursor monitor first, labelled "screen 1 of 2 — cursor is on this screen".
- [ ] Two monitors, pointer and front window on the first, a question about the second: the AI asks
      for the other one, and the arrow lands on the second monitor.
- [ ] Switch "Thambi can see my screen" off right after letting go of the keys: the answer comes
      without a picture.
- [ ] The overlay and the study window are **not** in the screenshot (WDA_EXCLUDEFROMCAPTURE).
- [ ] Windows 11 yellow capture border: unpackaged it flashes briefly; packaged with
      `graphicsCaptureWithoutBorder` it should not appear. The name is right and it is a general
      capability; whether the Store accepts it shows only when you submit. Drop it from
      `Package.appxmanifest` if not.
- [ ] Force the BitBlt fallback (set `_graphicsCaptureFailed = true`) and check it works too,
      including monitors left of or above the primary (negative coordinates).

## 4b. Screenshot privacy

- [ ] With KeePassXC or Bitwarden open beside a browser, the screenshot (look at it with a
      breakpoint after `ScreenPrivacy.Paint` in `WindowsScreenCapturer`, or ask "what is on the
      right of my screen?") shows that window painted over and the label says "1 private window was
      left out". Check the password managers' real `.exe` names against `ScreenPrivacy.AlwaysLeftOut`.
- [ ] A password manager behind a maximised browser does **not** blank the browser.
- [ ] Chrome Incognito, Edge InPrivate and Firefox private windows are painted over; normal
      windows are not. Turning "Leave out private windows" off sends them.
- [ ] Adding a program to "Never capture" (from the list of open programs, or by typing its
      name) leaves it out from the next question.
- [ ] While the cursor is in a password field (a browser sign-in page, the Windows credential
      prompt), the whole program in front is painted over. If UI Automation is slow, it is
      painted over anyway (logged); check that this is rare in VS Code, Chrome and Word.
- [ ] Multi-monitor at mixed scales: the painted area matches the window on every monitor.

## 4c. Draw while talking

- [ ] Holding Ctrl + Alt and dragging draws an amber line; the app underneath is not clicked,
      does not get focus and opens no menu (right-click included).
- [ ] "What is this?" with a circle around a word answers about that word; the screenshot
      sent has the amber circle in it, on the right monitor and at the right place at 150 %.
- [ ] The marks stay while Thambi answers and go about 5 seconds after; with nothing heard, they
      go within two minutes. Holding the keys again starts fresh.
- [ ] With Shift held the line is straight, and exactly level or upright when it nearly is. With
      "Shift + Ctrl" as the talk keys, drawing is freehand.
- [ ] A rough circle or box becomes a clean one when the mouse button comes up.
- [ ] Two strokes show the numbers 1 and 2, on two monitors too. Escape takes the last one back,
      and the question is still asked; the program in front does not see the Escape.
- [ ] Turning "Draw while talking" off in Settings: dragging while holding the keys selects text
      as usual.

## 5. Overlay and pointing (priority 3)

- [ ] The buddy rides next to the pointer on every monitor, at the right size per monitor, and
      clicks pass straight through it.
- [ ] "Where is the Save button?" — the buddy flies there, the arrow points at the button and the
      label is readable; on a 150 % monitor the arrow is not offset.
- [ ] With Settings → Accessibility → Visual effects → Animation effects off, the buddy jumps
      instead of flying.
- [ ] Idle CPU with the buddy resting stays near 0 % (the Mac regressed to 5–7 % once). With the mouse
      still, the overlay's thread wakes about once a second, also while marks are kept on the screen.
- [ ] The buddy starts to follow the mouse at once after a rest, and also after a touch or a pen.
- [ ] Full-screen video and games: the overlay stays above and does not steal focus.

## 5b. Highlighting

- [ ] Ask for each kind: highlight, underline, box, circle, arrow, bracket, number, tick, cross and
      spotlight ("mark the steps with numbers", "show me only the first paragraph"). Each is drawn
      while Thambi talks about it, on the right place at 100 %, 150 % and on a second monitor.
- [ ] The buddy flies to the first mark, draws it with his head and waits beside it, then flies home.
- [ ] A highlight or an underline fits the line of text it is on (Windows' text recognition).
- [ ] Marks go 7 seconds after the voice stops. With "Until my next question" and "Until I clear
      them" they stay, and a small button near the newest mark clears them. A click on it does not
      take the keyboard from the program in front.
- [ ] Marks go when another program comes to the front, when the window is moved, and when a page of a
      full-screen PowerPoint show is turned with an arrow, Space or Page Down. Clicking Thambi's
      icon next to the clock, or his own window, leaves them.
- [ ] With "Until I clear them" they turn faint instead, the button says so, and they are clear again when
      their own page is back in front.
- [ ] A spotlight darkens only its own monitor, smoothly, and lets clicks through.
- [ ] The icon's menu has "Clear marks" and "Save as picture" only while there are marks. The picture
      is in the library under Notes, has the marks on it, and nothing captures the screen for it.
- [ ] "Thambi can see my screen" off: marks and strokes go at once, and "Save as picture" is gone.
- [ ] Settings, Highlighting: every choice shows on the small slide at once, and on marks that are on
      the screen. The slide stops moving after the last mark (no CPU use).
- [ ] Animation effects off: marks appear without being drawn, and never blink.
- [ ] A contrast theme: lines are thicker, on a solid edge.
- [ ] Ask again about kept marks ("what is number 2?"): the answer knows them.

## 6. Answers from your notes (priority 4)

- [ ] Add a .pptx with speaker notes, a text PDF, a scanned PDF and a .docx. The scanned pages say
      "read from pictures". Slide 10 comes after slide 9.
- [ ] "Ask my notes" cites the right page; Restricted mode refuses to go beyond the materials.
- [ ] A library folder copied from the Mac (`~/Library/Application Support/Thambi/Library`) loads
      as is.
- [ ] Keeping a subject in memory makes the second question within the hour cheaper (cached
      tokens in the Ask page's cost line).

## 7. Voice

- [ ] Before the voice model is here, the Windows voice speaks and pointing is timed to its sentences.
- [ ] Once it is here, Thambi's own voice speaks (clear and loud enough), about a second per
      sentence or less, and pointing still lands on time.
- [ ] The installed app carries `sherpa-onnx-c-api.dll` and `onnxruntime.dll` and loads them.
- [ ] The speed slider changes the speed; the voice never shows up as a media session.

## 8. Packaging

- [ ] The MSIX installs (with a test certificate), asks for the microphone once, and works
      without the .NET SDK installed.
- [ ] Decide whether Thambi should start with Windows (not done yet: a startup task in the
      manifest for the package, a Run key for unpackaged).

## 9. Drawings and 3D

- [ ] "Draw the steps of mitosis" opens the drawing window; parts appear as the voice reaches them.
- [ ] "Show me a 3D heart" draws the model and it can be turned with the mouse.
- [ ] The six newer models: the pendulum swings, the wave travels right while the beads only go
      up and down, the small gear turns twice as fast the other way, the lungs breathe, and the
      bar magnet and the flower turn slowly.

## 9b. Erase everything

- [ ] Settings, Privacy, Erase everything: after confirming, the online friends profile is
      gone from the server, Credential Manager has no `Thambi/...` entries, `%LOCALAPPDATA%\Thambi`
      is gone and Thambi has closed.
- [ ] Offline, it asks before erasing and keeps the server profile if you cancel.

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

### Online

- [ ] On Windows 10 the chat uses the built-in ChaCha20-Poly1305 fallback (Windows 10 has no
      system ChaCha20-Poly1305; Windows 11 does). Messages between a Windows 10 PC, a Windows 11
      PC and a Mac all open on every side.
- [ ] Turning Online on with a name shows a friend code; Copy puts it on the clipboard.
- [ ] Adding a Mac friend's code, accepting on the Mac, and messages both ways work; the safety
      codes match on both screens; "They match" is remembered.
- [ ] Reinstalling on one side shows "safety code changed" on the other.
- [ ] Through the built-in server address (`api.dhelix.site`, through Cloudflare), online status
      and messages arrive over the live stream within a second or two.
- [ ] A message sent offline shows "not sent" with Try again; a 2,000-character limit is shown
      as you near it.
- [ ] Typing in the message box is not interrupted when a friend comes online or a message arrives.
- [ ] Leave and delete removes the profile on the server; offline, it says so and keeps everything.

### Same Wi-Fi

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
- Reading the PDF open in another program, iPhone import, and same-Wi-Fi friends between a Mac and a PC (online friends already work between them; ARCHITECTURE.md §7).
- Meaning search: an ONNX sentence model behind `IMeaningEncoder`, once a model with a suitable
  licence is chosen.
