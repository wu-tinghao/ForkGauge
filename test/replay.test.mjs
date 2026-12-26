import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { ledger, reconcileRanges } from '../src/ledger.mjs'
import { replay } from '../src/replay.mjs'

const sample = name => JSON.parse(readFileSync(new URL('../examples/' + name + '.json', import.meta.url), 'utf8'))
const overlap = () => sample('overlap').ranges
const paired = () => sample('paired')
const entry = run => run.attempts[0].ranges[0].requests[0]

test('overlap, permutation, repeat imports and copied sources contribute each request once', () => {
  const ranges = overlap()
  assert.equal(reconcileRanges(sample('overlap')).total_tokens, 32)
  assert.equal(ledger([...ranges.reverse(), ...overlap()]).total_tokens, 32)
  const copied = overlap().map(r => ({ ...r, source: 'copy' }))
  const report = ledger([...ranges, ...copied])
  assert.equal(report.total_tokens, 32)
  assert.equal(report.duplicates, 5)
  assert.equal(report.identities, 3)
  assert.equal(JSON.stringify(report).includes('one-1'), false)
})

test('unknown third request keeps 25 known tokens, complete total unavailable', () => {
  for (const change of [{ id: null }, { status: 'inherited' }, { tokens: null }, { status: 'unknown' }]) {
    const ranges = overlap()
    Object.assign(ranges[1].requests[1], change)
    const report = ledger(ranges)
    assert.equal(report.known_tokens, 25)
    assert.equal(report.pending, 1)
    assert.equal(report.total_tokens, null)
  }
})

test('shared ID value conflict and position conflict quarantine every involved identity', () => {
  const a = overlap()
  a[1].requests[0].tokens = 8
  const conflict = ledger(a)
  assert.equal(conflict.known_tokens, 17)
  assert.equal(conflict.total_tokens, null)
  assert.equal(conflict.conflicts, 1)
  const b = overlap()
  b[1].requests[0].id = 'other'
  assert.equal(ledger(b).conflicts, 2)
  assert.equal(ledger(b).known_tokens, 17)
  assert.deepEqual(ledger(b), ledger(b.reverse()))
})

test('equal amounts and distinct requests remain distinct, including explicit zero', () => {
  const r = overlap()
  r[0].requests[0].tokens = 7
  r[0].requests[0].status = 'single_source'
  assert.equal(ledger(r).total_tokens, 29)
  assert.equal(ledger(r).single_source, 1)
  r[0].requests[0].tokens = 0
  assert.equal(ledger(r).total_tokens, 22)
  assert.equal(ledger([{ ...r[0], requests: [] }]).total_tokens, 0)
})

test('a request missing in one complete overlap marks a gap even with matching other entries', () => {
  for (const complete of [true, false]) {
    const a = overlap()
    a[1].complete = complete
    a[1].requests.shift()
    assert.equal(ledger(a).total_tokens, null)
    assert.equal(ledger(a).known_tokens, 32)
    assert.equal(ledger(a).gaps, 1)
  }
})

test('range positions, shapes and overflow fail closed', () => {
  assert.throws(() => ledger([]))
  assert.throws(() => ledger([{ ...overlap()[0], end: 1 }]))
  for (const value of [-1, 1.5, '3', Number.MAX_SAFE_INTEGER, NaN]) {
    const a = overlap()
    a[0].requests[0].tokens = value
    assert.throws(() => ledger(a))
  }
})

test('all possible contiguous ranges of small streams satisfy the union invariant', () => {
  for (let n = 1; n <= 8; n++) {
    const rows = Array.from({ length: n }, (_, i) => ({ id: 'r' + i, line: i + 1, tokens: i, status: 'verified' }))
    const ranges = []
    for (let i = 0; i < n; i++) for (let j = i; j < n; j++)
      ranges.push({ source: 's', start: i + 1, end: j + 1, complete: true, requests: rows.slice(i, j + 1) })
    for (const a of ranges) for (const b of ranges) {
      const expected = [...new Set([...a.requests, ...b.requests])].reduce((acc, r) => acc + r.tokens, 0)
      assert.equal(ledger([a, b, a]).total_tokens, expected)
    }
  }
})

test('matched replay includes rejected attempts and flags a single-pair reversal', () => {
  const report = replay(paired())
  assert.deepEqual(report.summary.counts, { lower: 1, higher: 1, equal: 1, withheld: 0 })
  assert.equal(report.summary.token_difference, 230)
  assert.equal(report.summary.candidate.retries, 1)
  assert.equal(report.pairs[1].candidate.usage.total_tokens, 1000)
  assert.equal(report.summary.elapsed_difference_ms, 690)
  assert.deepEqual(report.summary.leave_one_out_changes, [1])
  assert.equal(report.summary.extra_tokens_to_tie, 230)
  assert.equal(report.provenance, 'synthetic')
})

test('one unresolved, over-budget, low-quality or mismatched pair blocks pooled claims', () => {
  const tests = [
    [run => { run.controls.model = 'another' }, 'control_mismatch'],
    [run => { run.controls.snapshot = 'different' }, 'control_mismatch'],
    [run => { run.closed = false }, 'open_or_incomplete'],
    [run => { run.attempts[0].results.tests = false }, 'acceptance_failed'],
    [run => { run.attempts[0].results.tests = null }, 'open_or_incomplete'],
    [run => { entry(run).status = 'discontinuous' }, 'usage_unresolved'],
    [run => { entry(run).tokens = 2600 }, 'budget_exceeded']
  ]
  for (const [mutate, reason] of tests) {
    const trial = paired()
    mutate(trial.pairs[0].candidate)
    const report = replay(trial)
    assert.equal(report.summary.outcome, 'withheld')
    assert.equal(report.summary.token_difference, null)
    assert.equal(report.summary.comparable, 2)
    assert.ok(report.pairs[0].reasons.includes(reason))
    assert.equal(report.pairs[0].token_difference, null)
  }
})

test('request or source position reuse across arms or pairs is never independent', () => {
  const a = paired()
  entry(a.pairs[1].baseline).id = entry(a.pairs[0].candidate).id
  assert.deepEqual(replay(a).pairs.map(p => p.outcome), ['withheld', 'withheld', 'equal'])
  const b = paired()
  b.pairs[1].candidate.attempts[0].ranges[0].source = b.pairs[1].baseline.attempts[0].ranges[0].source
  assert.ok(replay(b).pairs[1].reasons.includes('reused_observation'))
})

test('time missing, higher tokens, ties and post-pass attempts have distinct outcomes', () => {
  const trial = paired()
  trial.pairs.splice(0, 1)
  trial.pairs[0].baseline.attempts[0].elapsed_ms = null
  const report = replay(trial)
  assert.equal(report.summary.outcome, 'higher')
  assert.equal(report.summary.elapsed_difference_ms, null)
  assert.equal(report.summary.extra_tokens_to_tie, null)
  trial.pairs[0].candidate.attempts[0].results.review = true
  assert.equal(replay(trial).summary.outcome, 'withheld')
  trial.pairs.shift()
  assert.equal(replay(trial).summary.outcome, 'equal')
  assert.equal(replay(trial).summary.leave_one_out_changes, null)
})

test('a missing check, an extra control or a disguised evidence type is rejected', () => {
  const a = paired()
  delete a.pairs[0].baseline.attempts[0].results.review
  assert.throws(() => replay(a))
  const b = paired()
  b.pairs[0].baseline.controls.side_effect = 'other'
  assert.throws(() => replay(b))
  assert.throws(() => replay({ ...paired(), provenance: 'verified' }))
})
