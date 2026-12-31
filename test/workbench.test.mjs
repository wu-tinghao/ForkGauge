import test from 'node:test'
import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { mkdtemp, mkdir, writeFile } from 'node:fs/promises'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { demoLines } from '../src/demo.mjs'
import { readDocument } from '../src/input.mjs'
import { installed, projectCodeburn, projectHarness, query } from '../src/connectors.mjs'
import { acceptanceComparison, compare, compareAccepted, compareSessions, cooperate,
  inspectSession, productivity, run, schedule } from '../src/workbench.mjs'

const example = name => fileURLToPath(new URL('../examples/' + name + '.json', import.meta.url))
const pair = await readDocument(example('paired'))
const flow = await readDocument(example('workflow'))

test('native bridge only returns allowed summaries, with no raw examples or file paths', async () => {
  const data = await inspectSession(demoLines('/local/should-not-appear'))
  assert.equal(data.total, 5220)
  assert.equal(data.demo, false)
  assert.equal(data.status, 'verified')
  assert.equal(data.fresh + data.cached + data.output, data.total)
  assert.deepEqual(data.findings.map(row => row.rule), ['same-failure', 'same-read', 'large-output'])
  assert.doesNotMatch(JSON.stringify(data), /notes\.md|should-not-appear|example-test|invariant|fake-/)
  assert.equal((await run({ action: 'boot' })).session.demo, true)
})

test('selected Windows log does not depend on application working directory', async () => {
  const data = await inspectSession(demoLines('C:\\Users\\student\\作品'))
  assert.equal(data.total, 5220)
  assert.equal(data.findings[1].lines, '5、6、7、8')
  await assert.rejects(inspectSession([]))
  await assert.rejects(inspectSession(['not JSON']))
  await assert.rejects(run({ action: 'tool', name: 'apply' }))
  await assert.rejects(run({ action: 'execute', cmd: 'not-run' }))
})

test('broken session cannot generate a resource efficiency score', async () => {
  const partial = await inspectSession(demoLines().slice(0, 6))
  assert.equal(partial.total, null)
  assert.equal(productivity(partial.total, 4, 30).perMillion, null)
})

test('unit throughput counts accepted outcomes over all recorded usage and human-reported elapsed time', () => {
  assert.deepEqual(productivity(1500000, 12, 90), { accepted: 12, perMillion: 8, perTask: 125000, hourly: 8 })
  assert.equal(productivity(1500, 0, 30).perMillion, 0)
  assert.equal(productivity(1500, 0, 30).perTask, null)
  assert.equal(productivity(0, 4, null).perMillion, null)
  assert.equal(productivity(123, 1, null).hourly, null)
  for (const count of [-1, 0.25, null, 1000001]) assert.throws(() => productivity(100, count, 15))
})

const scenario = { relation: 'independent', first: 18, second: 10, overhead: 7, delta: 340, mode: 'balanced' }
test('shared work, dependencies and missing clearance take precedence over speed', () => {
  for (const relation of ['shared', 'depends']) {
    assert.equal(cooperate({ ...scenario, relation, mode: 'fast' }).choice, 'serial')
  }
  assert.equal(cooperate({ ...scenario, relation: 'unknown' }).choice, 'unknown')
  assert.throws(() => cooperate({ ...scenario, first: 0 }))
})

test('break-even includes transfer and review, with a tie at the shorter job', () => {
  const answer = cooperate(scenario)
  assert.equal(answer.serial, 28)
  assert.equal(answer.parallel, 25)
  assert.equal(answer.breakEven, 10)
  assert.equal(answer.choice, 'tradeoff')
  assert.equal(cooperate({ ...scenario, mode: 'fast' }).choice, 'parallel')
  assert.equal(cooperate({ ...scenario, mode: 'save' }).choice, 'serial')
  assert.equal(cooperate({ ...scenario, overhead: 10, delta: 0 }).choice, 'serial')
  assert.equal(cooperate({ ...scenario, overhead: 11, delta: -2 }).choice, 'tradeoff')
  assert.equal(cooperate({ ...scenario, delta: null }).choice, 'unknown')
  assert.equal(cooperate({ ...scenario, delta: 0 }).choice, 'parallel')
})

test('paired comparisons withhold unverifiable totals and show impact of individual pairs', () => {
  assert.equal(compare(pair).fragile, 1)
  assert.equal(compare(pair).arms[1].retries, 1)
  assert.equal(compare(pair).tokenDifference, 230)
  const invalid = structuredClone(pair)
  invalid.pairs[1].candidate.closed = false
  assert.equal(compare(invalid).arms[1].perMillion, null)
  assert.equal(compare(invalid).tokenDifference, null)
})

test('workflow projects dependency waves and distinguishes unknown cache assumptions', () => {
  assert.equal(schedule(flow).status, 'conditional')
  assert.equal(schedule(flow).intervals[0].name, '继续当前会话')
  assert.match(schedule(flow).waves, /implement \+ fixtures.*verify/)
  assert.equal(schedule({ ...flow, cache_weight: null }).status, 'unknown_weight')
})

test('CodeBurn cache categories sum once and incomplete pricing never shows a charge', () => {
  const report = { periodKey: 'today', currency: 'USD', projects: ['private-project'], unpricedModels: [],
    overview: { calls: 2, sessions: 1, cost: 0.04, tokens: { input: 21, output: 5, cacheRead: 4, cacheWrite: 0 } } }
  assert.equal(projectCodeburn(report).tokens, 30)
  assert.equal(projectCodeburn(report).estimated, 0.04)
  assert.doesNotMatch(JSON.stringify(projectCodeburn(report)), /private-project/)
  assert.equal(projectCodeburn({ ...report, unpricedModels: ['x'] }).estimated, null)
  assert.throws(() => projectCodeburn({ overview: {} }))
})

test('Token Harness estimates, characters, output inflation and unavailable evidence remain separate', () => {
  const report = { status: 'ok', exitCode: 0, schemaVersion: 1, command: 'metrics',
    data: { errors: 0, inflatedOperations: 1, providers: [
      { class: 'exact-local', unit: 'tokens', providerId: 'rtk', saved: -20, operations: 1 },
      { class: 'estimated-local', unit: 'chars', providerId: 'private-name', saved: 25, operations: 3 },
      { class: 'counterfactual', saved: 900, operations: 1 }
    ] } }
  const result = projectHarness(report)
  assert.deepEqual(result.rows.map(row => row.amount), [-20, 25])
  assert.equal(result.rows[1].observed, false)
  assert.equal(result.rows[1].unit, 'characters')
  assert.doesNotMatch(JSON.stringify(result), /private-name/)
  assert.throws(() => projectHarness({ ...report, status: 'error' }))
})

test('Windows adapter smoke test uses real installed tools and synthetic directories only',
  { skip: process.platform !== 'win32' }, async context => {
    if (!(await installed('codeburn'))?.compatible || !(await installed('token-harness'))?.compatible)
      return context.skip('Optional matching CLI builds are unavailable')
    const fixtures = fileURLToPath(new URL('../private/', import.meta.url))
    await mkdir(fixtures, { recursive: true })
    const root = await mkdtemp(path.join(fixtures, 'synthetic-'))
    const codex = path.join(root, 'archived_sessions')
    const metrics = path.join(root, 'TokenHarness', 'metrics')
    await mkdir(codex)
    await mkdir(metrics, { recursive: true })
    const timestamp = new Date().toISOString()
    const usage = { input_tokens: 300, cached_input_tokens: 100, output_tokens: 50, total_tokens: 350, reasoning_output_tokens: 0 }
    const events = [
      { type: 'session_meta', payload: { cwd: 'C:\\sample', id: '00000000-0000-4000-8000-000000000001' } },
      { type: 'turn_context', payload: { cwd: 'C:\\sample', model: 'gpt-5' } },
      { type: 'event_msg', payload: { type: 'token_count', info: { last_token_usage: usage, total_token_usage: usage } } }
    ]
    await writeFile(path.join(codex, 'rollout-synthetic.jsonl'),
      events.map(event => JSON.stringify({ timestamp, ...event })).join('\n') + '\n')
    const sample = { schemaVersion: 1, eventId: 'fixture', timestamp, provider: { id: 'rtk' },
      measurement: { class: 'exact-local', beforeTokens: 1200, afterTokens: 830 },
      outcome: { changed: true, errorCode: null, latencyMs: 1 }, context: { harnessId: 'codex', pipelineId: null } }
    await writeFile(path.join(metrics, 'events-' + timestamp.slice(0, 7) + '.jsonl'), JSON.stringify(sample) + '\n')
    const report = await query('codeburn', { codex: root })
    assert.equal(report.calls, 1)
    assert.equal(report.tokens, 350)
    const output = await query('token-harness', { local: root })
    assert.deepEqual(output.rows.map(row => row.amount), [370])
    const program = fileURLToPath(new URL('../src/workbench.mjs', import.meta.url))
    const selected = JSON.parse(execFileSync(process.execPath, [program], {
      input: JSON.stringify({ action: 'session', path: path.join(codex, 'rollout-synthetic.jsonl') }), encoding: 'utf8'
    }))
    assert.equal(selected.total, 350)
  })
test('desktop starts with estimate-free suggestions for all three priorities and four relationships', async () => {
  const { choices } = await run({ action: 'boot' })
  for (const mode of ['save', 'balanced', 'fast']) {
    assert.equal(choices[mode].independent.choice, 'conditional')
    assert.match(choices[mode].independent.reason, /交接与复核比短任务更快/)
    assert.equal(choices[mode].independent.delta, undefined)
    assert.equal(choices[mode].shared.choice, 'serial')
    assert.equal(choices[mode].depends.choice, 'serial')
    assert.equal(choices[mode].unknown.choice, 'unknown')
    assert.throws(() => cooperate({ relation: 'independent', mode, first: 1 }))
  }
  assert.notEqual(choices.fast.independent.reason, choices.save.independent.reason)
})
test('accepted units have an exact strict break-even independent of round counts and timing', async () => {
  const baseline = { tokens: 100, accepted: 3 }
  assert.deepEqual(compareAccepted(baseline, 66, 2), { direction: 'lower', limit: 66, remaining: 0 })
  assert.deepEqual(compareAccepted(baseline, 67, 2), { direction: 'higher', limit: 66, remaining: -1 })
  assert.deepEqual(compareAccepted(baseline, 200, 6), { direction: 'equal', limit: 199, remaining: -1 })
  assert.equal(compareAccepted(baseline, 200, 0), null)
  assert.equal(compareAccepted(baseline, null, 6), null)
  assert.equal(compareAccepted({ tokens: 1, accepted: 0 }, 10, 1), null)
  const large = Number.MAX_SAFE_INTEGER
  assert.equal(compareAccepted({ tokens: large, accepted: 100 }, large - 1, 100).limit, large - 1)
  assert.equal(compareAccepted({ tokens: large, accepted: 1 }, large, 2).limit, null)
  const table = await run({ action: 'productivity', tokens: 5220, accepted: 6, minutes: null,
    reference: { tokens: 5220, accepted: 3 } })
  assert.deepEqual(table.check, { direction: 'lower', limit: 10439, remaining: 5219 })
  assert.equal(table.hourly, null)
})

test('acceptance comparison gives an exact strict verdict and refuses the same or unverifiable sessions', () => {
  const reference = { status: 'verified', total: 5220, matchKey: 'first' }
  const candidate = { status: 'verified', total: 2610, matchKey: 'second' }
  const result = acceptanceComparison(reference, 3, candidate, 6)
  assert.equal(result.comparable, true)
  assert.deepEqual(result.check, { direction: 'lower', limit: 10439, remaining: 7829 })
  assert.equal(result.reference.perTask, 1740)
  assert.equal(result.candidate.perTask, 435)
  assert.equal(acceptanceComparison({ ...reference, matchKey: 'same' }, 3,
    { ...candidate, matchKey: 'same' }, 6).comparable, false)
  assert.ok(acceptanceComparison({ ...reference, total: null }, 3, candidate, 6)
    .guards.includes('reference-missing-total'))
  assert.throws(() => acceptanceComparison(reference, 0, candidate, 6))
})

test('compare-sessions reads two selected files and adds a distinct-source guard', async () => {
  const fixtures = fileURLToPath(new URL('../private/', import.meta.url))
  await mkdir(fixtures, { recursive: true })
  const root = await mkdtemp(path.join(fixtures, 'compare-'))
  const one = path.join(root, 'reference.jsonl')
  const two = path.join(root, 'candidate.jsonl')
  const session = name => {
    const lines = demoLines()
    lines[0] = JSON.stringify({ type: 'session_meta', payload: { cwd: process.cwd(), id: name } })
    return lines.join('\n') + '\n'
  }
  await writeFile(one, session('one'))
  await writeFile(two, session('two'))
  const result = await compareSessions({ referencePath: one, candidatePath: two,
    referenceAccepted: 3, candidateAccepted: 6 })
  assert.equal(result.kind, 'compare-sessions')
  assert.equal(result.comparable, true)
  assert.equal(result.check.direction, 'lower')
  assert.ok(result.guards.includes('confirm-independence'))
  const same = await compareSessions({ referencePath: one, candidatePath: one,
    referenceAccepted: 3, candidateAccepted: 6 })
  assert.equal(same.comparable, false)
  assert.ok(same.guards.includes('same-file'))
  assert.equal(same.check, null)
  assert.ok(!JSON.stringify(result).includes('matchKey'))
  for (const [lines, reason] of [[session('one'), 'same-identity'], [demoLines().join('\n'), 'missing-identity']]) {
    await writeFile(two, lines)
    const invalid = await compareSessions({ referencePath: one, candidatePath: two,
      referenceAccepted: 3, candidateAccepted: 6 })
    assert.ok(invalid.guards.includes(reason))
    assert.equal(invalid.check, null)
  }
})
