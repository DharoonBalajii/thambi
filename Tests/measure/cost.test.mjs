// node --test Tests/measure/cost.test.mjs
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { ESTIMATES, HAIKU, SPEECH, dollars, fromUsage, report } from '../../scripts/cost-per-student.mjs';

const root = new URL('../../', import.meta.url);
const read = (path) => readFileSync(new URL(path, root), 'utf8');
const run = (...args) => execFileSync(process.execPath, ['scripts/cost-per-student.mjs', ...args], { cwd: root, encoding: 'utf8', stdio: 'pipe' });

test('the document shows what the script prints', () => {
  const shown = read('docs/COST-PER-STUDENT.md').split('<!-- table -->')[1].split('<!-- /table -->')[0].trim();
  assert.equal(shown, report());
  assert.ok(run().includes(report()));
});

test('the prices are the ones in the app', () => {
  const app = /static let haiku = Prices\(input: ([\d.]+), cached: ([\d.]+), cacheWrite: ([\d.]+), cacheWriteHour: [\d.]+, output: ([\d.]+)\)/.exec(read('leanring-buddy/StudyAnswerFormat.swift'));
  assert.deepEqual(app.slice(1).map(Number), [HAIKU.input, HAIKU.cached, HAIKU.cacheWrite, HAIKU.output]);
  assert.match(read('leanring-buddy/StudyAnswerFormat.swift'), /rupeesPerDollar = 94\.0/);
});

test('one request, by hand', () => {
  assert.equal(ESTIMATES.reduce((sum, row) => sum + row.share, 0), 100);
  // 1,550 × 0.10 + 2,550 × 0.01 + 850 × 0.125 + 120 × 0.50 = 346.75 millionths of a dollar
  assert.ok(Math.abs(dollars(ESTIMATES[0]) - 0.00034675) < 1e-12);
  assert.equal(dollars({ input: 0, cached: 0, cacheWrite: 0, output: 0 }), 0);
});

test('a month, by hand', () => {
  const rows = [{ kind: 'spoken', title: 'a', share: 1, usd: 0.001 }, { kind: 'typed', title: 'b', share: 3, usd: 0.002 }];
  // An average question ₹0.175; a quarter spoken, 36 seconds at $1 an hour is one cent, ₹1.
  const text = report({ rows, speech: { dollarsAnHour: 1, secondsAQuestion: 36 }, rupeesADollar: 100, rent: 1000, students: 10 });
  assert.ok(text.includes('| **On average** |  |  |  |  |  | **₹0.175** |'), text);
  assert.ok(text.includes('| 10 | ₹53 | **₹128** | ₹100 | ₹228 |') || text.includes('| 10 | ₹52 | **₹128** | ₹100 | ₹228 |'), text);
});

test('the server\'s own count', () => {
  const usage = fromUsage(read('Tests/fixtures/kinds.csv'));
  assert.equal(usage.requests, 50);
  assert.equal(usage.days, 2);
  assert.deepEqual(usage.rows.map((row) => [row.kind, row.share]), [['spoken', 80], ['typed', 20]]);
  assert.ok(Math.abs(usage.rows[0].usd - 0.00034) < 1e-12, 'the money is what the server counted');
  assert.deepEqual([usage.rows[0].input, usage.rows[0].cached, usage.rows[0].cacheWrite, usage.rows[0].output], [1500, 2550, 850, 120]);
  assert.ok(Math.abs(usage.keptReadyAMonth - 0.00255) < 1e-12);
  const text = run('--usage', 'Tests/fixtures/kinds.csv', '--rent', '500', '--students', '20');
  assert.match(text, /50 questions on 2 days/);
  assert.match(text, /₹25/);
});

test('other files and wrong options are refused', () => {
  assert.throws(() => fromUsage('day,student\n2026-12-01,x\n'), /not the server's kinds\.csv/);
  assert.throws(() => fromUsage(read('Tests/fixtures/kinds.csv').split('\n')[0]), /no questions/);
  for (const args of [['--rent', '500'], ['--speech-price', '-1'], ['--nothing', '1'], ['--usage']]) assert.throws(() => run(...args));
  assert.ok(SPEECH.checkedOn);
});
