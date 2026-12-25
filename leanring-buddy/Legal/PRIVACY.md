# Thambi Privacy Policy

Version 10, 25 December 2026. Draft: have a lawyer review this before public release, and fill in the items in [square brackets].

## What changed in version 10

- The phone app is covered: see "Thambi on your phone".
- "Send to my phone" is new and off until you turn it on. It keeps a copy of your notes, flashcards, exam plans, exam dates and study minutes on the Thambi server.
- In the phone app you can report an answer. That is the only time the server keeps a question and an answer.
- You can delete what was synced, or your whole account, from the apps.
- This text now says plainly what goes along with a question: pictures of the screens it seems to be about (before this version, of every connected display), and the text of the document in front when your question is about it.

## The short version

- Thambi has no analytics and no advertising. Answers come through Thambi Cloud, the Thambi server, which passes each request to the AI service and keeps only counts and cost, never your questions or screenshots. The one exception is an answer you report yourself in the phone app.
- Your study materials, notes, flashcards, messages and settings are stored on your Mac. Only if you turn on "Send to my phone", a copy of your notes, flashcards, exam plans, exam dates and study minutes is also kept on the Thambi server, until you delete it.
- You sign in with a Thambi account. Clerk, our sign-in service, keeps your email address (and your name, if you sign in with Google). The Thambi server keeps only your account number and username, so your daily allowance follows you to any Mac.
- To answer a question, Thambi sends that question and the few passages it needs through Thambi Cloud to the AI service, using your access token. To understand your voice, it sends the audio of your question to the speech service, unless you choose on-device speech.
- Friends is off until you turn it on. On the same Wi-Fi it works directly between Macs. Online friends goes through the Thambi server, encrypted end to end, so the server cannot read your messages.
- Screenshots leave out password apps, the private browser windows Thambi can recognise, apps you choose, and the app you are typing a password into. "Thambi can see my screen" in the menu bar turns pictures off completely until you turn it on again.
- "What leaves this Mac" in the panel lists every service Thambi talks to, with its switch and when it was last used. Private mode there closes everything that can be closed with one switch.
- When Thambi crashes, it sends a crash report to Sentry: the kind of error and where in Thambi's code it happened, never your screen, questions, answers, files, name or address. Turn it off with "Send crash reports" in the panel's Privacy section.

## Who is responsible

Thambi is published by [name of person or company], [address]. Contact: [contact email].

## What stays on your Mac

| What | Where | How to delete it |
|---|---|---|
| Text of the materials you add, and your notes | `~/Library/Application Support/Thambi` | Remove the material or note in the app, or delete the folder |
| Flashcards, quiz results, study minutes and streak | Same folder and the app's preferences | Delete the card, or delete the folder |
| Friends, their last status, and your conversations (Same Wi-Fi and Online) | `Friends` in the same folder | Remove the friend, or "Erase everything" |
| Which online friends' safety codes you checked | `Friends/online-checked.json` | Remove the friend, or "Erase everything" |
| Your Ask conversations, with only the passages an answer cited | `Conversations` in the same folder | Delete the conversation, or delete the folder |
| Lecture transcripts (the words only; the sound is never kept) | The Notes and Library folders, and a draft while recording | Delete the note, or delete the folder |
| Exam plans: units, chosen past papers, repeated questions and ticks | `Practice/plans.json` | Remove the plan, or delete the file |
| Concept maps you had drawn, and which note is the revision of which file | `ConceptMaps` and `Revisions` in the same folder | "Erase everything", or delete the folders |
| Answered questions for the mistake notebook and weak topics | `Practice/attempts.json` | Delete the file (a mistake leaves the notebook once you answer it right) |
| Saved skills, routines and longer jobs | `Practice/skills.json` | Delete them on the Skills page, or delete the file |
| Photos and scans sent from your iPhone with Continuity Camera | `Library/From iPhone` | Remove the material, or delete the folder |
| Pages scanned with Thambi on your phone, as PDF files | `From phone` in the same folder | Remove the material and delete the file, or "Erase everything" |
| What you asked Thambi to remember about how you like answers | `memory.txt` in the same folder | Edit it from the menu bar panel |
| Usage counts for the Admin page: when each answer came, its token counts and cost, and the kind of error if it failed (never a question, an answer or a file name) | `usage.jsonl` in the same folder, kept 90 days | "Clear usage counts" on the Admin page, or delete the file |
| How long you waited, for the same page: for your last 200 questions answered aloud and the last 200 starts of Thambi, when it was and how many milliseconds each step took (never a word of a question or an answer) | `timings.json` in the same folder | "Clear usage counts" on the Admin page, or delete the file |
| Your Thambi account sign-in (kept by Clerk's software under `com.dharoon.thambi.account`) | The macOS Keychain | "Sign out" in setup. Do this before "Erase everything" |
| What was sent to your phone: a list of items with their times and check numbers, and the titles of synced notes | `Sync` in the same folder | "Erase everything", or delete the folder |
| Your Thambi Cloud access token and your online friends key (made on this Mac, never sent) | The macOS Keychain, readable only on this Mac while it is unlocked | "Erase everything" in the panel's Privacy section, or Keychain Access |
| The key that opens your saved conversations and friends' messages (made on this Mac, never sent; it moves to a new Mac with your Keychain) | The macOS Keychain | "Erase everything" |

Original files are never moved or uploaded, and never copied elsewhere, except photos from your iPhone, which arrive in the folder named above. The folder and its files are readable only by your macOS user account. Your Ask conversations and your friends' names, messages and checked safety codes are sealed: the key is in your macOS Keychain, and without it the files can't be read. Your materials, notes, flashcards, plans and the other files are ordinary files, so that you can open and back them up yourself. Turn on FileVault in macOS so that everything on your disk is encrypted. A conversation saved by an older version was an open file until Thambi sealed it, and a file that could not be opened is kept beside the others as it was.

## What leaves your Mac, and when

**1. Questions, to the AI service through Thambi Cloud.** Sent only when you ask something, make a quiz or cards, or have an answer checked:

- your question, and the last few questions and answers of that conversation (at most ten);
- the passages from your materials that match the question (a few paragraphs), or, for a subject you chose to "Keep in memory", the text of that subject;
- for a question you speak, or type in the menu bar panel, pictures of the screens your question seems to be about: the one with your pointer, the one with the window in front, and any you drew on, with those marks. If you mention your other screens, or the AI finds that you mean one that was left out, the others are sent too. The pictures are taken as you let go of the talk keys. A greeting, or asking Thambi to remember something, sends none. Typed questions in the study window send no picture, and no picture is taken while "Thambi can see my screen" is off. The pictures leave out password managers Thambi knows (1Password, Bitwarden, Passwords and others; add yours to "Never capture" if you use a rare one), apps you add to "Never capture", private or incognito windows of Firefox, Chrome, Edge and Brave when Thambi can recognise them by their title (this works best with the browser in English; Safari's can't be told apart), and the app in front while a password field is in use;
- when your question is about the document open in front (it says "document", "chapter", "article" or similar), the file's name and the text of that PDF, up to 48,000 characters;
- the lines in your memory file.

These go to the Thambi server over an encrypted connection, with your access token (plain http is allowed only to your own Mac, for testing). The server checks your token and daily allowance, passes the request to OpenRouter with the operator's key, asking for providers that do not keep or train on prompts, and streams the answer back. OpenRouter passes it to the model provider. The Thambi operator chooses the model on the server (at the moment Anthropic's Claude Haiku for everything); the app cannot choose one. Their handling of it is covered by their own privacy policies. For each answer the server stores your username, the time, the model, token counts, cost and whether it worked; it does not store your questions, screenshots, passages or answers, unless you report one on the phone. Thambi sends no email address or device identifier with a request. "Forget token" in the menu bar panel deletes the token from your Mac.

**How the connection reaches the server.** The Thambi server's address is `api.dhelix.site`, built into the app, and it is reached through Cloudflare. The encrypted connection from your Mac ends at Cloudflare, which passes everything on to the Thambi server over a second encrypted connection. So Cloudflare's machines handle your requests in readable form on the way: your questions, pictures, passages, answers and access token, and the sealed online-friends messages (which stay sealed: only your friend's Mac can open them). Cloudflare also sees your internet address. Its handling is covered by its own privacy policy. If the server ever takes connections directly, this paragraph will change. Pressing the talk keys, or opening the typing box, opens this connection ahead of time, at most once a minute, so that the answer comes sooner. It carries no question and no token, but the server and Cloudflare see that your computer connected.

Other things that go to the same AI service, each only when you ask for it:

- **Reading pages with AI**: a picture of each page you chose (scans, handwriting, diagrams), so the text can be kept in your library.
- **Tidying dictation**, if you chose "AI" for it: the words you dictated. With "Simple", tidying happens on your Mac.
- **Notes from a lecture**: the transcript text, when you ask for notes. Writing the transcript itself happens on your Mac with Apple's speech recognition.
- **Routines and jobs**: the request you saved, when its time comes or when you start the job, with a cost shown first and a limit for jobs.
- **Teach-back and quizzes**: what you wrote, the expected answer and the passage it came from.

**2. Your voice, to the speech service (AssemblyAI).** Only while you hold the talk keys, the audio of your question is streamed to `assemblyai.com` to be turned into text, together with the words in your dictionary so that it spells them right. Before each spoken question Thambi asks the Thambi server for a pass that works for a few minutes and one short recording; the server gets it from AssemblyAI with the operator's key and counts how many passes you used today, nothing more. The audio goes straight from your Mac to AssemblyAI, not through the Thambi server. Choose "on this Mac" in the panel to use Apple's on-device speech recognition instead; then no audio leaves your Mac. If your language has no on-device model, Thambi says so and asks you to type; it never falls back to Apple's servers.

**3. Friends, to the friends you accepted.** Only if you turn Friends on:

- your chosen name is visible to other Thambi users on the same local network who also turned it on;
- friends you accepted receive your study status (activity, subject name, how long, minutes today, streak), your messages, and anything you choose to share (a note, flashcards, a drawing or 3D model);
- this travels directly between the two Macs, encrypted, without passing through any server.

A status never includes your screen, your materials, your questions or Thambi's answers.

**3b. Online friends, through the Thambi server.** Only if you turn on Online in Friends:

- the server keeps the name you chose, a friend code made for you, the public half of a key made on your Mac, who your friends and requests are, whether you are online (unless you hide it) and when you were last seen;
- messages are text only (no pictures, files or voice), at most 2,000 characters, and are sealed on your Mac so that only your friend's Mac can open them. The server passes the sealed message on and keeps it only until your friend's Mac collects it, at most 7 days. It cannot read it. Your Mac says "still here" to the server every 30 seconds while online friends is on;
- the safety code on each conversation lets you and your friend check, in person or on a call, that nobody (the server included) is in the middle;
- turning it off stops the connection; "Erase everything" also removes your profile, friendships and waiting messages from the server.

**3c. Your Thambi account, to Clerk and the Thambi server.** Only when you choose "Sign in or create an account" in setup (or, if you signed in before, whenever setup opens, to show who is signed in):

- the sign-in screens come from Clerk (`clerk.com`, Clerk, Inc.), which runs Thambi's accounts. Clerk receives and keeps your email address, your password (stored as a hash) or the one-time codes it emails you, and, if you choose Google, the name, email and picture Google shares. It also sees your internet address and device type, as any website does. Its handling is covered by Clerk's privacy policy. Thambi turns off Clerk's usage telemetry;
- after you sign in, your Mac sends a short-lived sign-in pass to the Thambi server once. The server checks it with Clerk's public keys and keeps only your account number (`user_...`) next to your username, never your email or name. It then gives your Mac an access token, kept in the Keychain, which every question uses;
- the first time, the server gives your account an automatic username (like `s-7kq2xm`), not your name or email. Signing in on another Mac gives that Mac a new token and the old one stops working; your daily allowance (questions and pictures) is counted per account;
- the operator can see, per username and account number, how many questions and pictures you used, when, with which model and at what cost, never what you asked. The operator chooses which AI model answers; the app can't. "Sign out" removes the sign-in and the token from this Mac. "Delete my account" removes the account: see "Deleting your data".

**3d. Signing up with an invite code.** If you use an invite code instead of a token, the code and the username you pick go to the Thambi server, which makes your access token and keeps the username.

**3e. Your phone, through the Thambi server.** Only if you turn on "Send to my phone" (in "Connect phone"). Nothing is sent before that. What you leave switched on there is kept on the Thambi server so that your phone, or another computer of yours, can fetch it:

- your notes (their titles and text), your flashcards with their schedule, your exam plans with their tasks and ticks, your exams with their dates and topics, and per day how many cards you reviewed and how many minutes you studied. Your other study materials, conversations, messages and memory file are never sent;
- pages you scan with the phone for your library, until your computer has taken them, for at most 14 days;
- at most 20 MB for each student.

This copy is **not** sealed the way friends messages are: it is stored so that the server can read it, because it plans your exam reminders from it. The operator does not look at it, but could. You can turn it off, or switch off one kind, at any time. When you switch off one kind, Thambi asks whether to delete what is already on the server. Turning all of it off leaves the copy there until you press "Delete synced data" just below the switch.

**4. Thambi's voice, downloaded once.** The first time Thambi opens, it downloads its voice model (98 MB) from the sherpa-onnx project's releases on GitHub and checks it against a fixed fingerprint. GitHub sees your internet address, as with any download. Nothing about you or your questions is sent. After that the voice is made on your Mac, and the words it says are never sent anywhere.

Notes go to Notion or elsewhere only by your own copy and paste, or as a Markdown file you save.

**5. Photos from your iPhone.** "From iPhone" uses macOS's own Continuity Camera between your own devices. The picture comes straight to your Mac; Thambi sends it nowhere unless you then ask Thambi to read it with AI.

**6. Crash reports, to Sentry.** On the Mac, only after you agree to this policy; and only while "Send crash reports" is on in the panel's Privacy section (it starts on). When Thambi crashes or stops responding, a report goes to Sentry (`sentry.io`, Functional Software, Inc.), the next time Thambi opens if it crashed. A report holds the kind of error (for example `EXC_BAD_ACCESS`), the list of Thambi's functions that were running, the versions of Thambi and macOS, and facts about the Mac: model, processor, memory and disk space free, language and time zone. It never holds your screen, questions, answers, notes, files, messages, account, username, the Mac's name, or the error's own wording when that could contain any of them; folder names that include your user name are cut out on your Mac before sending. Thambi asks Sentry not to keep your internet address, but Sentry sees it as any website does. Sentry keeps reports for [30] days, and its handling is covered by its own privacy policy. Reports are used only to fix Thambi. Turning the switch off stops them at once and deletes any report still waiting on your Mac to be sent.

Nothing else is sent. Thambi does not check for updates or report how you use it.

## Thambi on your phone

The Android app works from its own copy, in a private folder that other apps can't read. With the differences here, everything above holds for it too.

- **Signing in** happens in your phone's browser on the same Clerk page, or by scanning the code in "Connect phone" on your computer. The Thambi server keeps the phone's name, its time zone (so that reminders come at the right hour) and a notification address from Google. The access token is kept in the phone's protected key storage.
- **Asking**: your question, the last few messages, the parts of your notes it needs, and the pictures you add yourself. The place, the time and the phone's model are taken out of a picture before it is sent. The phone never takes a picture of its screen.
- **Reporting an answer**: the menu under each answer has "Report this answer". It shows what will be sent and sends nothing until you press "Send report": the reason you choose, your note, the question, the answer and the version of the app. No picture is sent. The operator reads reports to fix wrong or harmful answers, without your name next to them. They are kept for up to 90 days, and deleted at once when you delete your account.
- **Asking out loud** uses the phone's own speech recognition. If the phone can do that by itself, no sound leaves it. If not, the sound goes to the phone's speech service (usually Google's), not to Thambi, and only after you allow it. Reading aloud uses the phone's own voices.
- **Sync** keeps exams, notes, cards, plan and study minutes on the Thambi server, as in 3e. It can be switched off.
- **Exam reminders** go from the Thambi server through Google's notification service (Firebase Cloud Messaging) to your phone. Unless you choose otherwise on the phone, they say only that an exam is close; with the full wording, Google also sees the subject and the day. The daily study reminder is made on the phone and says nothing about your subjects.
- **Crash reports** work as in section 6, but hold only the kind of error, where in Thambi's code it happened, the versions of Thambi and Android, and the hour; nothing else about the phone. They have their own switch and start only after you agree.
- **App lock** can ask for your fingerprint, face or screen lock before Thambi opens. The phone checks it; Thambi never sees it.
- "What leaves this phone" in Settings lists all of this with today's numbers.

## Deleting your data

- **"Delete synced data"** ("Connect phone" on the computer, Settings on the phone) deletes everything in 3e from the Thambi server at once. What is saved on your computer stays. Your phones delete their copy too, the others when they next sync.
- **"Delete my account"** (the same places) deletes everything the Thambi server holds about you: account number, username, phones, synced data, friends profile, waiting messages, reports and usage records. Two things stay, without your name: today's number of questions, under a scrambled number that can't be turned back into you, until midnight; and the cost of past months as totals. Your sign-in at Clerk is deleted too when the server can do it; otherwise the app says so and how to do it yourself.
- **Without the app**: write to [contact email], or use [web page for deleting an account].
- **Backups**: the server is backed up every night. Deleted data can stay in those backups for up to 3 more days.
- **Synced things you delete one by one** are gone from the server at once; a note that they were deleted (without their text) stays for 30 days so that your other devices delete them too.

## Thambi for Windows

The Windows version keeps the same promises, with these differences:

- Your files are in `%LOCALAPPDATA%\Thambi`, and your access token and online friends key in Windows Credential Manager. Your Ask conversations and your friends' names, messages and checked safety codes are sealed with a key that only your Windows account on this PC can open. Turn on BitLocker or device encryption for the rest. If Windows is installed again, or the folder is copied to another PC, they can't be opened there.
- Questions, spoken questions, online friends and account sign-in go through Thambi Cloud exactly as described above.
- Signing in happens in your web browser, on the Thambi server's sign-in page (`api.dhelix.site`), which shows Clerk's sign-in. When you press Continue there, the page hands a short-lived sign-in pass to Thambi on your PC only (to `127.0.0.1`, which never leaves the PC), and Thambi sends it to the Thambi server once, as on the Mac. Your browser keeps its Clerk sign-in until you choose "Use another account" on that page; "Sign out" in Thambi's Settings removes the token from the PC.
- Screenshots paint over what is left out (password managers, programs you add to "Never capture", private windows of Firefox, Chrome, Edge, Brave, Vivaldi and Opera, and the program you are typing a password into) instead of removing it, and the AI is told that something was left out.
- "Erase everything" (Settings, Privacy) removes the same things from the PC and the server, then closes Thambi.
- Crash reports work as in section 6, switched in Settings, Privacy, with the Windows version and PC facts instead of the Mac's. A crash the window catches is sent at once. They start only after you agree to this policy.
- Choose "Hear questions on this PC" in Settings and spoken questions are turned into text on the PC by a speech model (Moonshine, 111 MB) that Thambi downloads once from GitHub, like the voice. Dictation always works this way. Until that model has downloaded, and always on PCs with an Arm processor, Windows' own speech recognition is used, which can send the audio to Microsoft if "Online speech recognition" is on in Windows. In private mode Thambi doesn't use it and asks you to type.
- The lecture recorder turns the sound into words on the PC. On a slow PC, sound that is still waiting to be read is kept for that time in a locked file only your Windows account can open. It is deleted as soon as it has been read, or at the next start if Thambi was closed before that.
- Text you copy from Thambi is kept out of Windows' clipboard history and cloud clipboard.
- "Send to my phone", "Delete synced data" and "Delete my account" are in "Connect phone", as on the Mac.
- Same-Wi-Fi friends works between Windows PCs: a small "I'm here" packet with your chosen name is broadcast on that network while it is on, and everything between friends is encrypted. A Mac and a PC do not see each other on the same Wi-Fi; online friends works between them.

## What we do not do

- We do not sell, rent or share your data. The Thambi server keeps only what is described above.
- We do not use your materials to train any model.
- We do not track you across apps or websites.

## Permissions Thambi asks for

Microphone (to hear a spoken question or a lecture), Speech Recognition (for lectures and on-device speech), Screen Recording (to see what a spoken question is about), Accessibility (to point at things and type what you dictate), Local Network (only for Friends). Each can be withdrawn in System Settings, Privacy and Security. "Shut down and remove access" in the panel withdraws them all.

## Your choices and rights

You can see, correct, export and delete everything Thambi holds: what is on your computer is in ordinary files or shown in Thambi, and what is on the server can be deleted from the apps ("Deleting your data"). "Erase everything" in the panel's Privacy section deletes what is on the computer at once, and your online friends profile on the server. It does not delete your account or synced data: use "Delete my account" for that, first. For what the AI and speech services hold, use the rights those services offer under their policies. If the law where you live gives you further rights (for example India's Digital Personal Data Protection Act or the EU's GDPR), you can contact us at [contact email].

## Age

Thambi is meant for students aged 18 and over. If you are younger, use it only with a parent's or guardian's consent.

## Security

Tokens are kept in the Keychain, never in files. Connections to the services use TLS. The voice runs inside Thambi and opens no network port. Downloaded models are checked against fixed SHA-256 fingerprints before use. Messages from friends are size-limited and treated as text, never as instructions or code. Online friends messages use X25519 key agreement, HKDF-SHA256 and ChaCha20-Poly1305 (Apple CryptoKit), with a fresh key for each message. No software is perfectly secure; report a problem to [security contact email] and we will respond.

## Changes

If Thambi ever starts collecting anything (for example, optional anonymous usage counts), this policy will change first, the app will show you the new version, and collection will be off until you agree. The version number and date at the top tell you which policy applies.
