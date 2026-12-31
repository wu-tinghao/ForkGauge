import test from 'node:test'
import assert from 'node:assert/strict'
import { advise, adviceFor, localScriptOption } from '../src/advisor.mjs'

test('declared warning and review boundaries leave unknown cache evidence unresolved', () => {
  const choose = (lastInput, cacheFraction, mode = 'balanced') => advise({
    status:'verified', total:1500, window:1000, lastInput, cacheFraction, mode })
  assert.notEqual(choose(499,null).reason,choose(500,null).reason)
  assert.equal(choose(799,0).decision,'continue')
  assert.equal(choose(800,null).decision,'insufficient')
  assert.equal(choose(800,0.499).decision,'handoff')
  assert.equal(choose(800,0.5).decision,'compact')
  assert.equal(choose(899,0.5,'fast').decision,'continue')
  assert.equal(choose(900,0.5,'fast').decision,'compact')
  assert.equal(choose(1001,0.5).decision,'insufficient')
})

test('advisor withholds a choice when usage is unattributable or missing', () => {
  assert.equal(advise({ status: 'conflict', total: null }).decision, 'insufficient')
  assert.equal(advise({ status: 'incomplete', total: null }).decision, 'insufficient')
  assert.equal(advise({ status: 'verified', total: null }).decision, 'insufficient')
})

test('advisor stays on continue when the context window is unknown', () => {
  const answer = advise({ status: 'verified', total: 1000, window: null, lastInput: null })
  assert.equal(answer.decision, 'continue')
  assert.equal(answer.breakEven, null)
})

test('high fill prefers compaction with reuse and handoff without reuse', () => {
  assert.equal(advise({ status: 'verified', total: 1000, window: 1000, lastInput: 900,
    cacheFraction: 0.7 }).decision, 'compact')
  assert.equal(advise({ status: 'verified', total: 1000, window: 1000, lastInput: 900,
    cacheFraction: 0.2 }).decision, 'handoff')
})

test('medium and low fill keep the current conversation', () => {
  assert.equal(advise({ status: 'verified', total: 1000, window: 1000, lastInput: 600,
    cacheFraction: 0.4 }).decision, 'continue')
  assert.equal(advise({ status: 'verified', total: 1000, window: 1000, lastInput: 300,
    cacheFraction: 0.4 }).decision, 'continue')
})

test('an open task is noted and a compaction choice still exposes break-even', () => {
  const answer = advise({ status: 'verified', total: 1000, window: 1000, lastInput: 850,
    cacheFraction: 0.6, openTask: true })
  assert.equal(answer.decision, 'compact')
  assert.match(answer.reason, /仍在进行/)
  assert.ok(answer.breakEven.length > 0)
})

test('advisor reports only evidence and generic advice, never raw paths or identifiers', () => {
  const answer = advise({ status: 'verified', total: 1000, window: 1000, lastInput: 900,
    cacheFraction: 0.7, compactions: 1 })
  assert.doesNotMatch(JSON.stringify(answer), /[\\/]|session|thread|rollout/)
})


test('missing cache data and mismatched windows do not mean cold cache or imply a handoff', () => {
  const values = { status: 'verified', total: 1250, window: 1000, lastInput: 860 }
  assert.equal(advise(values).decision, 'insufficient')
  assert.equal(advise({ ...values, lastInput: 1200, cacheFraction: .45 }).decision, 'insufficient')
  assert.throws(() => advise({ ...values, cacheFraction: -1 }))
  assert.throws(() => advise({ ...values, mode: 'other' }))
  assert.throws(() => advise({ ...values, lastInput: 'secret-path' }))
  assert.equal(advise({ ...values, mode: 'save', cacheFraction: .2 }).decision, 'handoff')
  assert.equal(advise({ ...values, mode: 'fast', cacheFraction: .2 }).decision, 'continue')
  assert.equal(advise({ ...values, status: 'conflict', mode: 'fast', cacheFraction: 0 }).decision, 'insufficient')
})

test('local-script alternative appears only for confirmed repeated identical reads', () => {
  assert.equal(localScriptOption({ repeatedReads: 0, repeatedBytes: 0 }), null)
  assert.throws(() => localScriptOption({ repeatedReads: -1, repeatedBytes: 0 }))
  const option = localScriptOption({ repeatedReads: 3, repeatedBytes: 2400, status: 'verified', lang: 'zh' })
  assert.equal(option.decision, 'local')
  assert.match(option.reason, /3 次/)
  assert.match(option.breakEven, /写脚本/)
  assert.deepEqual(option.evidence, { repeatedReads: 3, repeatedBytes: 2400 })
})

test('adviceFor attaches the local option from doctor findings without changing the primary decision', () => {
  const report = {
    measurement: { status: 'verified' },
    tokens: { total_tokens: 1000 },
    context: { window: 1000, last: { input: 300 }, compaction_markers: [] },
    cache_fraction: 0.4,
    open_task: false,
    findings: [{ rule_id: 'same-read', evidence: { pairs: [[1, 2, 5, 6], [5, 6, 9, 10]], bytes: 1200 } }]
  }
  const answer = adviceFor(report, 'balanced', 'zh')
  assert.equal(answer.decision, 'continue')
  assert.equal(answer.alternatives.local.decision, 'local')
  assert.deepEqual(answer.alternatives.local.evidence, { repeatedReads: 2, repeatedBytes: 1200 })
})
