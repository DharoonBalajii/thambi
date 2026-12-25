# Improvements that could be made now

Written 1 December 2026, after the welcome window and the cloud-only change. This is the engineering and release list. The feature brainstorm (110 study ideas) stays in [IMPROVEMENTS.md](IMPROVEMENTS.md).

Each item says why it matters and roughly how big it is (S small, M medium, L large). Items that cost money, need a paid account or install software system-wide are marked **(ask)**.

The load test plan for Thambi Cloud is kept with the server code, outside this public repository, because it names the server.

**Done on 6 December 2026:** #1 (per-token limits in the nginx file, ready for when a domain is enabled), #11 (nightly database copy; the last 3 are kept, 14 before release), #13 (invite codes: `thambi-admin invite`, sign-up in the panel), #19 (SECURITY.md), #20 to #22 (docs), #23 to #25 (password fields and private windows, never-capture list, erase everything), #29 for online friends (safety code), and online friends chat with online status through the server. The SSH tunnel to the server now starts at login on the developer's Mac. Still open in those areas: Safari private windows, encrypting saved conversations beyond FileVault, and HTTPS on a domain (#3).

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
| 17 | ~~**Bundle or replace the Python voice server**~~ | Done: the voice runs inside the app (Pocket TTS through sherpa-onnx) and downloads itself once. | L |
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
| 26 | **Done: strip hidden text and tiny fonts when importing PDFs** | A poisoned PDF can hide instructions for the AI. | M |
| 27 | **Turn on the App Sandbox**, with only the entitlements needed | Limits what a bug could reach. Needs checking against pointing, screen capture and the voice server. | L |
| 28 | **Done: encrypt friends' messages at rest** with a Keychain key | A stolen Mac without FileVault would show them. | M |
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
- Anatomically accurate 3D models from openly licensed sources (candidates in section 9; nothing downloaded yet).
- Friends between a Mac and a PC.
- Built but not shipped (see `futureimplementations.md`): Do it for me, answers on this Mac.

## 9. Brainstorm, 6 December 2026: faster, cheaper, more useful

Added since section 8: **Draw while talking** (hold the talk keys and drag to circle or underline; the mark goes into the screenshot and the prompt) and six more code-built models (pendulum, transverse wave, gears, bar magnet, flower, lungs).

### Faster answers

| # | Idea | Why | Size |
|---|---|---|---|
| 38 | **Start speaking the first sentence while the rest streams in** | Today the voice waits for the whole answer. The answer already streams and speech is already split by sentence, so the first sound could come 1 to 3 seconds sooner. Tags such as [POINT] and [DRAW] must be complete before the sentence that uses them is spoken. | M |
| 39 | **Take the screenshot when the keys go down, not when they come up** | The screen is captured after you stop talking, then sent. Capturing at the start overlaps it with speaking. Student marks are drawn on afterwards, so they still show. | S |
| 40 | **Only capture the screens that matter** | Every screen is captured and sent. The cursor's screen plus any screen with a student mark is enough in most questions. Saves capture time and image tokens on two-screen setups. | S |
| 41 | **Crop to the student's mark** | When there is a loop, send the loop's area at full detail and the rest of the screen small. Small text inside the mark gets read better, and the image costs less. | M |
| 42 | **Warm the voice and the connection at key down** | The TLS warm-up and neural voice warm-up exist; firing them on key down as well as at launch avoids a cold start after a long idle. | S |
| 43 | **Speak short answers from Apple's on-device model when offline or when asked** | The local answer path exists. A quick classifier (keywords first) could send "what's 12 times 8" or "define osmosis" there for free and in under a second. | M |
| 44 | **Cache retrieval for repeated questions** | Students ask the same thing a few times while revising. Keep the last 50 question embeddings and their passages for a session. | S |

### Cheaper

| # | Idea | Why | Size |
|---|---|---|---|
| 45 | **No screenshot when the words don't point at the screen** (same as 30) | "What is a mitochondrion" needs no image. A keyword test (this, here, that, on screen, slide, error) plus "a mark was drawn" decides. | M |
| 46 | **Grey-scale, lower-quality JPEG for text-heavy screens** | Slides and PDFs read fine at quality 0.5. Measure token and accuracy change first. | S |
| 47 | **Count today's questions in the panel** | The server already sends questions and pictures left; showing "38 left today" stops surprise at the cap. | S |

### More useful

| # | Idea | Why | Size |
|---|---|---|---|
| 48 | **Arrows and boxes, not just free lines** | Hold Shift while dragging to draw a straight arrow ("from here to here") or a box. The rules already know a loop from an underline. | S |
| 49 | **Number the marks** | "Compare 1 and 2": each stroke gets a small number on the overlay and in the prompt. | S |
| 50 | **Undo the last mark** | Press Escape (or Z) while holding the keys to drop the last stroke. | S |
| 51 | **Marks on a 3D model** | Circle a part of a ready-made model in the drawing box and ask "what does this do?"; the nearest part's name is added to the prompt. | M |
| 52 | **Step-through for models** | "Next" and "back" keys that reveal parts one at a time, so a model can be used as a quick revision quiz ("name this part"). | M |
| 53 | **More code-built models** | Candidates that need no download: the ear, a kidney (nephron), a leaf in section, a convex lens with rays, an electric circuit, the water cycle, a chloroplast, a bacterium, a pulley, a lever, a block on an incline, a projectile path. | M each |

### Openly licensed 3D models (download only after a yes)

The app already opens `.usdz`, `.obj`, `.stl` and `.ply` files up to 80 MB. Sources worth checking, each to be read for its licence before anything is bundled:

| Source | Licence | Good for | Note |
|---|---|---|---|
| NASA 3D Resources (github.com/nasa/NASA-3D-Resources) | Free use; NASA asks not to imply endorsement | Planets, the Moon, spacecraft | Files are large; pick a few and shrink them |
| Smithsonian 3D Digitization (3d.si.edu), items marked CC0 | CC0 | Fossils, skulls, historic objects | Only the CC0 items, checked one by one |
| PubChem 3D conformers | Public domain (US government work) | Any molecule by name | Could be fetched on request instead of bundled; sends only the molecule name |
| BodyParts3D | CC BY-SA 2.1 Japan | Real anatomy (organs, bones) | Share-alike: the models and changes to them must stay under the same licence and be credited. Fine for an open repo, but needs a credit line in Legal |
