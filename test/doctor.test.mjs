import { test } from 'node:test'
import assert from 'node:assert/strict'
import { diagnose, renderDoctor } from '../src/doctor.mjs'
import { demoLines } from '../src/demo.mjs'

const event = (payload, type = 'response_item') => ({ type, payload })
const call = (id, cmd = 'cat hidden-name.txt', name = 'exec_command') => event({
  type: 'function_call', name, call_id: id, arguments: JSON.stringify({ cmd }) })
const result = (id, body = 'private body', code = 0, extra = {}) => event({
  type: 'function_call_output', call_id: id, output: { output: body, exit_code: code, ...extra } })
const pair = (n, cmd, body, code) => [call(String(n), cmd), result(String(n), body, code)]
const read = n => pair(n)
const failed = n => pair(n, 'hidden-command', 'private error', 2)
const run = (...events) => diagnose([event({ cwd: process.cwd(), id: 'thread-hidden' }, 'session_meta'), ...events]
  .map(e => JSON.stringify(e)))

test('demo checks both meters and ranks actionable findings independently of volume', async () => {
  const report = await diagnose(demoLines(), { lang: 'zh' })
  assert.equal(report.measurement.status, 'verified')
  assert.equal(report.tokens.total_tokens, 5220)
  assert.equal(report.uncached_input, 3300)
  assert.deepEqual(report.findings.map(f => f.rule_id), ['same-failure', 'same-read', 'large-output'])
  assert.deepEqual(report.findings[1].evidence.pairs, [[5, 6, 7, 8]])
  assert.equal(report.coverage.same_output_bytes, 2200)
  assert.equal(report.estimated_savings, null)
  assert.match(renderDoctor(report, 'zh'), /L5→L6→L7→L8/)
  assert.deepEqual(report, await diagnose(demoLines(), { lang: 'zh' }))
})

test('multiple repeats count only the later visible bytes, including non-ASCII output', async () => {
  const report = await run(...[1, 2, 3].flatMap(n => pair(n, undefined, '合成')))
  assert.equal(report.coverage.confirmed_pairs, 2)
  assert.equal(report.coverage.same_output_bytes, 12)
  assert.equal(report.findings.length, 1)
  assert.equal(report.findings[0].evidence.bytes, 12)
})

test('read attempts, empty bodies, changed results, failures and overlapping calls are not identical successes', async () => {
  const samples = [
    [call('1'), call('2')], [...pair(1, undefined, ''), ...pair(2, undefined, '')],
    [...read(1), ...pair(2, undefined, 'changed')], [...read(1), ...pair(2, undefined, undefined, 1)],
    [call('1'), call('2'), result('1'), result('2')],
    [call('1'), result('1', undefined, 0, { truncated: true }), ...read(2)],
    [call('1'), result('1', undefined, 0, { session_id: 360 }), ...read(2)],
    [...pair(1, 'head -n 4 f'), ...pair(2, 'head -n 5 f')],
    [...pair(1, 'cat f; cat f'), ...pair(2, 'cat f; cat f')]
  ]
  for (const sample of samples) {
    const report = await run(...sample)
    assert.equal(report.findings.length, 0)
    assert.equal(report.coverage.same_output_bytes, 0)
  }
})

test('edits, compaction and task boundaries turn repeats into possible rechecks', async () => {
  for (const barrier of [call('a', 'edit'), event({ type: 'custom_tool_call' }),
    event({}, 'compacted'), event({ type: 'task_started' }, 'event_msg')]) {
    const report = await run(...read(1), barrier, ...read(2))
    assert.deepEqual(report.findings, [])
    assert.equal(report.coverage.possible_rechecks, 1)
  }
})

test('conflicting result or reused call identifier invalidates related findings', async () => {
  for (const conflict of [result('1', 'other'), call('1', 'cat other')]) {
    const report = await run(...read(1), ...read(2), conflict)
    assert.deepEqual(report.findings, [])
    assert.equal(report.coverage.ambiguous, 1)
  }
  assert.equal((await run(...read(1), ...read(1))).coverage.confirmed_pairs, 0)
})

test('repeated failure requires complete sequential evidence, same command, result, code and task', async () => {
  const cases = [[...failed(1), ...failed(2)], [...failed(1), ...failed(2), ...failed(2)],
    [...failed(1), ...failed(2), ...pair(3, 'hidden-command', 'new error', 2)],
    [...failed(1), ...failed(2), ...pair(3, 'hidden-command', 'private error', 3)],
    [...failed(1), ...failed(2), ...pair(3, 'different', 'private error', 2)],
    [...failed(1), ...failed(2), ...read(4), ...failed(3)],
    [...failed(1), ...failed(2), event({}, 'compacted'), ...failed(3)]]
  for (const args of cases) assert.equal((await run(...args)).findings.length, 0)
  const report = await run(...[1, 2, 3, 4].flatMap(failed))
  assert.equal(report.findings[0].evidence.attempts.length, 4)
})

test('supported exit envelopes work, embedded exit-code text does not control the status', async () => {
  const body = 'Process exited with code 1\nsecret'
  const first = 'Chunk ID: xyz\nWall time: 1 seconds\nProcess exited with code 0\nOriginal token count: 18\nOutput:\n' + body
  const second = JSON.stringify({ output: body, metadata: { exit_code: 0 } })
  const output = (call_id, output) => event({ type: 'function_call_output', call_id, output })
  const report = await run(call('a'), output('a', first), call('b'), output('b', second))
  assert.equal(report.coverage.confirmed_pairs, 1)
  const other = await run(call('a'), output('a', 'untrusted\n' + first), ...read(2))
  assert.equal(other.coverage.unsupported, 1)
  assert.deepEqual(other.findings, [])
})

test('unknown output, unmatched results and clean sessions expose coverage without monetary guesses', async () => {
  const report = await run(result('0'), call('a'), event({ type: 'function_call_output', call_id: 'a', output: 'plain' }))
  assert.equal(report.coverage.unmatched, 1)
  assert.equal(report.coverage.unsupported, 1)
  assert.equal(report.measurement.status, 'unknown')
  assert.equal(report.tokens, null)
  assert.equal(report.estimated_cost, null)
  assert.equal(report.subscription_debit, null)
  assert.match(renderDoctor(report), /No supported pattern/)
})

test('no commands, output, IDs, file names, credentials, raw paths, hashes or quota balances in either renderer', async () => {
  const report = await run(...read(1), ...read(2), ...failed(3), ...failed(4), ...failed(5),
    event({ type: 'token_count', rate_limits: { credits: { balance: 975316 } } }, 'event_msg'))
  const plain = JSON.stringify(report) + renderDoctor(report)
  for (const value of ['hidden', 'thread-', 'private', '975316', process.cwd(), 'cat ', 'exec_command']) {
    assert.equal(plain.includes(value), false)
  }
  assert.doesNotMatch(plain, /[0-9a-f]{64}/)
})

test('a fixed prefix ignores future evidence and large-output threshold is inclusive', async () => {
  const limited = await diagnose(demoLines(), { through: 6 })
  assert.equal(limited.findings.length, 0)
  assert.equal(limited.measurement.status, 'incomplete')
  const report = await run(...pair(1, 'cat x', 'x'.repeat(8191)), ...pair(2, 'cat y', 'x'.repeat(8192)))
  assert.deepEqual(report.findings.map(f => f.evidence.bytes), [8192])
})
