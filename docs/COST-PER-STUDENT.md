# What a student costs in a month

**These numbers are estimates.** They are worked out from the app's code and the public prices, not measured. Replace them with real ones as soon as a few students have used Thambi for a week: see "With real numbers" below.

## The short answer

- 10 questions a day cost about ₹27 a month with speech, about ₹10 without.
- **Speech costs more than the AI.** Turning one spoken question into text costs about ₹0.12, answering it about ₹0.03. Every second the microphone connection is open is paid for.
- The server rent comes on top. Fill it in with `--rent` and `--students`.

## The formula

```
one request  =  (new × input price  +  cached × cached price  +  written × write price  +  answer × output price) ÷ 1,000,000  ×  ₹94
one spoken question to text  =  seconds the connection is open ÷ 3600  ×  price of an hour  ×  ₹94
a month  =  30 × questions a day × (average request  +  spoken share × speech)  +  rent ÷ students
```

"New", "cached", "written" and "answer" are tokens. The instructions every question starts with are written once and then read from the cache for a tenth of the price, until nobody has asked for 5 minutes.

## The prices

| What | Price | Checked on |
|---|---|---|
| Haiku 5.5, a million tokens (the server's `pricing.js`) | new $0.10, cached $0.01, written $0.125, answer $0.50 | 2026-11-25 |
| AssemblyAI live transcription, an hour of open connection ([price list](https://www.assemblyai.com/pricing)) | $0.45 for the Pro model, $0.30 for AssemblyAI-STT-3.7-Realtime | 2026-12-25 |
| A dollar | ₹94, the same as in the app | |
| Server rent | fill in | |

The app asks AssemblyAI for `u3-rt-pro`. The price list no longer shows that name. The table uses the $0.45 of the Pro model that is listed; the first bill shows whether that is right.

## Three students

<!-- What scripts/cost-per-student.mjs prints. Tests/measure/cost.test.mjs checks that it still does. -->
<!-- table -->
| One request | Share | New | Cached | Written | Answer | Cost |
|---|---:|---:|---:|---:|---:|---:|
| Spoken, about the screen | 50% | 1550 | 2550 | 850 | 120 | ₹0.033 |
| Typed, from your materials | 30% | 2000 | 0 | 0 | 350 | ₹0.035 |
| A 10-mark answer | 4% | 2100 | 0 | 0 | 900 | ₹0.062 |
| A quiz of five questions | 6% | 2000 | 0 | 0 | 500 | ₹0.042 |
| Checking an answer | 10% | 500 | 0 | 0 | 80 | ₹0.008 |
| **On average** |  |  |  |  |  | **₹0.033** |

Turning one spoken question into text: ₹0.118 (10 seconds at $0.45 an hour).

| Questions a day | Month without speech | Month with speech | Share of the server rent | All together |
|---|---:|---:|---:|---:|
| 10 | ₹10 | **₹27** | fill in | fill in |
| 25 | ₹25 | **₹69** | fill in | fill in |
| 50 | ₹49 | **₹137** | fill in | fill in |
<!-- /table -->

The months are rounded to whole rupees. Half of the questions are spoken in this mix. A student who only types costs what the column without speech says, and so does one on a Mac who turns on "Hear questions on this Mac" in the settings.

With AssemblyAI-STT-3.7-Realtime instead of the Pro model, the month with speech would be about ₹22, ₹54 and ₹108. How well it hears technical words and Indian English has to be tried first.

## Where the token numbers come from

Four characters are counted as one token. Tamil and Hindi need more.

| Request | New | Cached or written | Answer |
|---|---|---|---|
| Spoken, about the screen | one picture of 1152 × 720 (about 1,090), the question, three earlier questions with shortened answers. In a quick conversation the AI service keeps the earlier part too, which makes it cheaper than counted here | 13,600 characters of instructions, about 3,400. One question in four comes after a pause and writes them. They are the same for every student, so with many students at once fewer questions do | about 90 spoken words |
| Typed, from your materials | up to 4,800 characters of passages, the rules, two earlier questions | nothing: the passages change with every question | about 250 words |
| A 10-mark answer | the same | nothing | 400 to 600 words, with headings and lists |
| A quiz of five questions | seven passages and the rules | nothing | five questions with answers |
| Checking an answer | the question, both answers, the passage | nothing | two or three sentences |

The shares of the five kinds are a guess. Not in the table, because few students use them every day: a spoken question that also brings passages from the materials (up to ₹0.012 more), a drawing (up to ₹0.015 more), and a subject kept in memory (about ₹0.28 for the first question of an hour, see the README).

## What limits the cost

- A student has 50 questions and 25 pictures a day, and at most $0.05 a day for the AI. That is ₹141 a month at the very most, without speech.
- All students together share one budget a day for the AI, set on the server (`GLOBAL_DAILY_USD`). Its size is not written here, because this repository is public. Budget ÷ ₹0.033 is about how many questions a day it carries.
- One spoken question can keep the speech connection open for 90 seconds at most.

## The price of a paid plan

```
price  ≥  (month of a paying student  +  free students for each paying one × month of a free student  +  rent ÷ paying students)  ÷  (1 − fee of the payment service − tax)
```

## With real numbers

The admin page of the server has a file with what was really asked and what it cost, without any student in it (`/kinds.csv`). Save it, then:

```
node scripts/cost-per-student.mjs --usage thambi-kinds.csv --rent 500 --students 20
```

`500` and `20` are only examples. `--speech-seconds` takes the real length of a spoken question (AssemblyAI's own usage page divided by the number of spoken questions), `--speech-price` another price, and `--pricing` the server's `pricing.js` when its prices have changed.
