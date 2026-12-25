# Releasing Thambi to the public: architecture, privacy and threats

Written 17 November 2026, brought up to date 25 December 2026. This is the plan; the "Status" columns say what is already true in the code.

## 1. The one decision everything hangs on

Decided: **every answer goes through Thambi Cloud.** Students sign in with a Thambi account, the server holds the provider key, checks a daily allowance and passes the request on. That is the only way in on the Mac, Windows and the phone. Bringing your own key was removed, because most students will never create an account with an AI provider. Answers from a model on the computer are built and switched off (`ThambiFeatures.answersOnThisMac`).

What that decision costs, and what it asks for:

- **The bill is the operator's.** Every limit on the server (questions, pictures, money per student and for everyone) is what stands between a mistake and a large bill.
- **The operator handles other people's data.** The server must keep nothing a student asked, showed or was answered (section 4), and the law asks for things a serverless app would not need (section 6).
- **Privacy is a promise, not a fact.** So the promise is checked: the tests look at what the server stores and logs, and the policy says who sees what on the way.

## 2. Getting it onto anyone's Mac

1. **Apple Developer Program** (paid, yearly). Needed for a Developer ID certificate. Without it every user sees "cannot be opened".
2. **Sign with Developer ID, hardened runtime on, then notarize** with `notarytool` and staple the ticket. Notarization is Apple scanning the build for malware; it is what lets Gatekeeper open it.
3. **Ship a signed DMG** from a GitHub Release, with a SHA-256 checksum on the release page. `scripts/make-dmg.sh` builds the image and its checksum (signing and notarizing come first).
4. **Not the Mac App Store** for now: it requires the App Sandbox, and pointing, typing for you and screen reading do not work well inside it.
5. **Updates:** Sparkle with EdDSA-signed updates served over HTTPS from GitHub Releases. This is a new network call ("is there a new version?"), so the privacy policy must say so first. It sends no personal data.
6. **The voice engine:** done. Pocket TTS runs inside the app through sherpa-onnx; the model (98 MB) downloads on first run from the sherpa-onnx GitHub releases, checked against a pinned SHA-256, and the privacy policy says so.
7. **First run:** the consent screen, then the welcome window: sign in, permissions, try a question, add materials (built on the Mac).

## 3. Threat model

What could go wrong, what stops it, and whether that is in place.

| # | Threat | Protection | Status |
|---|---|---|---|
| 1 | API keys stolen from disk | Keys only in the Keychain, this-device-only, never in files or logs | Done |
| 2 | Another macOS account reads notes or messages | Data folder 700, files 600, set at every launch | Done (today) |
| 3 | Stolen or lost Mac | FileVault encrypts the disk; policy tells users to turn it on | Partly. Saved conversations and friends' messages are sealed with a key in the Keychain (on Windows, one only that Windows account can open). Notes, cards and materials are ordinary files and rely on FileVault or BitLocker |
| 4 | Traffic read on public Wi-Fi | TLS to Thambi Cloud and AssemblyAI; friends' sessions encrypted | Done. To do: certificate pinning for the two hosts |
| 5 | A web page talks to the local voice server | There is no voice server any more: the voice runs inside the app | Done |
| 6 | Poisoned PDF tells the AI what to do (prompt injection) | Sources are marked as reading material, never instructions; citations are checked against the list | Done. Hidden and tiny text is left out when a PDF is added |
| 7 | Poisoned material makes "Do it for me" act | Not shipped in the first release; when it ships it is off by default, asks before each step, and always asks for Send, Delete and Pay | Done |
| 8 | A stranger on the Wi-Fi pretends to be a friend | Friends must show a shared secret agreed at pairing; unknown peers can only send a request | Online friends: done (a key pair per Mac and a 12-digit safety code). Same Wi-Fi: still trust on first use |
| 9 | A friend's Mac floods or sends huge data | 600 KB packet cap, text and card caps, 40 messages a minute, 10 pending requests | Done (today) |
| 10 | A shared drawing or note runs code | Drawings are parsed by a fixed grammar and drawn locally; notes are text; nothing is executed | Done |
| 11 | Malicious archive in a .pptx (zip bomb) | Entry size capped at 8 MB, file size at 30 MB, page and passage caps | Done |
| 12 | Screenshot captures a password or bank page | Screenshot only when a question is asked about the screen | Done: password apps, private windows of Firefox, Chrome, Edge and Brave, a never-capture list, and the app in front while a password field is used are left out. Safari's private windows are left out too once Thambi has the Accessibility permission (still to be tried with a real window). "Thambi can see my screen" switches all of it off |
| 13 | Tampered download or update | Developer ID signature, notarization, signed updates | To do (section 2) |
| 14 | Compromised dependency | Apple frameworks plus sherpa-onnx and ONNX Runtime, pinned by SHA-256 in `scripts/fetch-sherpa-onnx.sh`; models pinned by SHA-256 | Partly. Every part and version is listed in `docs/DEPENDENCIES.md` (`scripts/list-dependencies.py`). To do: the lock files with checksums that the first Windows build writes, and the list attached to each release |
| 15 | Debug hooks left in a release | Release audit checks no debug strings and no keys in the binary | Done (run before every install) |
| 16 | Runaway cost on the operator's key | Output caps, history shortened, daily limits per student and for everyone on the server | Partly. To do: a spending limit on the provider key itself, as a second net |
| 17 | The AI provider keeps the data | The server asks for providers that do not keep or train on prompts; the policy says so | Disclosed. To do: confirm the retention setting on the operator's account |
| 18 | Whole-app compromise through a bug | Hardened runtime | Partly. To do: turn on the App Sandbox with only the entitlements needed |
| 19 | Someone finds a hole and has nowhere to report it | SECURITY.md | Done (contact still a placeholder) |
| 20 | Data left behind after uninstall | "Shut down and remove access" clears keys and permissions | Done: Privacy > Erase everything (data folder, settings, Keychain, server chat profile) |

## 4. Thambi Cloud

The rule it is built on: a leak of the whole database reveals almost nothing.

- **Accounts:** Clerk handles sign-in, so the server never sees a password. The server stores a username, Clerk's user id, hashed access tokens, limits and counters.
- **AI proxy:** a stateless service that checks the session, checks the allowance, forwards the request asking for providers that do not keep or train on prompts (`data_collection: deny`), streams the answer back, and writes one row: user id, time, model, token counts, cost. **Never the question, the passages, the screenshot or the answer.** Request bodies are excluded from logs, traces and error reports at the framework level.
- **Friends relay (built, December 2026):** each Mac makes a key pair; friends add each other by friend code. Text messages are sealed on the sender's Mac for the friend's key (end to end) and the server keeps the sealed box only until the friend's Mac acknowledges it, at most 7 days. The server sees "online" and "last seen" only, and students can hide that. Sharing notes and cards online is not built yet (text only, by request).
- **The app's seam is ready:** `StudySocialTransport` is the only piece that changes; `NearbyTransport` stays as the offline path.
- **Hosting:** today one VPS with nginx and one SQLite file. For a larger service: a managed database with encryption at rest, row-level security per user, secrets in a secret manager, least-privilege service roles, rate limits per account and per IP, a web application firewall, dependency scanning in CI, backups encrypted and tested, an India or EU region stated in the policy.
- **How students reach it:** `https://api.dhelix.site`, built into every app and reached through Cloudflare, in front of nginx with per-token and per-address limits. Cloudflare reads the traffic on the way (the privacy policy says so). The older quick tunnel should be switched off.
- **Admin access:** single sign-on with a hardware key or passkey, no shared admin password, every admin action written to an append-only audit log, and no admin screen that can show a user's content, because the server never has it.
- **Deletion:** "Delete my account" removes the row and counters within the stated period, automatically.

## 5. Admin statistics without breaking the privacy promise

"Stats of everyone and everything" and "your data never leaves your Mac" cannot both be literally true. What an admin legitimately needs is the shape of usage, not the contents. Three levels, in order of how much they ask of the user:

1. **Counts on the server (today).** One row per answer: which account, when, which model, how many tokens, what it cost, whether it worked. Needed for the limits and the bill; never what was asked. Crash reports (type and place in the code) go to Sentry while the student leaves them on.
2. **Opt-in anonymous counts of features (not built).** Off by default. Once a day the app sends a few numbers: app version, macOS major version, and how many times each feature was used (questions, quizzes, cards reviewed, focus minutes rounded to 15). No account, no device id, no IP stored, no subject names, no text. The server adds them into daily totals and discards the rows. The dashboard shows only totals, and hides any group smaller than 20 people.
3. **From the counts of level 1:** active users, answers per day, tokens, cost, error rates, how many come back after a week. Enough for billing and for spotting abuse. Still no content.

The admin dashboard under level 2 or 3 would show: installs and active users by day and week, feature adoption, answers and cost per day, error and latency rates, retention curves, version spread. It would never show: questions, notes, materials, messages, screenshots, subject names, friend lists.

**The rule:** the policy changes first, the app shows the new version, and collection stays off until the person agrees. The current policy already commits to this.

## 6. Legal checklist before going public

- Fill in the publisher name, address and contact in `leanring-buddy/Legal/PRIVACY.md` and `TERMS.md`, and have a lawyer review both. They are drafts. `ThambiPrivacy.currentVersion` must rise with every change people need to see, so the app asks again.
- Windows: Windows' own speech recognition sends audio to Microsoft, and Friends broadcasts a small "I'm here" packet on the local network while on. Both are in the policy; keep them there.
- India's Digital Personal Data Protection Act: running Thambi Cloud makes the operator a data fiduciary: notice, consent, a grievance contact, breach notification, and verifiable parental consent under 18. Decide the minimum age.
- Thambi's own code is all rights reserved (LICENSE). Keep the upstream MIT notice in `leanring-buddy/Legal/THIRD-PARTY-NOTICES.md`, which ships inside the Mac app, and ship the same file with the Windows app. The interface uses only Apple system fonts (SF Pro, SF Mono), so there is no font licence to ship.
- The code is source-available, not open source: a public repository lets people read it, not reuse it.
- Publish the policy and terms on a web page too; app stores and universities ask for a link.
