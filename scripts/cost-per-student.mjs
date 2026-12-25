#!/usr/bin/env node
// What a student costs in a month, as the tables in docs/COST-PER-STUDENT.md. Reads files and
// prints; it sends nothing and changes nothing. Node only, no packages.
//
//   node scripts/cost-per-student.mjs                          from the estimates below
//   node scripts/cost-per-student.mjs --usage thambi-kinds.csv from what the server really counted
//                                                              (admin page, /kinds.csv)
//   --pricing <the server's pricing.js>   its prices instead of the copy below
//   --speech-price 0.30   dollars for an hour of speech         --speech-seconds 10   for one question
//   --rent 500 --students 20   the server's rent in rupees a month, shared by so many students
//   --rupees 94           for a dollar
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

/** Dollars for a million tokens, copied from the server's pricing.js. */
export const HAIKU = { checkedOn: '2026-11-25', input: 0.10, cached: 0.01, cacheWrite: 0.125, output: 0.50 };

/** AssemblyAI, live transcription, dollars for an hour in which the connection is open. */
export const SPEECH = { checkedOn: '2026-12-25', dollarsAnHour: 0.45, secondsAQuestion: 10 };

/** Tokens of one request, ESTIMATED from the app's code (four characters are about one token; the
 *  document says where each number comes from), and how many of a hundred requests are of its kind. */
export const ESTIMATES = [
  { kind: 'spoken', title: 'Spoken, about the screen', share: 50, input: 1550, cached: 2550, cacheWrite: 850, output: 120 },
  { kind: 'library', title: 'Typed, from your materials', share: 30, input: 2000, cached: 0, cacheWrite: 0, output: 350 },
  { kind: 'library', title: 'A 10-mark answer', share: 4, input: 2100, cached: 0, cacheWrite: 0, output: 900 },
  { kind: 'quiz', title: 'A quiz of five questions', share: 6, input: 2000, cached: 0, cacheWrite: 0, output: 500 },
  { kind: 'check', title: 'Checking an answer', share: 10, input: 500, cached: 0, cacheWrite: 0, output: 80 },
];
export const QUESTIONS_A_DAY = [10, 25, 50];
const DAYS = 30;
const COLUMNS = { input_tokens: 'input', cached_tokens: 'cached', cache_write_tokens: 'cacheWrite', output_tokens: 'output' };

export function dollars(tokens, prices = HAIKU) {
  return ['input', 'cached', 'cacheWrite', 'output'].reduce((sum, part) => sum + tokens[part] * prices[part], 0) / 1_000_000;
}

/** The server's /kinds.csv as rows like ESTIMATES: the average request of each kind, and its share.
 *  The money is what the server counted, whichever model answered. */
export function fromUsage(text) {
  const lines = text.replace(/^\uFEFF/, '').split(/\r?\n/).filter((line) => line.trim());
  const names = (lines.shift() ?? '').split(',').map((name) => name.trim().replace(/^"|"$/g, ''));
  for (const name of ['day', 'kind', 'requests', 'usd', ...Object.keys(COLUMNS)]) {
    if (!names.includes(name)) throw new Error(`This is not the server's kinds.csv: the column "${name}" is missing.`);
  }
  const kinds = new Map(), days = new Set();
  let requests = 0, keptReady = 0;
  for (const line of lines) {
    // No cell of this file holds a comma: days, fixed names and numbers.
    const cells = line.split(',').map((cell) => cell.trim().replace(/^"|"$/g, ''));
    const row = Object.fromEntries(names.map((name, index) => [name, cells[index] ?? '']));
    const number = (name) => { const n = Number(row[name]); return Number.isFinite(n) && n >= 0 ? n : 0; };
    days.add(row.day);
    // The server's own requests that keep the instructions ready: a cost of everybody, not a question.
    if (row.kind === 'keep_warm') { keptReady += number('usd'); continue; }
    const sum = kinds.get(row.kind) ?? { requests: 0, usd: 0, input: 0, cached: 0, cacheWrite: 0, output: 0 };
    sum.requests += number('requests');
    sum.usd += number('usd');
    for (const [column, part] of Object.entries(COLUMNS)) sum[part] += number(column);
    kinds.set(row.kind, sum);
    requests += number('requests');
  }
  if (!requests) throw new Error('There are no questions in this file yet.');
  const rows = [...kinds].filter(([, sum]) => sum.requests > 0).sort(([, a], [, b]) => b.requests - a.requests).map(([kind, sum]) => ({
    kind, title: kind, share: sum.requests / requests * 100, usd: sum.usd / sum.requests,
    ...Object.fromEntries(Object.values(COLUMNS).map((part) => [part, Math.round(sum[part] / sum.requests)])),
  }));
  return { rows, requests, days: days.size, keptReadyAMonth: keptReady / days.size * DAYS };
}

const rupeeText = (rupees) => `₹${rupees.toFixed(rupees < 1 ? 3 : 2)}`;
const wholeRupees = (rupees) => `₹${Math.round(rupees)}`;
const table = (head, rows) => [`| ${head.join(' | ')} |`, `|${head.map((_, index) => index ? '---:' : '---').join('|')}|`, ...rows.map((row) => `| ${row.join(' | ')} |`)].join('\n');

/** Both tables, in Markdown. */
export function report({ rows = ESTIMATES, prices = HAIKU, speech = SPEECH, rupeesADollar = 94, rent = null, students = null } = {}) {
  const all = rows.reduce((sum, row) => sum + row.share, 0);
  const cost = (row) => (row.usd ?? dollars(row, prices)) * rupeesADollar;
  const question = rows.reduce((sum, row) => sum + cost(row) * row.share, 0) / all;
  const spokenShare = rows.filter((row) => row.kind === 'spoken').reduce((sum, row) => sum + row.share, 0) / all;
  const spokenQuestion = speech.dollarsAnHour / 3600 * speech.secondsAQuestion * rupeesADollar;
  const rentEach = rent !== null && students ? rent / students : null;
  const kinds = table(['One request', 'Share', 'New', 'Cached', 'Written', 'Answer', 'Cost'], [
    ...rows.map((row) => [row.title, `${Math.round(row.share / all * 100)}%`, row.input, row.cached, row.cacheWrite, row.output, rupeeText(cost(row))]),
    ['**On average**', '', '', '', '', '', `**${rupeeText(question)}**`],
  ]);
  const months = table(['Questions a day', 'Month without speech', 'Month with speech', 'Share of the server rent', 'All together'], QUESTIONS_A_DAY.map((perDay) => {
    const ai = question * perDay * DAYS, heard = spokenQuestion * spokenShare * perDay * DAYS;
    return [perDay, wholeRupees(ai), `**${wholeRupees(ai + heard)}**`, rentEach === null ? 'fill in' : wholeRupees(rentEach), rentEach === null ? 'fill in' : wholeRupees(ai + heard + rentEach)];
  }));
  return `${kinds}\n\nTurning one spoken question into text: ${rupeeText(spokenQuestion)} (${speech.secondsAQuestion} seconds at $${speech.dollarsAnHour.toFixed(2)} an hour).\n\n${months}`;
}

async function main(args) {
  const options = {};
  const names = ['usage', 'pricing', 'speech-price', 'speech-seconds', 'rent', 'students', 'rupees'];
  while (args.length) {
    const name = args.shift().replace(/^--/, '');
    if (!names.includes(name) || !args.length) throw new Error(`I don't know "${name}", or its value is missing. The first lines of this script say what there is.`);
    options[name] = args.shift();
  }
  const number = (name, otherwise) => {
    if (options[name] === undefined) return otherwise;
    const value = Number(options[name]);
    if (!(value > 0)) throw new Error(`--${name} takes a number above 0.`);
    return value;
  };
  let prices = HAIKU;
  if (options.pricing) {
    const server = await import(pathToFileURL(resolve(options.pricing)));
    const haiku = server.PRICES[server.HAIKU_MODEL];
    prices = { checkedOn: haiku.checkedOn, ...haiku.usual };
  }
  const usage = options.usage ? fromUsage(readFileSync(options.usage, 'utf8')) : null;
  const speech = { ...SPEECH, dollarsAnHour: number('speech-price', SPEECH.dollarsAnHour), secondsAQuestion: number('speech-seconds', SPEECH.secondsAQuestion) };
  const rupeesADollar = number('rupees', 94);
  if ((options.rent === undefined) !== (options.students === undefined)) throw new Error('--rent and --students go together.');
  console.log(usage
    ? `Counted by the server: ${usage.requests} questions on ${usage.days} days. The length of a spoken question is still an estimate.`
    : `Estimated. AI prices of ${prices.checkedOn}, speech price of ${speech.checkedOn}.`);
  console.log(`\n${report({ rows: usage?.rows, prices, speech, rupeesADollar, rent: number('rent', null), students: number('students', null) })}`);
  if (usage && !usage.rows.some((row) => row.kind === 'spoken')) console.log('\nNo question is marked as spoken, so the speech column is 0. Apps from before do not say what a question is for.');
  if (usage?.keptReadyAMonth) console.log(`\nKeeping the instructions ready costs ${rupeeText(usage.keptReadyAMonth * rupeesADollar)} a month, for everybody together.`);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main(process.argv.slice(2)).catch((error) => { console.error(error.message); process.exitCode = 1; });
}
