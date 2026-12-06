# Improvements that could be made now

Written 1 December 2026, after the welcome window and the cloud-only change. This is the engineering and release list. The feature brainstorm (110 study ideas) stays in [IMPROVEMENTS.md](IMPROVEMENTS.md).

Each item says why it matters and roughly how big it is (S small, M medium, L large). Items that cost money, need a paid account or install software system-wide are marked **(ask)**.

The load test plan for Thambi Cloud is kept with the server code, outside this public repository, because it names the server.

## 1. Before more students get tokens (Thambi Cloud)

| # | Improvement | Why | Size |
|---|---|---|---|
| 1 | **Rate-limit by token, not by address, in nginx** | The nginx site allows 30 requests a minute per IP address. A college hostel or campus Wi-Fi often shares one public address, so 30 questions a minute would be the limit for everyone there. The proxy already limits each token (12 a minute, 2 at once); nginx should only throttle failed sign-ins and floods. | S |
| 2 | ~~Decide the daily budget~~ **Done 2 December 2026** | Each student now gets 50 questions and 25 pictures (screenshots or PDF pages) a day, at most 4 in one question, and answers that fail on the server's side don't count. The total stays at $0.50 a day; 50 questions cost a student about $0.03, so that covers about 16 students using all of theirs. Raising it costs money **(ask)**. | S |
| 3 | **Domain, HTTPS and a built-in server address** **(ask)** | Students type the server address by hand today, and the app only accepts https (except to this Mac). Once the server has a domain and a certificate, set `ThambiCloud.builtInServer` and the Server field disappears. Blocked on the domain. | S once the domain exists |
| 4 | **Keep today's totals in memory** | Every question runs two SQL sums over today's usage rows (the student's and everyone's). It is fast now, but the work grows with every answer of the day. A running total, rebuilt from the database at start, removes both queries. | S |
| 5 | ~~Lower the request size limit~~ **Done 2 December 2026** | Requests are limited to 3 MB. Each upload is let go as soon as the AI has it, so 100 large uploads at once peaked at 280 MB instead of 918 MB, and the service's cap is now 600 MB. When memory is busy a request waits up to 10 seconds instead of failing. | S |
| 6 | **A token check that costs nothing** | The welcome window and panel save the token without trying it, so a typo shows up only at the first question. `GET /v1/me` already exists and makes no AI call: a "Check" button could say "Connected as Asha, 28 questions left today". | S |
| 7 | **Show the student's allowance** (partly done) | The panel shows "12 questions and 4 pictures left today" from the last answer, and limits are spoken in their own words. When pictures run out, spoken questions are answered without the screenshot and say so. Still open: the Usage page, and showing the numbers before the day's first question via `/v1/me`. | S |
| 8 | **Health check that checks something** | `/healthz` returns ok even with no AI key or a broken database. It should report the key, the database and the budget left, so the VPS monitor catches a dead service before students do. | S |
| 9 | **Simple live counters** | Requests, answers in progress, errors by kind and time to first word, kept in memory and readable only on the server. Needed to read the load test and to watch real use. | S |
| 10 | **Fall back to the other model once** **(ask)** | When OpenRouter refuses one model (rate limit or outage), try the other once instead of failing. Costs a little more on bad days. | M |
| 11 | **Back up the counts database** | Losing it resets everyone's daily use and loses the cost history. A nightly copy is enough. | S |
| 12 | **Thambi Cloud on Windows** | The Windows app still uses the student's own OpenRouter key. | M |
| 13 | **Self-serve sign-up** | Tokens are handed out by hand with `thambi-admin`. Later: an email link or Sign in with Apple, following the no-content design in `PUBLIC-RELEASE.md` section 4. | L |

## 2. Getting the app to the public

| # | Improvement | Why | Size |
|---|---|---|---|
| 14 | **Developer ID signing and notarization** **(ask)** | Needs the paid Apple Developer Program. Without it every new user sees "cannot be opened". | M |
| 15 | **Signed updates (Sparkle)** | There is no way to ship a fix to installed copies. It adds one network call, so the privacy policy changes first. | M |
| 16 | **A signed DMG on GitHub Releases**, with a checksum | The normal way people install a Mac app. | S |
| 17 | **Bundle or replace the Python voice server** | The local voice needs a Python setup that students will not do. Bundle it, or fall back to Apple's built-in voices in the public build. | L |
| 18 | **Fill in the legal placeholders and get a review** **(ask)** | Publisher name, address and contacts in `Legal/PRIVACY.md` and `TERMS.md`; a lawyer should read both. | S, plus review |
| 19 | **SECURITY.md** | Somewhere to report a hole, with a response time. | S |

## 3. Docs that no longer match the app

| # | Improvement | Why | Size |
|---|---|---|---|
| 20 | **README** | Still says Sonnet answers hard questions at ₹0.7 to 1.4. On Thambi Cloud, DeepSeek takes that place at about Haiku's price. The cost table and the file list (`ThambiModelRouter`) need updating. | S |
| 21 | **ROADMAP.md** | Its rules still say "No accounts, no Thambi server", and "Haiku by default, Sonnet for hard questions". | S |
| 22 | **PUBLIC-RELEASE.md** | Still recommends bring-your-own-key plus on-device answers, which the Mac app no longer offers. It says the policy is at version 2 (it is version 4) and describes a three-step first run (the welcome window has six). | S |

## 4. Privacy and safety (from the threat model)

| # | Improvement | Why | Size |
|---|---|---|---|
| 23 | **Skip the screenshot when a password field or private window is in front** | A spoken question during a bank or password page would send that page. | M |
| 24 | **"Never capture these apps" list** | Same reason, chosen by the student. | S |
| 25 | **"Erase everything"** | "Shut down and remove access" clears keys and permissions but leaves the data folder. | S |
| 26 | **Strip hidden text and tiny fonts when importing PDFs** | A poisoned PDF can hide instructions for the AI. | M |
| 27 | **Turn on the App Sandbox**, with only the entitlements needed | Limits what a bug could reach. Needs checking against pointing, screen capture and the voice server. | L |
| 28 | **Encrypt friends' messages at rest** with a Keychain key | A stolen Mac without FileVault would show them. | M |
| 29 | **A verification code when adding a friend** | The first pairing is still trust on first use. | M |

## 5. Cost (measure each before keeping it)

| # | Improvement | Expected saving | Size |
|---|---|---|---|
| 30 | **No screenshot when the question is not about the screen** | About 60% of a spoken question's fresh input | M |
| 31 | **Crop the screenshot to the front window** | 30 to 70% of image tokens when the window is small | M |
| 32 | **One-hour cache for the instructions**, if OpenRouter passes it through for Haiku | Avoids a cache rewrite after 5 idle minutes | S |

## 6. Checks nobody has done yet

| # | Check | Why |
|---|---|---|
| 33 | **Load test Thambi Cloud** | Nobody knows how many students it can serve at once. The plan is written; see the note at the top. |
| 34 | **Welcome window on a fresh macOS account** | The real permission prompts and the Screen Recording restart were never clicked through. |
| 35 | **VoiceOver and keyboard-only pass** | Labels exist, but no one has used the window, panel and welcome window with VoiceOver. |
| 36 | **Windows app on a real PC** | `windows/WINDOWS-CHECKLIST.md` has never been run. |
| 37 | **Retrieval quality check** | A fixed set of known questions per test subject, run after each change, so search quality is measured, not guessed. |

## 7. Smaller polish

- During the 0.32-second page change, the page that is leaving can still be clicked (from the onboarding review).
- The welcome window does not offer "Find App" for Accessibility, which the panel does for builds macOS fails to list.
- The study window opens at the same moment as the buddy's first greeting after Start Thambi; it could wait until the greeting ends.

## 8. Features still open on the roadmap

- Google Workspace (needs a Google OAuth client from the publisher).
- Anatomically accurate 3D models from openly licensed sources.
- Friends between a Mac and a PC.
- Built but not shipped (see `futureimplementations.md`): Do it for me, answers on this Mac.
