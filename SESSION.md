# Thambi: pre-launch review session

Brief for a review of the whole product before launch: the list of work, in the order it should run. Carried out on 24 and 25 December 2026, except for what needs a real Windows PC, a phone, live questions or a lawyer. The results are under "Deliverables"; the two private files are not on GitHub.

## Ground rules

- The code is the owner's own. Security tests run only against a local build and a local copy of the server, with test accounts and made-up data. Never against `api.dhelix.site` or real students' data.
- **This repository is public.** Security findings that are not fixed yet must not be committed here. They go in a git-ignored file (`REVIEW-FINDINGS.local.md`) or in the private server repository. Note: `FIXES-TO-BE-MADE.md` already lists four unfixed security items in public; fixing those comes first (part 0).
- Money: every live question costs real money on the owner's server. The review uses the rule tests, the DEBUG hooks and a stand-in model wherever it can. Agree a cap on live questions before starting (the Windows check uses about 40, stop and ask at 50).
- Never print, log or commit keys, tokens, invite codes, the Sentry address or Firebase files.
- Do not repeat work that is written down. A whole-codebase review was done on 2026-12-09 and a 20-row threat model exists. This session checks them, finishes them and covers what they left out.
- Each finding records: where (file and line), what goes wrong, how to reproduce it, how bad, the fix, and **Checked** (confirmed by reading or a test) or **Reported** (not yet confirmed), the same marks `FIXES-TO-BE-MADE.md` uses.
- Fixes are made only after the owner picks which ones. A fix in a rule file goes into both the Swift and the C# version, each with a test (see `continueonotherdevice.md` section 6).

## Scope, and what cannot be checked from this Mac

| Part | Size | Can be checked here? |
|---|---|---|
| Mac app (`leanring-buddy/`) | 126 Swift files | Yes: build, rule tests, run |
| Windows app (`windows/`) | 265 C# files | Partly: rules and services build and test on the Mac. The app itself has never been run on a real PC; that needs the Windows laptop |
| Phone app (`mobile/`) | 22 Dart files | Code and tests yes; Android on an emulator; iOS is not set up yet |
| Server (`thambi-proxy`, private repository) | not cloned yet | Needed. Accounts, limits, sync, friends relay, pairing and reminders all live there, so most of the data-leak risk does too |

Outside services that receive data, all to be covered in part 2: OpenRouter and the model providers behind it (Anthropic for Haiku, DeepSeek), AssemblyAI (speech), Clerk (sign-in), Firebase Cloud Messaging (phone reminders), Sentry (crash reports), GitHub (voice model download), Microsoft (Windows' own speech recognition).

## 0. Set the baseline

1. Decide which branch is reviewed. `study-next` is 3 commits ahead of `main` (latest: Windows phone pairing).
2. Clone `thambi-proxy` next to this repository and get it running locally with a test database.
3. Run everything that exists and record the numbers: `scripts/run-tests.sh`, `windows/scripts/test.sh`, the Flutter tests, the server's tests, and a Release build of the Mac app.
4. Go through `FIXES-TO-BE-MADE.md`: confirm the ticked items are really fixed, and re-check every open one (4 security, 17 speed, 16 smaller bugs). Many are marked Reported, never confirmed.
5. Go through the threat table in `docs/PUBLIC-RELEASE.md` section 3: confirm each "Done" in the code, and list each "To do" (certificate pinning, hidden text in PDFs, App Sandbox, dependency lock and bill of materials, signed updates).
6. List where the documents disagree with the code and with each other. Already seen: `PUBLIC-RELEASE.md` still recommends bring-your-own-key while the app is cloud-only; `CLAUDE.md` calls the server address a Tailscale address while the handoff guide says `api.dhelix.site`; the policy version numbers differ; `mobile/README.md` is still the Flutter placeholder.

## 1. Logic errors

1. Rule files against their tests, Swift and C# side by side: flashcard scheduling, quiz scoring, exam plans, streaks and day boundaries (midnight, time zones, sleep), library search and citations, drawing and formula parsing, notes parsing. Report every place the two versions behave differently.
2. Answer path: push-to-talk, screenshot, streaming, Stop and Escape, barge-in, timed point and mark tags. Look for races, stuck states and a voice that keeps talking.
3. Every file written to disk on all three apps: half-written files, two writers at once, damaged files on load, a new field breaking old files.
4. Shared file formats: a file written by the Mac must load on Windows and the other way round.
5. Study modes (read, write, restricted): enforced in code on every path, not only in the prompt.
6. Sync between Mac, phone and server: conflicts, the same item edited on two devices, deletes, clock differences, the 20 MB quota, going offline mid-sync.
7. Server: daily allowance and budget counting (two requests at once, failed answers, midnight roll-over), model choice and fallback, reminder sender sending twice or never.
8. Sign-in and sign-out: every state the app can be left in (signed out mid-answer, token expired, server refusing, no network).
9. Features that are switched off (`computerControl`, `answersOnThisMac`): confirm no path reaches them.

## 2. Data leaks (reading the code)

1. Data map. For each of: screenshots, voice audio, transcripts, PDFs and passages, notes, saved conversations, memory file, dictionary, flashcards and attempts, exam dates, synced documents, friends' messages, account details, device and notification tokens, usage log. Record where it is stored, who it is sent to, and how long each party keeps it.
2. Compare that map, line by line, with `Legal/PRIVACY.md`, the consent sheet, and the Play Store data safety answers. Any difference is a finding.
3. Every network call in all three apps and the server, against the list of allowed services above.
4. Secrets: Keychain on Mac, Credential Manager on Windows, whatever the phone app uses, server environment and files. Search the code and the whole git history of both repositories for anything committed by mistake.
5. Logs: Mac console and prints, Windows `thambi.log`, phone logs, server and nginx logs. Nothing a student said, typed, opened or photographed should appear.
6. Crash reports: test the scrubber on all platforms with realistic paths, emails, tokens and invite codes. The phone has no crash reporting yet; if added, it needs the same rules.
7. Files on disk: permissions, temporary files, leftover screenshots, caches, and backups (Time Machine, iCloud, Windows backup, Android auto-backup). Check what "Erase everything" and sign-out really remove on each platform, including on the server.
8. Screenshot protection: password apps, private browser windows, the never-capture list, the app in front while a password is typed. Check each, and check what Windows and the phone do.
9. The server database: what one row holds, whether any request body, question or answer is ever written, who can read it, backups and where they sit.
10. What each outside service keeps: retention settings at OpenRouter, the model providers and AssemblyAI, and what the policy tells students about it.
11. The owner's goal is that nothing leaves the device unless the student allows it. For each item in the data map, record whether a switch exists and whether the code blocks it when off. The build list for this, for a switch that stops Thambi seeing the screen, and for memory and speed work is in `LEFT-TO-BUILD.md`, which covers the Mac, Windows and the phone app together (sections 5 to 8, section 11 for the phone, section 12 for highlighting and animation, section 13 for cost).

## 3. Security tests (local copies, test accounts)

1. Untrusted text as instructions: text in a screenshot, PDF, slide, web page, friend's message or shared note that tries to steer the model into revealing other material, writing notes, saving memory, or handing over to computer control. Include hidden and tiny text in PDFs.
2. Hostile files in the library, on Mac and Windows: oversized, wrong extension, zip bombs, links pointing outside the folder, malformed PDFs and Office files, huge images.
3. Model output as input: malformed, oversized and nested point, mark, drawing, formula and note-link tags; anything that could reach a file path, a URL scheme or code.
4. Sign-in and sessions on the local server: expired and reused tokens, the Clerk checks (issuer, audience, authorised parties), the Windows loopback sign-in, invite codes guessed or reused.
5. One account reaching another's data, on every server route: messages, speech token, sync, devices, chat, sign-up, me.
6. Allowance and cost abuse: bypassing daily limits, oversized requests, model names outside the allowlist, many accounts from one invite, anything that could run up the owner's bill.
7. Phone pairing: the QR code and pairing flow, how long a code lives, whether it can be replayed or guessed, removing a device.
8. Friends: online (key exchange, safety code, what the relay can see, message flooding) and same-Wi-Fi (who can discover, join or send).
9. Local attacks by another app running as the same user: redirecting the server address, reading the data folder, faking Thambi's own key events, typing by voice into a password field.
10. Reminders: whether a notification can carry private text to a lock screen, and whether one account can trigger another's.
11. Dependencies and downloads: everything pinned and hash-checked (voice model, sherpa-onnx, Sentry, NuGet, pub, CocoaPods, Gradle, the server's packages); known vulnerabilities listed.
12. Release builds: entitlements, hardened runtime, signing; debug hooks, test servers and test keys absent from the Mac, Windows and Android release builds.
13. Server hardening: headers, error messages that reveal internals, rate limits per account and per address, the old Cloudflare tunnel still open, admin access.

## 4. Must-haves before launch

`thingsforproduction.md` is the launch list and stays the one place for it. This part checks it and adds what it lacks:

1. Every item in it confirmed done or still open, with nothing ticked on trust.
2. All high-severity findings from parts 0 to 3 fixed and re-tested.
3. Sign-in moved from the Clerk test instance to a production one.
4. Legal: publisher name, address and contacts filled in the policy and terms; the security contact in `SECURITY.md` is still a placeholder; policy and terms published on a web page; the same text in all three apps.
5. India's data protection law: notice, consent, a grievance contact, breach notification, a minimum age and what happens for students under 18. A lawyer should confirm this.
6. Delete my account and all synced data, working from each app and on the server.
7. Mac: Developer ID signing, notarisation, a signed download, and a way to ship fixes (there is no updater).
8. Windows: the app run and checked on a real PC, a signed installer.
9. Server: off-site backups that have been restored once as a test, alerts, a tested plan for when the AI provider or the server is down.
10. A support address and a way to report a problem from inside the app.
11. First run checked on a clean account on each platform, and a VoiceOver and keyboard-only pass.

## 5. Making it better, and start-up level

1. The first five minutes for a new student on each platform: every place they wait, get asked for a permission, or get stuck.
2. Numbers to track from the server's own counters, with no content: answer time, failure rate, cost per answer, active students, how many come back after a week.
3. Decide whether to add opt-in anonymous feature counts (level 2 in `PUBLIC-RELEASE.md` section 5). Without them there is no way to know which features are used.
4. Release process: the checks already run on every push (`.github/workflows/checks.yml`); the phone app is in them now; add the server, a staged roll-out and a way to roll back.
5. What a new visitor needs that does not exist yet: a website, a pricing page, a short demo, a status page.
6. Reliability with more students: results of the server load test, the single-server risk, and what to change at 1,000 and 10,000 students.
7. Search quality: a fixed set of questions per test subject, so answers from the library are measured after every change.

## 6. Cost

1. Real cost of each kind of request, from the server's records and the app's usage log: screenshot question, typed question, library question, kept-in-memory subject, drawing, quiz, lecture notes, page reading.
2. Prompt caching: how often the cache is actually hit, and what a miss costs.
3. The saving ideas already written down, each measured before it is kept: no screenshot when the question is not about the screen, cropping to the front window, the one-hour cache (`IMPROVEMENTS-NOW.md` section 5, `futureimplementations.md` part 2).
4. Model choice per question type, including what could be answered on the device for free.
5. Speech: the cloud service against on-device speech, in cost and accuracy.
6. Fixed costs each month: server, domain, Apple and Play developer accounts, Clerk, Sentry, Firebase, and when each free tier runs out.
7. Cost per student per month at the current allowance (50 questions and 25 pictures a day), and the price a paid plan needs to cover a free tier.

## 7. What students would pay for

A ranked list of 14 features and a list of 110 ideas already exist (`futureimplementations.md` part 3, `docs/IMPROVEMENTS.md`). This part does not start again:

1. Mark every item on those lists as shipped, built but switched off, or not built. Much is already built: quizzes, flashcards, exam plans, teach-back, lecture notes, friends, phone sync.
2. Sort features into free and paid. Free should be enough to form the habit; paid should be what costs money to run or saves the most time before an exam.
3. Candidates for the paid plan: higher daily limits and the stronger model, whole-subject memory, exam plans from past papers and mock exams, answers in marks format, lecture to notes and cards, sync across devices, shared decks for a class, Tamil and Hindi answers.
4. Pricing for Indian students: monthly price, an exam-season pass, a class or hostel group price. Compare with what similar tools charge.
5. How payment would work: UPI through a payment provider on Mac and Windows, and the Play Store's own billing rules for the phone app.
6. For the top five, a rough build effort and running cost each.

## Deliverables

- `REVIEW-FINDINGS.local.md` (git-ignored): every finding from parts 0 to 3, ordered by severity. Items move to `FIXES-TO-BE-MADE.md` once fixed or once they are not sensitive.
- `thingsforproduction.md`: updated with the additions from part 4.
- `PRODUCT-PLAN.local.md` (git-ignored, because it holds prices): parts 5 to 7, with the feature status table, the cost numbers and the pricing proposal.
- The stale documents from part 0 step 6 corrected.

## Suggested order of sittings

1. Part 0, then server and Mac for parts 1 to 3 (the largest risk).
2. Phone app and the Windows rules for parts 1 to 3.
3. Fix what the owner picks, re-test.
4. Parts 4 to 7.
5. The Windows app on a real PC, on the laptop.
