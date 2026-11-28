# Thambi Privacy Policy

Version 3, 28 November 2026. Draft: have a lawyer review this before public release, and fill in the items in [square brackets].

## The short version

- Thambi has no accounts, no analytics and no advertising. Unless you turn on Thambi Cloud, it has no server of its own and the people who make Thambi receive nothing from your Mac.
- Your study materials, notes, flashcards, messages and settings are stored only on your Mac.
- To answer a question, Thambi sends that question and the few passages it needs to the AI service, using your own key, or through Thambi Cloud if you turn it on. To understand your voice, it sends the audio of your question to the speech service, unless you choose on-device speech.
- Friends is off until you turn it on. It works directly between Macs on the same network.

## Who is responsible

Thambi is published by [name of person or company], [address]. Contact: [contact email].

## What stays on your Mac

| What | Where | How to delete it |
|---|---|---|
| Text of the materials you add, and your notes | `~/Library/Application Support/Thambi` | Remove the material or note in the app, or delete the folder |
| Flashcards, quiz results, study minutes and streak | Same folder and the app's preferences | Delete the card, or delete the folder |
| Friends, their last status, and your conversations | Same folder | Remove the friend, or delete the folder |
| Your Ask conversations, with only the passages an answer cited | `Conversations` in the same folder | Delete the conversation, or delete the folder |
| Lecture transcripts (the words only; the sound is never kept) | The Notes and Library folders, and a draft while recording | Delete the note, or delete the folder |
| Exam plans: units, chosen past papers, repeated questions and ticks | `Practice/plans.json` | Remove the plan, or delete the file |
| Answered questions for the mistake notebook and weak topics | `Practice/attempts.json` | Delete the file (a mistake leaves the notebook once you answer it right) |
| Saved skills, routines and longer jobs | `Practice/skills.json` | Delete them on the Skills page, or delete the file |
| Photos and scans sent from your iPhone with Continuity Camera | `Library/From iPhone` | Remove the material, or delete the folder |
| What you asked Thambi to remember about how you like answers | `memory.txt` in the same folder | Edit it from the menu bar panel |
| Usage counts for the Admin page: when each answer came, its token counts and cost, and the kind of error if it failed (never a question, an answer or a file name) | `usage.jsonl` in the same folder, kept 90 days | "Clear usage counts" on the Admin page, or delete the file |
| Your API keys, and your Notion key if you connect Notion | The macOS Keychain, readable only on this Mac while it is unlocked | "Shut down and remove access" in the panel, or Keychain Access |

Original files are never moved, copied elsewhere or uploaded. The folder and its files are readable only by your macOS user account. Thambi does not encrypt them itself; turn on FileVault in macOS so that everything on your disk is encrypted.

## What leaves your Mac, and when

**1. Questions, to the AI service (OpenRouter).** Sent only when you ask something, make a quiz or cards, or have an answer checked:

- your question, and the last few questions and answers of that conversation;
- the passages from your materials that match the question (a few paragraphs), or, for a subject you chose to "Keep in memory", the text of that subject;
- for a spoken question, one picture of your screen, because the question is about what you are looking at. Typed questions in the study window send no picture;
- the lines in your memory file.

These go to `openrouter.ai` over an encrypted connection, with the key you added. OpenRouter passes the request to the model provider (Anthropic). Their handling of it is covered by their own privacy policies, and depends on the settings of your OpenRouter account. Thambi sends no name, email address or device identifier with a request.

Other things that go to the same AI service, each only when you ask for it:

- **Reading pages with AI**: a picture of each page you chose (scans, handwriting, diagrams), so the text can be kept in your library.
- **Tidying dictation**, if you chose "AI" for it: the words you dictated. With "Simple", tidying happens on your Mac.
- **Notes from a lecture**: the transcript text, when you ask for notes. Writing the transcript itself happens on your Mac with Apple's speech recognition.
- **Routines and jobs**: the request you saved, when its time comes or when you start the job, with a cost shown first and a limit for jobs.
- **Teach-back and quizzes**: what you wrote, the expected answer and the passage it came from.

**Answers made on this Mac.** If you choose answers on this Mac, Thambi uses Apple's on-device model or a model you already have in Ollama (`127.0.0.1:11434`), and nothing is sent. Thambi never downloads a model.

**2. Your voice, to the speech service (AssemblyAI).** Only while you hold the talk keys, the audio of your question is streamed to `assemblyai.com` to be turned into text, using the key you added. Choose "on this Mac" in the panel to use Apple's on-device speech recognition instead; then no audio leaves your Mac.

**3. Friends, to the friends you accepted.** Only if you turn Friends on:

- your chosen name is visible to other Thambi users on the same local network who also turned it on;
- friends you accepted receive your study status (activity, subject name, how long, minutes today, streak), your messages, and anything you choose to share (a note, flashcards, a drawing or 3D model);
- this travels directly between the two Macs, encrypted, without passing through any server.

A status never includes your screen, your materials, your questions or Thambi's answers.

**4. "Do it for me".** If you turn on computer control, Thambi sends a picture of your screen with each step to the AI service so it can decide what to click. It is off by default, and steps like Send, Delete and Pay always wait for you. On a web page, Thambi reads the page's address on your Mac to keep away from banking, payment and sign-in pages; the address is used only for that check and is not sent.

**5. Notion, only if you connect it.** When you send a note to Notion, that note goes to `api.notion.com` with the key you added, into the one page you shared with Thambi. Nothing is sent to Notion otherwise.

**6. Thambi Cloud, only if you turn it on.** It is off by default. If you choose "Thambi Cloud" under Answers from in the menu bar panel and enter a server address and the access token you were given, the requests described in part 1 go to that server instead of `openrouter.ai`, over an encrypted connection (plain http is allowed only to your own Mac, for testing). The server checks your token and daily allowance, passes the request to OpenRouter with the operator's key, asking for providers that do not keep or train on prompts, and streams the answer back. For each answer it stores your tester name, the time, the model, token counts, cost and whether it worked; it does not store your questions, screenshots, passages or answers. On Thambi Cloud, text-only questions may be answered by DeepSeek V4 Flash, and anything with a picture or PDF by Anthropic's Claude Haiku. While it is on, OpenRouter is not contacted directly. Turn it off, or choose "Forget token", to go back to your own key; the token is kept in the macOS Keychain.

**7. Photos from your iPhone.** "From iPhone" uses macOS's own Continuity Camera between your own devices. The picture comes straight to your Mac; Thambi sends it nowhere unless you then ask Thambi to read it with AI.

Nothing else is sent. Apart from Thambi Cloud, which you turn on yourself, Thambi does not contact its makers, check for updates, or report usage or crashes.

## Thambi for Windows

The Windows version keeps the same promises, with these differences:

- Your files are in `%LOCALAPPDATA%\Thambi` and your keys in Windows Credential Manager.
- If you have no AssemblyAI key, spoken questions are heard by Windows' own speech recognition, which sends the audio to Microsoft (Windows "online speech recognition"). Settings says so next to the switch.
- Friends works between Windows PCs on the same network: a small "I'm here" packet with your chosen name is broadcast on that network while Friends is on, and everything between friends is encrypted. A Mac and a PC do not see each other yet.

## What we do not do

- We do not sell, rent or share your data, because we do not receive it.
- We do not use your materials to train any model.
- We do not track you across apps or websites.

## Permissions Thambi asks for

Microphone (to hear a spoken question or a lecture), Speech Recognition (for lectures and on-device speech), Screen Recording (to see what a spoken question is about), Accessibility (to point at things, type what you dictate and, if you allow it, to click and type for you), Local Network (only for Friends). Each can be withdrawn in System Settings, Privacy and Security. "Shut down and remove access" in the panel withdraws them all.

## Your choices and rights

You can see, correct, export and delete everything Thambi holds, because it is all on your Mac in ordinary files. Deleting the app's folder and removing the app erases it. For what the AI and speech services hold, use the rights those services offer under their policies. If the law where you live gives you further rights (for example India's Digital Personal Data Protection Act or the EU's GDPR), you can contact us at [contact email].

## Age

Thambi is meant for students aged 18 and over. If you are younger, use it only with a parent's or guardian's consent.

## Security

Keys are kept in the Keychain, never in files. Connections to the services use TLS. The voice engine listens only on this Mac. Messages from friends are size-limited and treated as text, never as instructions or code. No software is perfectly secure; report a problem to [security contact email] and we will respond.

## Changes

If Thambi ever starts collecting anything (for example, optional anonymous usage counts), this policy will change first, the app will show you the new version, and collection will be off until you agree. The version number and date at the top tell you which policy applies.
