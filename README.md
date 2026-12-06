

# Thambi 

*Thambi* (தம்பி) is Tamil for "little brother", the one who sits next to you during exam prep and actually explains the slide instead of just staring at it with you.

It lives in your Mac's menu bar and in its own study window, where it answers from your own notes and textbooks. In the menu bar you hold a key, ask a question out loud, and it:

- 👀 **looks at your screen** (only when you ask, never in the background)
- 🗣️ **answers out loud** in a voice that runs entirely on your Mac
- 👉 **points at stuff** with an arrow, right as it says "...and *this* box here is the security association"

Basically a TA who never sighs when you ask the same question twice.

## Launch video

[![Watch the Thambi launch video](docs/media/launch-video-poster.jpg)](https://github.com/DharoonBalajii/thambi/raw/main/docs/media/thambi-launch.mp4)

Hold Control + Option, and Thambi reads your slide, draws on it and explains it in 3D from your own notes. Click the picture to play the 60 second film.

---

## How it feels

1. Open your lecture slides at 1 a.m.
2. Hold **Control + Option**, say *"explain this slide simply"*.
3. Let go. Thambi reads the slide, starts talking within a couple of seconds, and the arrow hops from the title to the diagram to the takeaway box as it explains each one.

Ask *"show me the ESP box and the IKE box"* and it points at both, in order. And yes, it says "E S P", not "esp". Every abbreviation gets spelled out letter by letter, because "ike" is not a word and we all deserve better.

## Everyday controls

Click the menu bar icon and it's all in one small panel.

| Want to... | Do this |
|---|---|
| Ask without talking (library, class) | Press **Control + Option + T** and type |
| Shut it up | Press **Escape**, or the **Stop** button |
| Slow it down or speed it up | **Voice speed**, 0.5x to 1.5x. Pitch stays the same |
| Read along | Turn on **Captions**. The sentence being spoken shows at the bottom of the screen |
| Change the talk keys | **Talk shortcut** |
| Make spoken questions free | **Voice > Hear questions > On this Mac**. Speech is turned into text on your Mac instead of the cloud service |
| Get notes or a comparison table | Say *"write down..."*. A notes box opens when the voice finishes, with a Copy button. Tables paste straight into Sheets or Excel |
| Be walked through something | Say *"walk me through it step by step"*. Up to 15 steps, one arrow per step |
| Teach it your taste | Say *"remember, keep answers short"*. Say *"forget..."* to undo. **Memory > Edit** opens the file |
| Type in any app by voice | Hold **Option + Command** and speak. The words land where your cursor is. Speech becomes text on your Mac, nothing is uploaded |
| Get names spelled right | Thambi keeps a **Dictionary** of your course terms. **Voice > Dictionary > Edit** opens the file |
| Cut it off mid-sentence | Turn on **Interrupt by talking** and just start speaking (experimental) |
| Reply to an email | Say *"draft a reply to this"*. The draft opens in the notes box |
| Ask about a whole PDF | Open the PDF and say *"summarise this PDF"*. It reads the text of every page, not just what's on screen |
| Point at what you mean | Hold the talk keys and drag the mouse to circle or underline it, then ask *"what is this?"*. Nothing underneath is clicked (**Draw while talking**) |
| See it as a picture | Say *"draw..."*, *"plot..."* or *"show me ... in 3D"*. A drawing box opens: flow charts, trees, message sequences, graphs of functions, and 3D shapes you can turn with the mouse. **Copy** or **Save** it as an image |

## Your study library

Thambi is a full Mac app now: a study window with a Dock icon, plus the buddy in the menu bar. Open the window from the Dock, with **⌘0**, or from the panel's **Study window** button.

- **Library.** Add PDFs, Word files, PowerPoint slides, photos of your notes and text files, sorted by subject. Drop a folder and its name becomes the subject. Scanned pages and photos are read with the Mac's own text recognition. Originals are never moved or uploaded; Thambi keeps their text in `~/Library/Application Support/Thambi/Library`.
- **Ask.** Type a question and the answer comes from your materials, with numbered sources. Open a source to read the exact passage and jump to the file. Pick a subject to search only that one. Voice questions use your library too when it clearly has the answer.
- **Notes.** Your own Markdown notes, plus answers you save. Notes are searched like any other material.
- **Friends.** Two ways, chosen at the top of the Friends page. **Online**: add friends anywhere by their friend code, see who is online right now, and chat. Messages are text only and encrypted end to end on your Mac (X25519 and ChaCha20-Poly1305 with Apple CryptoKit), so the Thambi server passes them on but can't read them; compare the 12-digit safety code with a friend to be sure nobody is in the middle, and hide your online status if you like. **Same Wi-Fi**: no server at all, with study status, focus sessions together and sharing notes, flashcards and 3D models.
- **Keep a subject in memory.** Switch it on in the subject's Library page (or right-click the subject). Every question about that subject then carries the whole subject, up to about 15,000 tokens, in a block cached for an hour, so answers know all of it, not just the matching passages.

Finding passages is free and stays on your Mac: words are matched with a standard keyword score and meaning with Apple's on-device sentence model. Only the few passages that answer your question are sent with it.

### Study modes

Pick one at the bottom of the window. It applies to the window, the panel and voice.

| Mode | Thambi can |
|---|---|
| **Read** | Read your materials and screen, and explain. Never saves, types or clicks for you. |
| **Write** (default) | Everything: save notes, draft text and type for you. |
| **Restricted** | Answer only from your materials, with sources. No outside knowledge, no finished assignment answers, no typing or clicking. Good for honest exam prep. |

## Drawings

Ask for a picture and Thambi draws one: "draw a flowchart of binary search", "draw the TCP handshake", "plot sin x and cos x and mark where they cross", "show me a water molecule in 3D", "draw the surface x squared minus y squared".

Longer drawings build up part by part as Thambi explains them. Ask for a heart, a cell, an engine, DNA, an atom, the solar system, a pendulum, a wave, gears, a bar magnet, a flower or the lungs and you get a ready-made 3D model with its parts labelled (the engine runs, the pendulum swings, the lungs breathe). These models are simple teaching sketches drawn in code, not anatomical scans. Say *"highlight..."*, *"circle..."* or *"underline..."* and Thambi draws the mark on your own screen.

You can mark the screen too. While you hold the talk keys, drag the mouse to circle or underline what you mean, then say *"what is this?"*. Your mark goes with the screenshot, and nothing underneath is clicked. Turn it off in the menu bar panel with **Draw while talking**.

The AI never makes an image. It writes a few short lines describing the picture and your Mac draws it, which is why a drawing adds about one paisa (₹0.005 to ₹0.015) to a question. Where curves cross, where they hit zero and where they peak are calculated on your Mac, not guessed by the AI.

What's next is in [ROADMAP.md](ROADMAP.md). Ideas for drawings, 3D models and further cost cuts are in [futureimplementations.md](futureimplementations.md).

## What's under the hood

| Thambi's job | How it pulls it off |
|---|---|
| Hearing you | Push-to-talk. The mic starts the instant you press the keys, so your first words never get eaten. Transcription by AssemblyAI (or Apple's on-device speech if you'd rather nothing leave your Mac). |
| Seeing | One screenshot per screen, only when you press the hotkey. |
| Thinking | Claude through Thambi Cloud, the Thambi server. **Haiku** for everyday questions, **Sonnet** only when you say things like "step by step", "derive", "solve" or "that's wrong, try again". |
| Talking | A local neural voice (Qwen3-TTS via `mlx-audio`) on your Mac's GPU, sentence by sentence with natural pauses, a bit faster than normal so it doesn't sound like it's reading a will. Falls back to the macOS voice if the local one isn't running. |
| Pointing | Arrows fire exactly when the voice reaches the sentence about that thing. They're placed by scanning the screenshot for empty space, so they don't cover the text you're trying to read. Moving your mouse doesn't interrupt them. |

## Cheap. Like, really cheap.

| What you ask | Roughly costs |
|---|---|
| "Where's the formula?" (Haiku) | ~₹0.02 |
| "Explain this slide" (Haiku) | ~₹0.02–0.04 |
| "Walk me through this step by step" (Sonnet) | ~₹0.7–1.4 |
| A typed question in the study window, answered from your materials | ~₹0.03 |
| First question about a subject kept in memory (whole subject, cached for an hour) | ~₹0.28 |
| Each follow-up on that subject within the hour | ~₹0.03 |
| Adding materials to your library | ₹0 (read on your Mac) |
| The voice | ₹0, forever (it's on your Mac) |

The trick: Thambi's long instructions are **prompt-cached**, so after your first question they're billed at about a tenth of the price. A whole night of revision costs less than the chai you'll drink during it.

## Privacy, because it can see your screen

- No analytics. No tracking. No auto-updater. Doesn't sneak into your login items.
- Your voice goes to AssemblyAI, and your screenshot plus question go through Thambi Cloud (the Thambi server) to the AI. The server keeps only counts and cost, never your questions or screenshots. If you turn on online friends, your sealed messages and online status go through the same server. While the server has no address of its own it is reached through a Cloudflare quick tunnel, so Cloudflare carries that traffic in readable form on the way (online-friends messages stay sealed); see the privacy policy. If you connect Notion, a note you send goes to Notion. That's the whole list.
- API keys live in the **macOS Keychain**: encrypted, this Mac only, never synced, readable only by Thambi.
- Screenshots, audio and answers are never saved to disk.
- Screenshots leave out password managers, private and incognito browser windows (Firefox, Chrome, Edge, Brave), any app you add under **Privacy > Never capture**, and the whole app in front while you're typing a password.
- **Privacy > Erase everything** deletes all of Thambi's data on this Mac (library, notes, conversations, friends, settings, Keychain items) and removes your online friends profile from the server, in one go.
- Online friends messages are encrypted end to end. The server keeps your chosen name, friend code, public key and who your friends are, and holds a sealed message only until your friend's Mac collects it (at most 7 days).
- Your **study library** stays on your Mac. Adding a file reads it locally (text recognition and meaning search use Apple's on-device models). Only the passages that answer a question are sent with it; for a subject you keep in memory, that subject's text is sent with questions about it. Remove a material and its text is deleted; the original file is never touched.
- Questions typed in the study window send no screenshot.
- Typing by voice and "interrupt by talking" run on your Mac. The microphone sound for those never leaves it. If you pick AI tidying for dictation, the words (not the sound) go through Thambi Cloud.
- Lectures are written down on your Mac and the sound is never kept. Your saved conversations, flashcards, plans and mistakes are plain files in Thambi's folder, readable only by you.
- The full list, feature by feature, is in [Legal/PRIVACY.md](leanring-buddy/Legal/PRIVACY.md). When it changes, Thambi shows you the new version before you carry on.
- The mascot and icons are drawn in code for this project. No borrowed artwork.
- **Memory** is one plain text file on your Mac (`~/Library/Application Support/Thambi/memory.txt`), readable only by you. A line is added only when *you* say "remember..."; nothing on your screen can write to it, and anything that looks like a password, key or long number is refused. Those lines are sent along with each question so the answer can follow them. Empty the file and they're gone.
- The voice server only listens on `127.0.0.1`, runs offline, and quits on its own if Thambi does.
- Done studying? Hit **Shut down & remove access** in the panel. It stops the voice, takes back Thambi's Screen Recording, Accessibility and Microphone permissions, and quits. Thambi then can't see or hear anything until you say so again.

## Setting it up

You'll need: a Mac with Apple Silicon on macOS 14.2+, Xcode, a Thambi Cloud access token (it starts with `thb_`; ask whoever runs the Thambi server), and an [AssemblyAI](https://www.assemblyai.com) key (it comes with free credit). The server address is given to you with the token. For now it ends in `trycloudflare.com` and changes when the server restarts, so ask again if Thambi says it can't reach the server. Through that address, answers appear all at once rather than word by word, and online friends checks for news about every 25 seconds instead of keeping a live connection. Paste the access token under **Answers** in the menu bar panel, or choose **I have an invite code** and pick a username: the server makes your token and it goes straight into the Keychain.

**1. Give it your keys.** Make a file called `thambi-keys.env` in Thambi's data folder:

```bash
mkdir -p ~/Library/Application\ Support/Thambi
open -e ~/Library/Application\ Support/Thambi/thambi-keys.env
```

Put this line in it:

```
ASSEMBLYAI_API_KEY=your-key-here
```

The first time Thambi opens, it moves them into the Keychain and **deletes this file**. Same trick if you ever need to change a key.

**2. Set up the voice** (optional, but the robot voice is sad):

```bash
mkdir -p ~/Library/Application\ Support/Thambi\ Voice && cp voice-server/server.py voice-server/config.json ~/Library/Application\ Support/Thambi\ Voice/
cd ~/Library/Application\ Support/Thambi\ Voice && python3 -m venv venv && venv/bin/pip install --only-binary=:all: -r /path/to/this/repo/voice-server/requirements.txt
```

The voice model (~2 GB) downloads on first run, then everything works offline. Want a different voice or speed? Edit `config.json` (try `"voice": "serena"` or `"speed": 1.2`).

**3. Build it.** Open `leanring-buddy.xcodeproj` (yes, "leanring". It's a long story and the folder name stays), pick your own signing team (a free Apple ID works), and build. Copy `Thambi.app` into your Applications folder.

> Use a real signing team. With "Sign to Run Locally", macOS forgets Thambi's permissions every time you rebuild, and you'll be granting Screen Recording until the heat death of the universe.

**4. Open Thambi** and grant Microphone, Accessibility (for the hotkey) and Screen Recording. Then hold Control + Option and ask away.

## Where things live

```
leanring-buddy/                Swift source
  CompanionManager.swift         the brain: hear → look → think → talk → point
  ClaudeAPI.swift                talks to Claude (model allowlist, prompt caching)
  ThambiModelRouter.swift        decides Haiku vs Sonnet
  SystemSpeechTTSClient.swift    plays the voice and fires each arrow on time
  SpeechAcronymSpeller.swift     the "E S P, not esp" department
  OverlayWindow.swift            the cursor buddy and the arrows
  ScreenBusynessMap.swift        finds empty space so arrows don't cover text
  ThambiKeychain.swift           keys in the Keychain
  VoiceServerLauncher.swift      starts/stops the voice with the app
  CompanionPanelView.swift       the menu bar panel: typing box, Stop, speed, shortcut, captions
  NotesMarkdown.swift            the notes box's text: lists, tables, no AI-sounding filler
  CaptionsPanelController.swift  captions at the bottom of the screen
  ThambiMemory.swift             the "remember..." file
  ThambiSettings.swift           voice speed and captions settings
  MainWindow.swift               the study window: Ask, Library, Notes, study mode
  StudyLibrary.swift             passages, search, sources, study modes (pure, unit-tested)
  StudyLibraryStore.swift        reading files, on-device text recognition and meaning, the library on disk
  StudyChat.swift                typed questions answered from your materials
  ThambiShutdown.swift           the big red "go away now" button
  StudyPractice*.swift           flashcards and quizzes
  StudyPlan*.swift               exam plans from past papers
  StudySocial*.swift             studying with friends
  StudySkill*.swift              skills, routines and longer jobs
  Legal/PRIVACY.md, TERMS.md     shown before first use, and again when they change
windows/                       the Windows version (.NET 10, WinUI 3)
voice-server/                  the offline voice (Python)
```

## Windows

A Windows version lives in [`windows/`](windows/README.md): the same study buddy in C# and WinUI 3,
with flashcards, exam plans, friends (between PCs), drawings, captions, typing by voice and "do it
for me". It is written and unit-tested on a Mac but has not been run on a real PC yet; the
checklist for that is in `windows/WINDOWS-CHECKLIST.md`.

## Credits

Thambi grew out of an MIT-licensed open-source project. The parts that came from it keep that licence, and its notice lives in [THIRD-PARTY-NOTICES.md](leanring-buddy/Legal/THIRD-PARTY-NOTICES.md), as it should.

## License

All rights reserved. The code is here to read, not to reuse; ask first. See [LICENSE](LICENSE).
