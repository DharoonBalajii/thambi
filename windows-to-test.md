# Windows: how to test it

This is your list for the Windows PC. The features below were written on a Mac that cannot build Windows apps, so **nothing here has been compiled or run yet**. Expect a few build errors first; section 3 says how to deal with them.

What was checked on the Mac: the rules that Windows shares with the Mac app pass their tests in the Mac version, and every Windows file was read against the types it uses. That finds many mistakes, not all.

## 1. Once, before you start

- Windows 11, or Windows 10 version 2004 or later.
- Git and the .NET 10 SDK. Check with:

```powershell
dotnet --list-sdks
```

A line starting with `10.0` must be there. If not, install it:

```powershell
winget install Microsoft.DotNet.SDK.10
```

- Visual Studio is not needed.

## 2. Get the code

The first time:

```powershell
git clone https://github.com/DharoonBalajii/thambi.git
```

```powershell
cd thambi
```

```powershell
git switch left-to-build
```

Later, to get new changes:

```powershell
git pull
```

## 3. Build it and run the tests

```powershell
cd windows
```

```powershell
powershell -ExecutionPolicy Bypass -File scripts/test.ps1
```

This builds the parts without windows, runs their tests, then builds the app, and stops at the first of the three that fails. It asks nothing of the internet except NuGet packages the first time, and it costs nothing.

**If it stops with errors:** they come in the order the parts build on each other, so only the first few matter; the rest often follow from them. Easiest is to open Claude Code in the `thambi` folder on the PC and say:

> Follow windows-to-test.md, section 3. Build, fix what stops it with the smallest change that is clearly right, run the tests, and commit each fix.

**If a test fails:** that is a real finding. Note its name and the two values it prints.

**When everything is green,** keep the exact versions of the packages. The build wrote a `packages.lock.json` beside each project; commit and push those files. Later on the Mac, after a `git pull`, run this in the `thambi` folder and commit `docs/DEPENDENCIES.md`, which then lists every package with its checksum:

```bash
python3 scripts/list-dependencies.py
```

## 4. Start the app

```powershell
dotnet run --project src/Thambi.App -p:Platform=x64 -p:ThambiUnpackaged=true
```

On a PC with an Arm processor use `-p:Platform=ARM64`. The window opens and the mascot appears near the clock. Thambi keeps its data in `%LOCALAPPDATA%\Thambi`; the log there is `thambi.log`. **Copy that folder somewhere safe first if you have used Thambi on this PC before:** conversations are locked with a key now, and an older version can't read them any more.

Every question you ask is answered by your live server and costs a little. The whole list needs about 45 questions, of the 50 you have in a day, so spread it over two days. Steps marked **(asks)** use one or more.

Flashcards, plans, scans and "Delete my account" need the **new version of the server** (its README says how, under "Deploying this version"). Steps marked **(new server)** need it.

## 5. The checks

Each line says what to do, then **what should happen**. Tick what works. For anything else, write one line under it: what you did, what you saw, and the last lines of `thambi.log`.

The first group matters most: if one of those fails, fix it before going on.

### A. Privacy and the first start
- [ ] Before agreeing, open Windows' Resource Monitor, Network, and look for Thambi.exe. **No connections at all until you press "Agree and continue".**
- [ ] On that first page: read the policy and go back; press Enter without choosing anything; hold Ctrl + Alt. **The text opens inside Thambi, Enter never agrees, and nothing listens.**
- [ ] The welcome: sign in, check the microphone, ask something **(asks)**, and at the end "Try the sample subject". Quit from the tray in the middle and start again. **You are on the same step.** The microphone sign of Windows goes away after the check.
- [ ] Right-click the icon near the clock, "Turn off until I turn it on". **His eyes close there and beside the pointer.** Ask "what is this" **(asks)**: he says once that he can't see your screen, and answers from your words. Quit and start again: **still off.**
- [ ] "Turn off for 1 hour". **The menu says until when.**
- [ ] Settings, Privacy, private mode on. **Every outside connection is off.** Restart, turn it off. **The switches are as before.**
- [ ] Open "What leaves this PC" after a question. **It says "Last used just now" at the right line.**
- [ ] Copy a note, then press Windows + V. **The note is not in that list.**
- [ ] Ask something, quit, start again **(asks)**. **The conversation is there**, and its file in `%LOCALAPPDATA%\Thambi\Conversations` begins with `THAMBI1` and can't be read in Notepad.

### B. Asking
- [ ] Hold Ctrl + Alt, ask about a page, let go **(asks)**. **The voice starts soon and the caption follows it.** Escape stops it.
- [ ] On the Ask page ask something, then "give an example" **(asks)**. **The second answer is about the first question.** Open Library while it writes and come back: it goes on. Scroll up: the page stays where you are.
- [ ] Choose a subject, Tamil or Hindi, and a number of marks **(asks)**. **The answer follows all three**, and the choices are still there after leaving the page.
- [ ] Ask for a long answer with a fraction, a root and Greek letters **(asks)**. **Formulas are drawn, also in dark.** No raw `$` or backslashes.
- [ ] Drop a PDF on the page and ask about it **(asks)**. **It is not added to the library.** A scanned PDF gives a sentence that says why not.
- [ ] Click a source under an answer. **The right page opens, sharp, with the passage marked.** Previous, Next, Larger and Fit width work.
- [ ] Internet off, ask. **A plain sentence, and your question is still in the box.**
- [ ] "Earlier": delete a conversation, then Undo.
- [ ] Ctrl + K on several pages: a note's name, then a word from inside a PDF. **Typing stays quick, and Escape brings the keyboard back to where it was.**
- [ ] With two monitors **(asks, up to 2)**: ask about something on the one **without** the pointer. **Thambi looks at the other one too, and the arrow lands on the right monitor.** That second look counts as a second question.
- [ ] Ask for something long, then say "go on" **(asks 2)**. **He continues where he stopped, not from the beginning.** In Ask, an answer that ran out of room has a "Go on" button that does the same.
- [ ] Listen to how he begins. **The first sentence comes while the rest is still being written.** Write down if the pause after it feels wrong.
- [ ] While he says that first sentence: press Escape; another time ask something new; another time switch Wi-Fi off. **He stops at once, or finishes what he began and shows why it broke off.**
- [ ] Switch Wi-Fi off, hold the talk keys and ask. **After a few seconds your words are understood on this PC, and Thambi says plainly that he can't answer without internet.** Wi-Fi on, ask again: the old message is gone.
- [ ] Let go of the talk keys and switch "Thambi can see my screen" off straight away. **The answer comes without a picture.**

### C. Answers that cost nothing
- [ ] Say "what is 12 times 8". **"12 times 8 is 96", and today's count of questions is the same.**
- [ ] After a spoken answer say "slower", then "repeat the last part". **The next normal answer has its usual speed again.**
- [ ] Say "open my notes" with the window closed, and "start a focus timer".
- [ ] Ask the same question of three words or more in a second new conversation **(asks once)**. **The old answer comes back with "Free" and "Ask again".**

### D. Marks on the screen
- [ ] Settings, Highlighting. **A small slide shows five marks being drawn, each blinks softly twice.** Changing colour, style, line and blink shows at once and is kept after a restart.
- [ ] With a page of text in front **(asks, about 5)**: "highlight the most important line", "number the three steps", "put a box around the title", "draw an arrow from this to that". **Each mark is drawn while he talks about it, in the right place.** Try it at 100 % and 150 % scale, and on a second monitor if you have one.
- [ ] "Until I clear them": ask, then bring another program to the front. **The marks turn faint and a button says "Marks are from the last page. Clear".** Clear them once with the button, once with Escape and once with Ctrl + Alt + X.
- [ ] Hold Ctrl + Alt and draw a rough circle. **It becomes a clean one.** With Shift: a straight line. Escape takes the last one back, and the program in front does not react to it.
- [ ] Marks on the screen, icon near the clock, "Save as picture". **"Marked screen" is in the library.**
- [ ] Windows Settings, Accessibility, Visual effects, Animation effects off. **Marks are there at once and never blink.**

### E. Library and notes
- [ ] Add two PDFs, then a folder that also holds a song and a damaged file. Go to Today while it works. **It goes on, and at the end names what it could not read.** Stop keeps what was added.
- [ ] The ... menu of a scanned file: "Read pages with AI" **(asks, uses pictures)**. **It says how many pages first, and nothing is sent after Cancel.**
- [ ] New note: type, go to another page at once; type more, close the window with X at once; type more, "Quit Thambi" from the tray. **No word is ever missing.**
- [ ] Change the open note's file in Notepad within two seconds of typing. **Both texts are kept, yours as "your version".**
- [ ] Bold, Heading, List, Table, Ctrl + Z; copy into Word. **Word shows headings and tables, not `#` and `*`.**
- [ ] The notes box: keep on top, move it, close and open it. **Same place and size, always on a screen, and missing in a screenshot.**
- [ ] A note with a heading, a table, a formula and Tamil words: "Save as PDF". **It looks the same in the PDF.** (Copying Tamil or Hindi *out of* the PDF gives some wrong letters. That is known.)

### F. Practice
- [ ] Start review: Space, then 1 to 4. **Space only shows the answer, each number rates once, and "left" counts down.** Hold a key: it does not run through the cards.
- [ ] Start quiz **(asks)**: answer one with "Check my answer" **(asks)**, one with "Show the answer". Go to another page and back. **Nothing is lost, and missed questions are in the mistake notebook.**
- [ ] "Explain it back", "Speak instead" **(asks)**. **Your spoken words are added below the typed ones, and the microphone sign goes away when you leave the page.**
- [ ] "Export cards" for Anki and as a spreadsheet, and open both files.
- [ ] Library, a subject, "Draw a concept map" **(asks)**. **It builds up part by part.** Open it again: at once and free.
- [ ] A file's menu, "Listen to a revision" **(asks)**. **Pause, back and next part work, and the part being read is marked.**

### G. Today, focus and reminder
- [ ] Today without any files. **Three steps, one amber button at a time.**
- [ ] The shortest focus time, close the window and wait. **Windows shows a notification, and the minutes are counted once.**
- [ ] Settings, Reminders: two minutes from now, with a card due; close the window. **One notification, with numbers and no subject.** A click opens Today.
- [ ] Usage: **the bars and the list show the same numbers.**
- [ ] Settings, Sound: choose a USB microphone, hold the keys, and unplug it while you speak. **The question goes on with another microphone.**
- [ ] "Interrupt by talking" with headphones **(asks)**: talk into a long answer. **The voice stops within half a second**, but not from a cough, and never by itself.

### H. Skills, routines, longer jobs
- [ ] "Use" on a skill. **It puts the skill in the question box and sends nothing.** Make one, export it, remove it, import it.
- [ ] A routine: "Every day at 7 pm, summarise today's notes", then "Run now" **(asks)**.
- [ ] "Answer a question bank" with three questions **(asks 3)**. **The price and the limit are shown first.** Quit Thambi in the middle and start again: it does not go on by itself, and "Carry on" does the rest.

### I. Lectures (free)
- [ ] Five minutes of any English talk. **Words appear after about half a minute, Pause leaves a gap out, and it goes on while you use other pages.** Say "stop" while it records: the recording goes on.
- [ ] **An hour and a half**, the most important one here. **Memory in Task Manager stays about the same from minute 10 on**, the PC does not sleep, and the folder `Lecture` in the data folder is empty or gone afterwards.
- [ ] Close the lid while it records, then wake the PC. **It says that it stopped, and what was said until then is kept.**
- [ ] On an Arm PC. **It says that this kind of PC can't do it yet.**

### J. The phone **(new server)**
- [ ] Settings, Connect phone, turn on "Send to my phone". **A page explains it first; "Not now" leaves it off.**
- [ ] Change one note on the phone, and another on both sides at once. **The first arrives; of the second both texts are kept.**
- [ ] Delete a note on the PC. **It is in the Recycle Bin, and gone from the phone after the next sync.**
- [ ] "Delete synced data". **The phone is empty, everything on the PC stays.**
- [ ] With a test account only: "Delete my account" stays grey until you type `delete`. **Library, notes and cards are still on the PC.**

### K. Light, dark, keyboard, Narrator
Go once through Ask, Library, Notes, Practice, Today and Settings in each of these ways:
- [ ] Light, Dark and Auto. **The window changes at once, dialogs too.**
- [ ] Text size 200 % and a narrow window. **No button is cut off.**
- [ ] A contrast theme. **Borders, bars and the chosen search result can be seen.**
- [ ] With a second monitor and a scale of 150 %: open the window, a drawing and the notes box. **Each opens on the right monitor, at a sensible size, and is drawn at once.**
- [ ] Only the keyboard. **You always see where you are.**
- [ ] Narrator. **Every button says its name, and an answer is read when it is ready.**

### L. Speed and memory
- [ ] In the `thambi` folder, with Thambi running, start this and do what it says. It prints a table; put the table into `LEFT-TO-BUILD.md` beside item 73.

```powershell
powershell -ExecutionPolicy Bypass -File windows/scripts/measure-memory.ps1
```

- [ ] Leave Thambi alone for more than ten minutes, then ask. **The voice and hearing load again in about a second.**
- [ ] Close the window for more than 30 seconds on a page with half-typed text and open it. **The text is still there.**
- [ ] Task Manager with Thambi resting and the mouse still. **About 0 % processor.**

### M. Windows 10, if you can borrow one
- [ ] Run this. **The answer must name `bz2lib`.** If it does not, the voice can't be unpacked on that PC: write down the Windows version.

```powershell
tar --version
```

- [ ] First start: **the voice and the speech files are downloaded and work.**

The older features (computer control, friends, dictation and more) have their own list in [windows/WINDOWS-CHECKLIST.md](windows/WINDOWS-CHECKLIST.md). It is worth one pass before the first release.

## 6. If something is wrong

Fix it on the PC with Claude Code, in the `thambi` folder. Say what you did and what you saw:

> In windows-to-test.md these checks failed: … Find the cause, fix it with a test, run windows/scripts/test.ps1, and commit.

`AGENTS.md` has the rules of the project, and Claude Code reads it by itself. The one that matters most: a rule that the Mac app has too must be changed on both sides, with a test on both.

## 7. Before you give it to anyone

Build the release version and let the checker look through it for test code, test addresses and keys:

```powershell
dotnet build windows/src/Thambi.App/Thambi.App.csproj -c Release -p:Platform=x64
```

```powershell
powershell -ExecutionPolicy Bypass -File windows/scripts/check-release.ps1
```

Then make the version you would hand out, and start it once:

```powershell
dotnet publish windows/src/Thambi.App -c Release -r win-x64 -p:Platform=x64 -p:ThambiUnpackaged=true -o windows/src/Thambi.App/bin/publish
```

```powershell
./windows/src/Thambi.App/bin/publish/Thambi.exe
```

It is made to start faster (ReadyToRun), and nobody has tried that with this kind of window yet. If it does not start, take the property `PublishReadyToRun` out of `Thambi.App.csproj` and build it again.
