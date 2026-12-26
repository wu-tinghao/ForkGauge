import test from 'node:test'
import assert from 'node:assert/strict'
import { win32, posix } from 'node:path'
import { Readable } from 'node:stream'
import { createInterface } from 'node:readline'
import { analyze } from './usage.mjs'

const header = (extra = {}) => ({ type: 'session_meta', payload: { cwd: process.cwd(), ...extra } })
const tokens = total_tokens => ({ total_tokens, input_tokens: total_tokens - 1, output_tokens: 1 })
const snapshot = total_tokens => ({ total_tokens })
const record = (id, total, delta, extra = {}) => ({
  type: 'token_usage_record',
  payload: { response_id: id, thread_token_usage: total, usage: delta, ...extra }
})
const count = (total, delta) => ({
  type: 'event_msg',
  payload: { type: 'token_count', info: { total_token_usage: total, last_token_usage: delta } }
})
const read = cmd => ({
  type: 'response_item',
  payload: { type: 'function_call', name: 'exec_command', arguments: JSON.stringify({ cmd }) }
})
const lines = events => events.map(event => JSON.stringify(event))
const run = (...events) => analyze(lines([header(), ...events]))
const first = record('first', tokens(10), tokens(10))
const second = record('second', snapshot(25), tokens(15))
const start = count(tokens(10), tokens(10))
const end = count(snapshot(25), tokens(15))

test('both streams agree without adding cached or reasoning tokens twice', async () => {
  const full = { ...tokens(10), cached_input_tokens: 4, reasoning_output_tokens: 1 }
  const report = await run(record('one', full, full), count(full, full), count(full, full))
  assert.equal(report.measurement.status, 'verified')
  assert.equal(report.tokens.total_tokens, 10)
  assert.equal(report.uncached_input, 5)
  assert.equal(report.duplicates, 0)
})

test('either stream may stop early, only the longer observed snapshot is identified', async () => {
  for (const tail of [second, end]) {
    const report = await run(first, start, tail)
    assert.equal(report.measurement.status, 'incomplete')
    assert.equal(report.tokens, null)
    assert.equal(report.measurement.observed_total, 25)
    assert.equal(report.source, tail === second ? 'token_usage_record' : 'token_count')
  }
})

test('unrelated cumulative endpoints are not ordered by size', async () => {
  const report = await run(first, count(tokens(40), tokens(40)))
  assert.equal(report.measurement.status, 'conflict')
  assert.equal(report.tokens, null)
  assert.equal(report.source, null)
  assert.equal(report.sources.record_total, 10)
  assert.equal(report.sources.count_total, 40)
})

test('equal totals with conflicting components or response values are ambiguous', async () => {
  const other = { total_tokens: 10, input_tokens: 8, output_tokens: 2 }
  for (const event of [count(other, other), record('first', other, other), record('first', tokens(20), tokens(20))]) {
    const report = await run(first, event)
    assert.equal(report.measurement.status, 'conflict')
    assert.equal(report.tokens, null)
  }
})

test('a missing field differs from a conflicting field', async () => {
  const report = await run(first, count(snapshot(10)))
  assert.equal(report.measurement.status, 'verified')
  assert.equal(report.tokens.cached_input_tokens, null)
  assert.equal(report.measurement.partial_fields, true)
})

test('both sources can supply the more complete set of fields without mixing values', async () => {
  const report = await run(record('partial', snapshot(10)), start)
  assert.equal(report.tokens.input_tokens, 9)
  assert.equal(report.source, 'token_count')
  const partial = await run(record('partial', snapshot(10)), count(snapshot(10)))
  assert.equal(partial.tokens.total_tokens, 10)
  assert.equal(partial.tokens.input_tokens, null)
  assert.equal(partial.cache_fraction, null)
})

test('a cumulative component reset blocks later increments even if the total increases', async () => {
  const report = await run(first, record('reset', { total_tokens: 12, input_tokens: 5, output_tokens: 7 }),
    record('tail', null, tokens(15)))
  assert.equal(report.measurement.status, 'discontinuous')
  assert.equal(report.sources.record_total, 10)
  assert.equal(report.tokens, null)
})

test('pure increments with stable identity deduplicate but anonymous copies remain uncertain', async () => {
  const step = record('only', null, tokens(10))
  const report = await run(step, step, record('next', null, tokens(15)))
  assert.equal(report.tokens.total_tokens, 25)
  const anonymous = { ...record(null, null, tokens(10)), timestamp: '2026-12-26T10:00:00Z' }
  const replay = await run(anonymous, anonymous)
  assert.equal(replay.measurement.status, 'incomplete')
  assert.equal(replay.duplicates, 1)
  assert.equal(replay.measurement.observed_total, 10)
})

test('switching thread without a meta ID blocks attribution', async () => {
  const report = await run(record('a', tokens(10), tokens(10), { thread_id: 'original' }),
    record('b', snapshot(25), tokens(15), { thread_id: 'branch' }))
  assert.equal(report.measurement.status, 'inherited')
  assert.equal(report.tokens, null)
})

test('matching endpoints cannot mask contradictory intermediate input and output', async () => {
  const other = { total_tokens: 10, input_tokens: 8, output_tokens: 2 }
  const final = { total_tokens: 25, input_tokens: 22, output_tokens: 3 }
  const report = await run(first, count(other, other),
    record('second', final, { ...tokens(15), input_tokens: 13, output_tokens: 2 }), count(final, tokens(15)))
  assert.equal(report.measurement.status, 'conflict')
  assert.equal(report.tokens, null)
  assert.deepEqual(report.context.points, [])
})

test('missing middle event cannot be silently repaired by matching endpoints', async () => {
  const report = await run(first, start, second, count(snapshot(25), tokens(5)))
  assert.equal(report.measurement.status, 'incomplete')
  assert.equal(report.tokens, null)
  assert.deepEqual(report.sources.other_issues, [[5, 'gap_or_inherited_total']])
})

test('an unfinished task or corrupt tail prevents verification', async () => {
  const task = type => ({ type: 'event_msg', payload: { type } })
  const events = [header(), task('task_started'), first, start, task('task_complete')]
  assert.equal((await analyze(lines(events), 4)).measurement.status, 'incomplete')
  assert.equal((await analyze(lines(events))).measurement.status, 'verified')
  assert.equal((await analyze([...lines(events), '{"type":'])).measurement.status, 'incomplete')
})

test('a marked fork never attributes an inherited snapshot to the child', async () => {
  const report = await analyze(lines([header({ forked_from_id: 'origin' }), first, start, second, end]))
  assert.equal(report.measurement.observed_total, null)
  assert.deepEqual(report.context.points, [])
  assert.equal(report.uncached_input, null)
})

test('invalid combined deltas and zero-valued counters remain distinct', async () => {
  const zero = { input_tokens: 0, output_tokens: 0, total_tokens: 0 }
  assert.equal((await run(record('zero', zero, zero), count(zero, zero))).tokens.total_tokens, 0)
  const bad = await run(record('bad', null, { input_tokens: -1, output_tokens: 1, total_tokens: 0 }))
  assert.equal(bad.tokens, null)
  assert.ok(bad.issues.some(([, code]) => code === 'invalid_delta'))
})

test('BOM, extended drive and UNC paths, sibling directories and case rules', async () => {
  for (const cwd of ['C:\\Team\\Data', '\\\\server\\share\\Data']) {
    const extended = win32.toNamespacedPath(cwd)
    const rows = lines([header({ cwd: extended }), read('cat notes.md'), read('cat .\\NOTES.md')])
    rows[0] = '\uFEFF' + rows[0]
    const report = await analyze(rows, Infinity, { paths: win32, cwd })
    assert.equal(report.reads.repeats.length, 1)
    await assert.rejects(analyze(lines([header({ cwd: cwd + '-other' })]), Infinity, { paths: win32, cwd }))
  }
  const cwd = '/Users/example/Project'
  await assert.rejects(analyze(lines([header({ cwd: cwd.toLowerCase() })]), Infinity, { paths: posix, cwd }))
})

test('single source works, malformed lines and missing events degrade confidence', async () => {
  const single = await run(first, first, second)
  assert.equal(single.measurement.status, 'single_source')
  assert.equal(single.tokens.total_tokens, 25)
  assert.equal(single.duplicates, 1)
  for (const report of [await run(first, count()), await analyze([...lines([header(), first]), '{'])]) {
    assert.equal(report.measurement.status, 'incomplete')
    assert.equal(report.tokens, null)
  }
  assert.equal((await run(count())).measurement.status, 'unknown')
})

test('reset freezes the trusted prefix even after the counter overtakes it', async () => {
  const report = await run(first, start, record('reset', tokens(3), tokens(3)),
    count(tokens(3), tokens(3)), record('new', snapshot(30), tokens(27)), count(snapshot(30), tokens(27)))
  assert.equal(report.measurement.status, 'discontinuous')
  assert.equal(report.tokens, null)
  assert.equal(report.sources.record_total, 10)
  assert.equal(report.context.points.length, 0)
  assert.deepEqual(report.issues[0], [4, 'rollback_or_replay'])
})

test('fork markers and foreign thread records prevent attribution of inherited usage', async () => {
  for (const extra of [{ forked_from_id: 'parent' }, { forked_from: 'parent' }, { source: { subagent: { thread_spawn: { parent_thread_id: 'parent' } } } }]) {
    const report = await analyze(lines([header({ id: 'child', ...extra }), first, start]))
    assert.equal(report.measurement.status, 'inherited')
    assert.equal(report.tokens, null)
    assert.ok(!JSON.stringify(report).includes('parent'))
  }
  const mixed = await analyze(lines([header({ id: 'child' }), record('old', tokens(10), tokens(10), { thread_id: 'parent' }), second]))
  assert.equal(mixed.measurement.status, 'inherited')
  assert.equal(mixed.tokens, null)
})

test('gaps, invalid values, anonymous increments and broken snapshots are uncertain', async () => {
  for (const event of [record('gap', tokens(50), tokens(10)), record(null, null, tokens(10)),
    record('bad', { ...tokens(10), total_tokens: 19 }, tokens(10)),
    record('bad', { ...tokens(10), cached_input_tokens: 11 }, tokens(10)),
    record('bad', { total_tokens: -1 }, tokens(10))]) {
    const report = await run(event)
    assert.equal(report.measurement.status, 'incomplete')
    assert.equal(report.tokens, null)
  }
})

test('fixed cutoff, project guard and multiple session rejection', async () => {
  const report = await analyze(lines([header(), first, start, second]), 3)
  assert.equal(report.tokens.total_tokens, 10)
  assert.equal(report.measurement.scope, 'prefix')
  await assert.rejects(analyze(lines([header({ cwd: 'relative' })])))
  await assert.rejects(run(header()))
  await assert.rejects(analyze(lines([header()]), 2))
})

test('streamed JSONL handles LF and CRLF, BOM and a final line without newline', async () => {
  for (const newline of ['\n', '\r\n']) {
    const text = '\uFEFF' + lines([header(), first, start, second, end]).join(newline)
    const input = Readable.from([text.slice(0, text.indexOf(newline) + 1), text.slice(text.indexOf(newline) + 1)])
    const report = await analyze(createInterface({ input, crlfDelay: Infinity }))
    assert.equal(report.lines, 5)
    assert.equal(report.tokens.total_tokens, 25)
    assert.equal(report.measurement.status, 'verified')
  }
})

test('syntactically valid non-events cannot hide a damaged tail', async () => {
  for (const text of ['null', '{}', '[]']) {
    const report = await analyze([...lines([header(), first, start]), text])
    assert.deepEqual(report.malformed, [4])
    assert.equal(report.measurement.status, 'incomplete')
  }
})

for (const [name, paths, cwd] of [
  ['Windows', win32, 'C:\\Research Team\\项目'],
  ['Linux', posix, '/home/team/项目'],
  ['macOS', posix, '/Users/team/项目']
]) {
  test(`${name} path normalization, ranges, edit barrier and privacy`, async () => {
    const absolute = paths.join(cwd, 'notes.md')
    const events = [header({ cwd }), read("head -n 3 './notes.md'"), read('head -n 4 notes.md'),
      read(`head -n 3 '${absolute}'`), read('echo changed > notes.md'), read('head -n 3 notes.md'),
      read('head -n 3 ../outside'), read('head -n 3 ../outside'), read('head -n 3 NOTES.md')]
    const report = await analyze(lines(events), Infinity, { paths, cwd })
    assert.deepEqual(report.reads.repeats.map(item => item.intervening_change_possible),
      paths === win32 ? [false, true, true] : [false, true])
    assert.equal(report.reads.recognized, 5)
    assert.ok(!JSON.stringify(report).includes('notes'))
    assert.ok(!JSON.stringify(report).includes(cwd))
  })
}
