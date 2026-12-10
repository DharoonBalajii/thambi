# Thambi roadmap

Thambi's goal: a study buddy that is **cheap, private and fast** enough for a college student to use every day.

Every feature below is judged against three rules:

1. **Cost.** A normal question should stay around ₹0.02–0.04. Anything that bills per minute or runs in the background needs a clear reason.
2. **Privacy.** Nothing leaves the Mac except what a feature needs (the question, its passages, the screenshot and, optionally, the audio), each listed in Legal/PRIVACY.md. Answers go through Thambi Cloud, which keeps counts and cost only. Friends' messages are encrypted end to end. No passwords, no analytics.
3. **Safety.** Thambi reads the screen. It does not act on it unless the user turns that on and approves each action.

## Already in Thambi

- [x] Hold a shortcut (Control + Option), ask out loud; it sees the screen and answers out loud
- [x] Points at things on screen, in time with the voice, without covering content
- [x] Follow-up questions (remembers the last 10 exchanges)
- [x] Notes box for "write down..." requests, with Copy
- [x] Haiku by default, Sonnet only for hard questions; prompt caching
- [x] Local neural voice (free, offline), macOS voice fallback
- [x] Acronyms spelled out ("E S P")
- [x] API keys in the macOS Keychain
- [x] On-device transcription option (Apple Speech)
- [x] Shut down & remove access button
- [x] Full Mac app: study window (Ask, Library, Notes) beside the menu bar buddy
- [x] Study library: PDFs, Word, slides, photos of notes, text; searched on the Mac by words and meaning; answers cite their sources
- [x] Study modes: Read, Write, Restricted (answers only from your materials, no finished work)
- [x] Keep a subject in memory: whole subject in an hour-long cached block
- [x] Thambi Cloud: answers through the Thambi server with a daily allowance (50 questions, 25 pictures); invite codes to sign up
- [x] Draw while talking: circle or underline on screen while holding the talk keys
- [x] Online friends: text chat and who is online, through the server, encrypted end to end, with safety codes
- [x] Screenshot privacy: password apps, private windows, a never-capture list, and the app in front while a password is typed are left out
- [x] Erase everything, on this Mac and the online friends profile on the server
- [x] Thambi Cloud reachable from anywhere through a Cloudflare quick tunnel (address changes on restart; chat polls through it)
- [x] A fixed address for Thambi Cloud, built into the app (`api.dhelix.site` through Cloudflare); students sign in with a Thambi account
- [x] Spoken questions with no key on the student's computer: the server hands out short-lived AssemblyAI passes and rotates between several keys
- [x] Thambi's voice inside the app (Pocket TTS through sherpa-onnx, Mac and Windows), downloaded once; the Python voice server is gone
- [x] Speech recognition on a Windows PC with no Windows setting (Moonshine), for dictation and, if chosen, questions

## Phase 1: everyday basics (free to run, small changes)

- [x] Voice speed control (0.5x–1.5x) in the panel
- [x] Stop button and Escape to stop the voice
- [x] Type a question instead of speaking (text box + shortcut)
- [x] Custom push-to-talk shortcut
- [x] Captions: show what Thambi is saying
- [x] Step-by-step walkthroughs (up to 15 steps, one arrow per step)
- [x] Tables in the notes box
- [x] Remove em dashes and other AI tells from written notes
- [x] Memory file: reply preferences Thambi keeps between sessions (plain text, on the Mac)
- [x] Lower idle CPU (hidden animations paused; voice model unloads after 10 idle minutes)

## Phase 2: dictation and reliability (free to run, medium changes)

- [x] Type anywhere by voice (dictation), using on-device speech by default
- [x] Optional cleanup pass with Haiku (about ₹0.01 per paragraph)
- [x] Learned dictionary for course terms and names
- [x] Dictation languages (whatever Apple Speech supports on the Mac)
- [x] Barge-in: start talking to interrupt the voice (off by default; experimental until tested in noisy rooms)
- [x] Bluetooth audio switching and mic failover
- [x] Screen-aware reply drafting ("draft a reply to this email")
- [x] Whole-document understanding (read the open PDF's text instead of one screenshot)

## Phase 3: opt-in power features (cost money or need new permissions)

Each of these is off by default and needs the user's explicit OK.

- [x] Skills library (saved prompts such as "quiz me on this slide")
- [x] Routines created by asking ("every evening, summarise today's notes"); pause after three failures
- [x] Notes to Notion by Copy for Notion (Markdown that Notion turns into blocks), or Save as Markdown; no Notion key
- [ ] Google Workspace (needs a Google OAuth client set up by the publisher)
- [x] Computer control: "open TextEdit and type..." done one approved step at a time, Escape to stop (built, not shipped: see futureimplementations.md)
- [x] Drawings: flow charts, trees, sequences, plots and turnable 3D shapes, described by the AI in a few lines and drawn on the Mac (about ₹0.01 each)
- [x] Drawings that build up in step with the voice; marks drawn over your own screen; six code-drawn 3D models (heart, cell, engine, DNA, atom, solar system)
- [x] More 3D models: eye, transformer and volcano, plus molecules and crystal lattices worked out on the Mac
- [x] Six more code-drawn models: pendulum, transverse wave, gears, bar magnet, flower, lungs
- [ ] Anatomically accurate 3D models from openly licensed sources (candidates and licences in docs/IMPROVEMENTS-NOW.md, section 9)
- [x] Computer control in web browsers and long tasks (needs a stronger model per step, so it costs more; built, not shipped)
- [x] Long-running jobs, done in parts with the cost shown first and a limit

## Windows

- [x] A separate .NET 10 / WinUI 3 app in `windows/` with the same rules, reading the Mac's library, cards and plans files
- [x] Drawings and 3D, do it for me, typing by voice, captions, flashcards, exam plans, friends (between PCs)
- [x] Thambi Cloud answers and account sign-in in the browser (server chooses the model), online friends (works with the Mac, same encryption), screenshot privacy, Erase everything, draw while talking and all 20 3D models
- [ ] Run and check it on a real Windows PC (`windows/WINDOWS-CHECKLIST.md`)
- [ ] Thambi's voice and Moonshine on ARM64 Windows PCs (needs the win-arm64 sherpa-onnx runtime)
- [ ] Barge-in, reading an open PDF, teach-back, lecture capture and phone import on Windows

## Not planned

| Feature | Why |
|---|---|
| Realtime voice | Billed per minute; many times the cost of the current setup |
| Named agents, multi-agent, "always approve" | High cost and risk for little study value |
| Passwords and email sign-in | Thambi Cloud uses access tokens and invite codes; nothing to leak or reset |
| Chrome extension, Spotify | Outside the study-buddy goal |
| Notch UI | Cosmetic; revisit after Phase 2 |
