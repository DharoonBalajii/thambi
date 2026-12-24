# What syncs between the computer and the phone, and how it is written

One written format for the Mac app, the Windows app, the phone app and the server. When it changes, it changes here first, then in all four, each with a test against the same files in `Tests/fixtures/sync/`.

| Kind | What it is | Written by | Read by |
|---|---|---|---|
| `exam` | one exam: subject, date, times, venue, reminders, syllabus | phone, computer | phone, server (to time reminders) |
| `document` | one note, as Markdown | phone, computer | phone, computer |
| `reading_pos` | where the student stopped reading a note | phone | phone |
| `card` | one flashcard with its schedule | phone, computer | phone, computer |
| `plan` | one exam plan: units, days and tasks | computer | phone |
| `tick` | one plan task ticked or unticked | phone, computer | phone, computer |
| `day` | reviews and focus minutes of one day on one device | phone, computer | phone, computer |
| `scan_page` | one photographed page on its way to the library | phone | computer |

Nothing syncs from the computer until the student turns on "Send to my phone" in Connect phone. It is off by default and explained the first time.

## Rules for every item

- **id**: 1 to 64 of `A-Z a-z 0-9 _ -`. Ids that are UUIDs are written in lower case.
- **updated_at**: when the student made the change, on that device's clock, not when it was sent. UTC, exactly three decimals and a `Z`: `2026-12-24T10:04:31.123Z`. Compare times as milliseconds, never as text. A change is always later than the copy it replaces, also on a device whose clock is behind: then it is one millisecond later. `stamps.json`.
- **The later change wins**, whichever arrives first. At the very same millisecond the copy already on the server stays. `merge.json`.
- **body** is JSON text, except for `document`, which is Markdown. Readers ignore fields they do not know, and ignore a whole item whose body does not fit the rules below. They never crash on it and never show an error for it. `items.json`.
- **deleted** items keep their id and time with no body for 30 days, so every device hears about it.
- At most 256 KB for one body, 20 MB for one student (compressed), 200 items and 1.5 MB in one push. What is refused because the space is full stays on its device and goes again when something was deleted.
- Lengths are counted in 16-bit units, as JavaScript, C# and Dart count them. A text that is cut is never cut in the middle of an emoji.
- Every body is written the same way each time: the fields in the order shown here (in an exam any order will do), no spaces, numbers with at most six decimals and no zeros at the end, optional fields left out when there is nothing in them. So a hash of the text tells whether something changed.

## `exam`

`{"subject":"DBMS","date":"2027-01-10","code":"CS301","start":"10:00","end":"13:00","venue":"Hall A","notes":"…","reminders":["d7","d1"],"time_zone":"Asia/Kolkata","topics":[{"text":"ER model","done":true}]}`

- id: any id. No `v`: exams are older than the other kinds.
- `subject` 1 to 80 characters and a real `date`. Everything else is optional, and the server reads and tidies an exam because it times the reminders from it.
- `topics` is the syllabus the student ticks off: at most 60, each `{"text": string, "done": bool}` with a text of at most 120 characters. Later topics and longer text are cut. A topic with no text is left out, `done` is false unless it is `true`, and a syllabus that is not a list counts as none: it never costs the student the exam. Left out when empty. `items.json` (`topics` there is what a reader keeps).

## `card`

`{"v":1,"front":"…","back":"…","subject":"DBMS","source":"Unit 2 notes, page 4","origin":"material","created":"…","state":"review","stability":3.7145,"difficulty":5.1618,"due":"…","last_review":"…","reviews":1,"lapses":0}`

- id: the card's UUID.
- `front` 1 to 2,000 characters, `back` 1 to 4,000, `subject` up to 80 (may be empty), `source` up to 160 and optional.
- `origin`: `material`, `quiz`, `note` or `typed`. `state`: `new`, `learning`, `review` or `relearning`.
- `stability` 0 to 40,000. `difficulty` 0 to 10. `reviews` and `lapses` whole numbers from 0 to 100,000.
- `last_review` is left out until the first review.
- The schedule is worked out on the device where the card is reviewed (FSRS-4.5, `card-schedule.json`). `updated_at` is the time of the review or the edit. When a card is reviewed on two devices before they meet, the later review counts.

## `plan`

`{"v":1,"subject":"DBMS","exam_date":"2027-01-10","units":["Unit 1 ER model"],"days":[{"day":"2026-12-24","tasks":[{"kind":"learn","unit":"Unit 1 ER model"}]}],"questions":[{"text":"…","asked":4,"years":["2022"],"marks":16,"unit":"…","topic":"…"}]}`

- id: the plan's UUID. Up to 20 units of up to 80 characters, 400 days, 12 tasks a day, 60 questions of up to 900 characters.
- Task `kind`: `learn`, `revise`, `papers` or `fullRevision`. `unit` is left out for the last two.
- Only the computer writes plans. The phone only ticks tasks.

## `tick`

`{"v":1,"plan":"<plan id>","task":"2026-12-24|learn|Unit 1 ER model","done":true}`

- `task` is `<day>|<kind>|<unit>`, with an empty last part when the task has no unit.
- id: `t-` and the first 40 hex characters of SHA-256 of `<plan id>|<task>` in UTF-8. `ticks.json`.
- Taking a tick back writes `"done":false`. It is not a deletion, so an old tick from a phone that was off for a month cannot come back.
- The same task ticked on one device and unticked on another: the later one counts.

## `day`

`{"v":1,"day":"2026-12-24","device":"k3v9x2ab","reviews":12,"minutes":25}`

- `device` is 8 random lower-case letters and digits made once on each device. It names nothing.
- id: `d-20261224-k3v9x2ab`. A device writes only its own rows, so two devices never overwrite each other. The total of a day is the sum over devices. `days.json`.
- `day` is the calendar day where the student was. `reviews` 0 to 100,000, `minutes` 0 to 1,440.

## `scan_page`

`{"v":1,"scan":"<32 hex>","page":1,"pages":3,"title":"Unit 3 notes","subject":"DBMS","type":"image/jpeg","data":"<base64>"}`

- id: `<scan>-<page as two digits>`. 1 to 30 pages. `title` 1 to 80 characters, `subject` optional.
- The phone shrinks each page so the whole body stays under 256 KB, and strips the place and camera details from the picture.
- The computer waits until every page is there, puts them into the library as one PDF, then deletes the pages from the server. Pages nobody collects are deleted by the server after 14 days.

## `document`

- Markdown. A note on the computer is a file whose name is its title. A note that does not start with a heading gets its title as one on the way out, and that heading is taken off again on the way back when it still equals the title. `notes.json`.
- When a note was changed on both sides since they last met, the later one keeps the name and the other is kept beside it as a copy. A note's text is never thrown away. For this the computer fetches before it sends a note that both sides had.
- A note deleted on the phone goes to the Trash or Recycle Bin on the computer. A note deleted on the computer but written in on the phone since they last met comes back.
- A file that is called like its heading is renamed when the heading changes on the phone; any other file keeps its name.

## `exam` made from a plan

The computer writes one exam for each plan: id `plan-<plan id>`, with the subject and the date. It changes only those two fields, so a time, a venue or a syllabus added on the phone stays. An exam that the student moved or deleted on the phone stays that way until its plan changes on the computer. When the plan is deleted its exam goes too, unless something was added to it on the phone.

## Server

- `GET /v1/sync?since=<rev>` gives `{ rev, more, epoch, used_bytes, limit_bytes, items }`.
- `POST /v1/sync { epoch?, items }` gives `{ rev, epoch, results }`. A `stale` result carries `current`, the server's copy, so the device can take it at once.
- `epoch` starts at 1 and goes up when the student deletes their synced data. A device that sends an old `epoch` gets 409 and stores nothing: it clears its own copy (phone; what was written there and never sent stays) or turns sending off (computer), then starts again from the new number. A device that only fetches sees the new number in the answer and does the same.
- `DELETE /v1/sync` deletes everything synced for this student and raises `epoch`.
- `DELETE /v1/account { "confirm": "delete my account" }` deletes the account and everything kept with it.

## What a computer decides

`SyncPlanner` on the Mac and on Windows decides what is sent and what is done with what comes back, both tested step by step with `planner.json`. The computer does not note edits: it keeps, for every item, the hash of the text both sides had last (`Sync/state.json`). Without such a hash nothing is ever deleted, on either side.
