import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { compile } from '../src/graph.mjs'
import { solve } from '../src/solver.mjs'
import { checkOptimum } from '../src/oracle.mjs'
import { benchmark } from '../src/benchmark.mjs'
import { execute, workloads } from '../src/workloads.mjs'

const flow = () => JSON.parse(readFileSync(new URL('../examples/workflow.json', import.meta.url), 'utf8'))
const get = id => workloads().find(w => w.id === id)

test('reference case has all 1001 weights covered with four verified decision intervals', () => {
  const f = flow(), frozen = structuredClone(f)
  const report = solve(f)
  assert.deepEqual(f, frozen)
  assert.equal(report.status, 'conditional')
  assert.equal(report.recommendation, null)
  assert.deepEqual(report.intervals.map(r => [r.from, r.to, r.plan.strategy]),
    [[0, 45, 'continue'], [46, 360, 'handoff'], [361, 875, 'mixed'], [876, 1000, 'mixed']])
  assert.equal(checkOptimum(f, report).mismatches, 0)
  assert.ok(report.evaluations < 100)
  assert.equal(report.intervals[1].extra_units_to_tie_continue[0], 0.9)
  assert.deepEqual(report.waves, [['implement', 'fixtures'], ['verify']])
})

test('manual arithmetic separates fresh, eligible, output and fee components', () => {
  const f = flow()
  f.tasks = [f.tasks[0]]
  f.cache_weight = [0, 0]
  const p = solve(f)
  assert.equal(p.recommendation.strategy, 'continue')
  const [a, b, c] = p.alternatives
  assert.equal(a.plan.eligible, 12150)
  assert.equal(a.plan.fresh, 650)
  assert.equal(a.plan.projected_tokens, 13300)
  assert.equal(a.score_units[0], 1150)
  assert.equal(b.plan.fresh, 1800)
  assert.equal(b.plan.overhead, 720)
  assert.equal(c.plan.fresh, 1800)
  assert.equal(c.plan.projected_tokens, 2720)
  assert.equal(c.plan.peak, 2300)
})

test('no feasible policy, missing evidence and a conditional policy all withhold a direct recommendation', () => {
  for (const id of ['no-fit', 'missing-weight', 'cache-flip']) {
    const w = get(id), r = solve(w.flow)
    assert.equal(r.recommendation, null)
    assert.equal(r.status, w.status)
    assert.equal(r.estimated_cost, null)
  }
})

test('write/read, read/write and write/write hazards serialize, read/read stays independent', () => {
  const f = flow()
  f.tasks[1].read.push('module')
  f.tasks[1].write.push('module')
  const g = compile(f)
  assert.deepEqual(g.waves.map(w => w.length), [1, 1, 1])
  assert.deepEqual(g.edges.filter(e => e.from === 'implement' && e.to === 'fixtures').map(e => e.reason),
    ['write-read', 'read-write', 'write-write'])
  assert.equal(solve(f).alternatives.find(a => a.strategy === 'parallel').reason, 'no_safe_wave')
  const single = { ...flow(), slots: 1 }
  assert.deepEqual(compile(single).waves.map(w => w.length), [1, 1, 1])
  assert.deepEqual(solve(flow()).order, solve(single).order)
})

test('an explicit forward dependency reorders independent tasks and cyclic orders fail', () => {
  const f = flow()
  f.tasks[0].after.push('fixtures')
  assert.deepEqual(solve(f).order, ['fixtures', 'implement', 'verify'])
  f.tasks[1].after.push('implement')
  assert.throws(() => solve(f), /cycle/)
})

test('packet frontier excludes a superseded decision, includes the replacement for a later cut', () => {
  const w = get('superseded-rule'), report = solve(w.flow)
  assert.deepEqual(report.boundaries[0].required, [])
  assert.deepEqual(report.boundaries[1].required, ['rule'])
  assert.equal(execute(w, report.recommendation).passed, true)
})

test('dropping a required decision fails acceptance and an undersized packet blocks handoff', () => {
  const w = get('cold-context'), p = solve(w.flow).recommendation
  assert.equal(execute(w, p).result, 3)
  assert.equal(execute(w, p, { index: 0, id: 'rule' }).reason, 'missing_input')
  const r = solve(get('packet-too-small').flow)
  assert.equal(r.alternatives.find(a => a.strategy === 'handoff').reason, 'packet_limit')
})

test('time preference can select a costlier parallel schedule, while file conflicts prevent it', () => {
  const f = get('two-modules').flow
  const time = solve(f), usage = solve({ ...f, objective: 'usage' })
  assert.equal(time.recommendation.strategy, 'parallel')
  assert.ok(time.recommendation.time < usage.intervals[0].plan.time)
  assert.ok(time.intervals[0].score_units[0] > usage.intervals[0].score_units[0])
  assert.equal(solve(get('shared-write').flow).recommendation.strategy, 'continue')
})

test('synthetic suite checks artifacts, costs and negative controls without claiming measured savings', () => {
  const r = benchmark()
  assert.equal(r.ok, true)
  assert.deepEqual(r.summary, { cases: 12, passed: 12, artifact_checks: 48, artifact_failures: 0,
    weights_checked: 4012, mismatches: 0, omissions: 26, omissions_caught: 26 })
  assert.equal(r.actual_model_calls, 0)
  assert.equal(r.measured_model_savings, null)
  assert.deepEqual(r, benchmark())
})

test('initial hypotheses for warm reuse and cheap compaction flip at exact integer weights', () => {
  for (const [id, last, mode] of [['warm-review', 256, 'continue'], ['compact-cheap', 250, 'compact']]) {
    const f = get(id).flow
    assert.equal(solve({ ...f, cache_weight: [last, last] }).recommendation.strategy, mode)
    assert.equal(solve({ ...f, cache_weight: [last + 1, last + 1] }).recommendation.strategy, 'mixed')
  }
})

test('unknown resources, invalid shapes, cycles, negative fees, huge graphs and missing decisions are rejected', () => {
  for (const edit of [
    f => f.tasks[0].read.push('missing'), f => f.tasks[0].after.push('verify'),
    f => f.tasks[1].after.push('fixtures'), f => f.tasks[0].after.push('absent'),
    f => f.tasks[0].id = 'verify', f => f.fees.handoff.tokens = -1,
    f => f.cache_weight = [300, 50], f => f.cache_weight = [500, 1001], f => f.slots = 0,
    f => f.history = 1.01, f => f.tasks = Array(49).fill(f.tasks[0]),
    f => f.tasks[0].local = { shell: 'never' }, f => f.initial = [], f => f.objective = 'magic',
    f => f.tasks[0].id = '\u001b[31msecret', f => f.tasks[1].file = 'private'
  ]) {
    const f = flow()
    edit(f)
    assert.throws(() => solve(f))
  }
})

test('oracle detects corrupted optimal costs and gaps, even if a strategy name is plausible', () => {
  const f = flow(), result = solve(f)
  result.intervals[1].plan.projected_tokens++
  assert.equal(checkOptimum(f, result).mismatches, 315)
  result.intervals.shift()
  assert.equal(checkOptimum(f, result).mismatches, 361)
})

test('deterministic generated workflows cross-check segmentation and both objectives by exhaustive search', () => {
  let state = 137
  const draw = max => (state = (Math.imul(state, 1664525) + 1013904223) >>> 0) % max
  for (let i = 0; i < 64; i++) {
    const f = flow()
    f.objective = i % 2 ? 'usage' : 'time'
    f.slots = 1 + draw(3)
    f.window = 500 + draw(19000)
    f.packet_limit = draw(2100)
    f.history = draw(16000)
    f.fees.handoff.tokens = draw(800)
    f.fees.compact.tokens = draw(1400)
    f.fees.merge.tokens = draw(2000)
    f.tasks[0].local = { prompt: draw(1200), output: draw(1200), time: 1 + draw(12) }
    if (i % 3 === 0) f.tasks[1].write.push('module')
    if (i % 5 === 0) f.tasks.push({ ...f.tasks[2], id: 'final', read: ['results'], write: [] })
    const r = solve(f)
    assert.equal(checkOptimum(f, r).mismatches, 0, 'case ' + i)
  }
})
