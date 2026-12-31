import test from 'node:test'
import assert from 'node:assert/strict'
import { appendFile, mkdtemp, mkdir, writeFile, utimes } from 'node:fs/promises'
import os from 'node:os'
import { spawn, execFileSync } from 'node:child_process'
import { createInterface } from 'node:readline'
import { once } from 'node:events'
import { fileURLToPath } from 'node:url'
import path from 'node:path'
import { createLiveMonitor, discoverSession, inspectSession, inspectRecent, recentSessions,
  liveSnapshot, shortLabel } from '../src/live.mjs'

const usage = total => ({
  input_tokens: total - 50, cached_input_tokens: 100, output_tokens: 50,
  reasoning_output_tokens: 0, total_tokens: total
})

function sessionLines(total = 350) {
  const id = '00000000-0000-4000-8000-000000000001'
  const body = usage(total)
  return [
    JSON.stringify({ type: 'session_meta', payload: { cwd: 'C:\\sample', id } }),
    JSON.stringify({ type: 'event_msg', payload: { type: 'task_started', turn_id: 't1' } }),
    JSON.stringify({ type: 'event_msg', payload: { type: 'token_count',
      info: { last_token_usage: body, total_token_usage: body } } }),
    JSON.stringify({ type: 'token_usage_record', payload: { thread_id: id, response_id: 'r1',
      usage: body, thread_token_usage: body } }),
    JSON.stringify({ type: 'event_msg', payload: { type: 'task_complete', turn_id: 't1' } })
  ].join('\n') + '\n'
}

async function temporary() {
  const root = await mkdtemp(path.join(os.tmpdir(), 'forkgauge-live-'))
  return root
}

test('short labels hide the full session path and keep a usable date and no thread ID', () => {
  assert.equal(shortLabel('rollout-2025-01-02T03-04-05-00000000-0000-4000-8000-000000000001.jsonl'),
    '25/01/02 03:04:05')
  assert.ok(!shortLabel('rollout-2025-01-02T03-04-05-00000000-0000-4000-8000-000000000001.jsonl').includes('\\'))
})

test('recent list is metadata only, selection remains pinned and drafting is opt-in', async () => {
  const root = await temporary()
  const env = { CODEX_HOME: root, FORKGAUGE_WINDOW: 'fixture', CODEX_THREAD_ID: '00000000-0000-4000-8000-000000000001' }
  await mkdir(path.join(root, 'sessions'))
  const file = path.join(root, 'sessions', 'rollout-2025-01-02T03-04-05-' + env.CODEX_THREAD_ID + '.jsonl')
  const other = path.join(root, 'sessions', 'rollout-other.jsonl')
  const event = payload => JSON.stringify({ type: 'event_msg', payload })
  const lines = sessionLines().trim().split('\n')
  lines.splice(2, 0, event({ type: 'user_message', message: 'summarize some material' }),
    event({ type: 'agent_message', phase: 'commentary', message: 'internal progress' }))
  lines[lines.length - 1] = event({ type: 'task_complete', turn_id: 't1', last_agent_message: 'final notes' })
  await writeFile(file, lines.join('\n'))
  await writeFile(other, 'unreadable unrelated data')
  const list = await recentSessions(env)
  assert.equal(list.items.length, 1)
  assert.equal(list.pinned, true)
  assert.doesNotMatch(JSON.stringify(list), /00000000-|summarize|rollout|\.jsonl|other|sessions|final notes/)
  const key = list.items[0].key
  const normal = await inspectRecent(key, false, env)
  assert.equal(normal.total, 350)
  assert.doesNotMatch(JSON.stringify(normal), /summarize|progress|final notes/)
  const selected = await inspectRecent(key, true, env)
  assert.deepEqual(selected.draft, { request: 'summarize some material', reply: 'final notes' })
  await assert.rejects(inspectRecent(key, true, { ...env, FORKGAUGE_WINDOW: 'other' }))
  await appendFile(file, '\n' + event({ type: 'task_started', turn_id: 't2' }) + '\n' +
    event({ type: 'user_message', message: 'new goal' }))
  assert.deepEqual((await inspectRecent(key, true, env)).draft, { request: 'new goal', reply: '' })
  await writeFile(file, sessionLines().replaceAll(env.CODEX_THREAD_ID, 'wrong-thread'))
  await assert.rejects(inspectRecent(key, false, env))
  assert.equal((await recentSessions({ ...env, CODEX_THREAD_ID: '' })).items.length, 2)
})

test('most expensive checked turn uses increments, counts once and withholds incomplete turns', async () => {
  const first = sessionLines(500).trim().split('\n')
  const next = sessionLines(350).trim().split('\n').slice(1).map(line => JSON.parse(line.replaceAll('t1', 't2').replaceAll('r1', 'r2')))
  const total = Object.fromEntries(Object.entries(usage(500)).map(([key, value]) => [key, value + usage(350)[key]]))
  next[1].payload.info.total_token_usage = next[2].payload.thread_token_usage = total
  const second = next.map(row => JSON.stringify(row))
  const result = await inspectSession([...first, ...second, second.at(-1)])
  assert.equal(result.total, 850)
  assert.deepEqual(result.peakRound, { from: 2, to: 5, turn: 1, requests: 1, tokens: 500, input: 450,
    durationMs: null, checked: 2 })
  assert.equal((await inspectSession([...first, ...second.slice(0, -1)])).peakRound.checked, 1)
  assert.equal((await inspectSession(first.slice(0, -1))).peakRound, null)
  assert.equal((await inspectSession([...first.slice(0, -1), 'invalid', first.at(-1)])).peakRound, null)
})

test('discovery prefers the current thread over a newer unrelated session', async () => {
  const root = await temporary()
  await mkdir(path.join(root, '2026', '12', '26'), { recursive: true })
  const current = '00000000-0000-4000-8000-000000000001'
  const currentFile = path.join(root, '2026', '12', '26', `rollout-2025-01-02T03-04-05-${current}.jsonl`)
  const otherFile = path.join(root, '2026', '12', '26', 'rollout-2025-01-02T06-07-08-00000000-0000-4000-8000-000000000002.jsonl')
  await writeFile(currentFile, sessionLines())
  await writeFile(otherFile, sessionLines())
  const past = new Date('2026-12-26T14:00:00Z')
  const future = new Date('2026-12-26T20:00:00Z')
  await utimes(currentFile, past, past)
  await utimes(otherFile, future, future)
  const found = await discoverSession({ env: { CODEX_THREAD_ID: current, USERPROFILE: '' }, root })
  assert.equal(found.detected, 'current')
  assert.equal(found.file, currentFile)
  const fallback = await discoverSession({ env: { USERPROFILE: '' }, root })
  assert.equal(fallback.detected, 'latest')
  assert.equal(fallback.file, otherFile)
})

test('a synthetic live session reconciles both sources and derives tasks without collaboration', async () => {
  const root = await temporary()
  await mkdir(path.join(root, '2026', '12', '26'), { recursive: true })
  const file = path.join(root, '2026', '12', '26',
    'rollout-2025-01-02T03-04-05-00000000-0000-4000-8000-000000000001.jsonl')
  await writeFile(file, sessionLines())
  const report = await liveSnapshot({ env: { CODEX_THREAD_ID: '00000000-0000-4000-8000-000000000001' }, root })
  assert.equal(report.kind, 'live')
  assert.equal(report.available, true)
  assert.equal(report.status, 'verified')
  assert.equal(report.total, 350)
  assert.equal(report.tasks.completed, 1)
  assert.equal(report.efficiency.tokensPerTask, 350)
  assert.equal(report.collaboration.used, false)
  assert.doesNotMatch(JSON.stringify(report), new RegExp(root.replace(/\\/g, '\\\\')))
})

test('unchanged files return a lightweight snapshot without re-reading the session', async () => {
  const root = await temporary()
  await mkdir(path.join(root, '2026', '12', '26'), { recursive: true })
  const file = path.join(root, '2026', '12', '26',
    'rollout-2025-01-02T03-04-05-00000000-0000-4000-8000-000000000001.jsonl')
  await writeFile(file, sessionLines())
  const env = { CODEX_THREAD_ID: '00000000-0000-4000-8000-000000000001' }
  const monitor = createLiveMonitor({ env, root })
  assert.equal((await monitor.poll()).total, 350)
  const second = await monitor.poll()
  assert.equal(second.unchanged, true)
  assert.equal(second.total, undefined)
})

test('context fill derives a bounded compaction note only when the window is known', async () => {
  const root = await temporary()
  await mkdir(path.join(root, '2026', '12', '26'), { recursive: true })
  const id = '00000000-0000-4000-8000-000000000001'
  const body = usage(850)
  const lines = [
    JSON.stringify({ type: 'session_meta', payload: { cwd: 'C:\\sample', id } }),
    JSON.stringify({ type: 'event_msg', payload: { type: 'token_count',
      info: { last_token_usage: body, total_token_usage: body, model_context_window: 1000 } } }),
    JSON.stringify({ type: 'token_usage_record', payload: { thread_id: id, response_id: 'r1',
      usage: body, thread_token_usage: body } })
  ].join('\n') + '\n'
  const file = path.join(root, '2026', '12', '26',
    'rollout-2025-01-02T03-04-05-00000000-0000-4000-8000-000000000001.jsonl')
  await writeFile(file, lines)
  const report = await liveSnapshot({ env: { CODEX_THREAD_ID: '00000000-0000-4000-8000-000000000001' }, root })
  assert.equal(report.status, 'verified')
  assert.equal(report.contextAdvice.level, 'high')
  assert.equal(report.contextAdvice.ratio, 0.8)
  assert.equal(report.contextAdvice.window, 1000)
  assert.equal(report.advisor.decision, 'handoff')
  assert.ok(report.advisor.breakEven.length > 0)
})

test('an empty sessions directory reports no session without leaking the path', async () => {
  const root = await temporary()
  const report = await liveSnapshot({ env: {}, root })
  assert.equal(report.kind, 'live')
  assert.equal(report.available, false)
  assert.equal(report.reason, 'no-session')
  assert.doesNotMatch(JSON.stringify(report), new RegExp(root.replace(/\\/g, '\\\\')))
})

const thread = '00000000-0000-4000-8000-000000000001'
const rollout = 'rollout-2025-01-02T03-04-05-' + thread + '.jsonl'
const signal = (type, turn_id, fields = {}) => JSON.stringify({ type: 'event_msg', payload: { type, turn_id, ...fields } })
const prefix = () => sessionLines().trim().split('\n').slice(0, -1)

test('live and manual use the same report; progress is provisional until a turn is closed', async () => {
  const root = await temporary()
  const monitor = createLiveMonitor({ env: { CODEX_THREAD_ID: thread }, root })
  const file = path.join(root, rollout)
  assert.equal((await monitor.poll()).reason, 'thread-missing')
  await writeFile(file, '')
  assert.equal((await monitor.poll()).reason, 'waiting')
  const text = prefix().join('\r\n') + '\r\n'
  await appendFile(file, text)
  const active = await monitor.poll()
  assert.equal(active.status, 'incomplete')
  assert.equal(active.total, null)
  assert.equal(active.provisional, 350)
  assert.equal(active.round.tokens, 350)
  assert.equal(active.efficiency.tokensPerTask, null)
  const tail = Buffer.from(signal('task_complete', 't1', { duration_ms: 1200, last_agent_message: '不应保留' }) + '\n')
  const split = tail.indexOf('不') + 1
  await appendFile(file, tail.subarray(0, split))
  const pending = await monitor.poll()
  assert.equal(pending.pending, true)
  assert.equal(pending.provisional, null)
  assert.equal(pending.round, null)
  await appendFile(file, tail.subarray(split))
  const closed = await monitor.poll()
  assert.equal(closed.parsedBytes, tail.length)
  assert.equal(closed.provisional, null)
  assert.equal(closed.tasks.meanDurationMs, 1200)
  const manual = await inspectSession([...prefix(), tail.toString().trim()])
  for (const key of Object.keys(manual).filter(key => key !== 'kind')) assert.deepEqual(closed[key], manual[key])
  assert.doesNotMatch(JSON.stringify(closed), /不应保留|00000000|sample|t1|jsonl/)
})

test('monitor never falls back across a pinned thread or returns raw labels and errors', async () => {
  const root = await temporary()
  const file = path.join(root, rollout)
  await writeFile(file, sessionLines())
  assert.equal(shortLabel('rollout-private-name.jsonl'), '本机会话')
  for (const id of [thread.slice(0, -1) + '2', thread + 'x']) {
    const reply = await liveSnapshot({ env: { CODEX_THREAD_ID: id }, root })
    assert.equal(reply.available, false)
    assert.doesNotMatch(JSON.stringify(reply), /00000000|rollout|sample/)
  }
  await writeFile(file, sessionLines().replace(thread, 'wrong-header'))
  assert.equal((await liveSnapshot({ env: { CODEX_THREAD_ID: thread }, root })).available, false)
  assert.equal((await liveSnapshot({ env: { CODEX_HOME: '//remote/share' } })).available, false)
})

test('rollover and same-size fallback sessions reset the meter, including rewrites followed by growth', async () => {
  const root = await temporary()
  const first = path.join(root, rollout)
  const second = path.join(root, rollout.replace('03-04-05','06-07-08'))
  const when = new Date('2025-01-02T05:00:00Z')
  const monitor = createLiveMonitor({ env: {}, root })
  await writeFile(first, sessionLines(350))
  await utimes(first, when, when)
  assert.equal((await monitor.poll()).total, 350)
  await writeFile(second, sessionLines(370))
  await utimes(second, when, when)
  const changed = await monitor.poll()
  assert.equal(changed.newSession, true)
  assert.equal(changed.total, 370)
  await writeFile(second, sessionLines(400) + signal('task_complete', 't1') + '\n')
  assert.equal((await monitor.poll()).total, 400)
  await writeFile(second, sessionLines(210))
  assert.equal((await monitor.poll()).total, 210)
})

test('turn identities deduplicate completions and treat cancelled and ambiguous turns conservatively', async () => {
  const ended = signal('task_complete', 't1')
  const duplicate = await inspectSession([...prefix(), ended, ended])
  assert.equal(duplicate.tasks.completed, 1)
  assert.equal(duplicate.tasks.open, 0)
  assert.equal(duplicate.efficiency.tokensPerTask, 350)
  const cancelled = await inspectSession([...prefix(), signal('turn_aborted', 't1')])
  assert.equal(cancelled.tasks.open, 0)
  assert.equal(cancelled.tasks.aborted, 1)
  assert.equal(cancelled.efficiency.tokensPerTask, null)
  const incomplete = await inspectSession([...prefix(), ended, signal('task_complete', 'unknown')])
  assert.equal(incomplete.tasks.uncertain, true)
  assert.equal(incomplete.efficiency.tokensPerTask, null)
})

test('earlier compaction gaps never become a session total, while aligned newer deltas remain visible', async () => {
  const lines = prefix()
  const first = JSON.parse(lines[3])
  first.payload.thread_token_usage = first.payload.usage = usage(410)
  lines[3] = JSON.stringify(first)
  lines.push(JSON.stringify({ type: 'compacted' }), signal('task_complete', 't1'), signal('task_started', 't2'))
  const turn = (delta, base) => ({ input_tokens: base - 50 + delta, cached_input_tokens: 100, output_tokens: 50,
    reasoning_output_tokens: 0, total_tokens: base + delta })
  const step = amount => ({ input_tokens: amount, output_tokens: 0, total_tokens: amount, cached_input_tokens: 0 })
  const count = amount => signal('token_count', 't2', { info: { last_token_usage: step(amount), total_token_usage: turn(amount, 350) } })
  const record = JSON.stringify({ type: 'token_usage_record', payload: { response_id: 'r2', turn_id: 't2',
    usage: step(20), thread_token_usage: turn(20, 410) } })
  const good = await inspectSession([...lines, record, count(20)])
  assert.equal(good.status, 'conflict')
  assert.equal(good.total, null)
  assert.equal(good.provisional, null)
  assert.equal(good.divergence.nearby_marker, 5)
  assert.equal(good.round.tokens, 20)
  assert.equal(good.round.input, 20)
  assert.equal(good.advisor.decision, 'insufficient')
  assert.equal((await inspectSession([...lines, record, count(30)])).round, null)
  assert.equal((await inspectSession([...lines, record])).round, null)
  assert.equal((await inspectSession([...lines, record, count(20), 'bad'])).round, null)
  assert.equal((await inspectSession([...lines, record, count(20), JSON.stringify({ type: 'compacted' })])).round, null)
})

test('a multi-chunk event does not escape as a model or identifier', async () => {
  const raw = JSON.stringify({ type: 'world_state', payload: { state: {
    collaboration_mode: { model: 'sensitive-model' }, label: '中'.repeat(70000) } } })
  const root = await temporary()
  await writeFile(path.join(root, rollout), sessionLines() + raw + '\n')
  const reply = await liveSnapshot({ env: {}, root })
  assert.equal(reply.total, 350)
  assert.doesNotMatch(JSON.stringify(reply), /sensitive-model|中中中|00000000/)
})

test('desktop pipe tracks a synthetic log through EOF and keeps identity local to a single window', { timeout: 12000 }, async () => {
  const home = await temporary()
  const root = path.join(home, 'sessions')
  await mkdir(root)
  const file = path.join(root, rollout)
  const bridge = fileURLToPath(new URL('../src/workbench.mjs', import.meta.url))
  const env = { CODEX_THREAD_ID: thread, CODEX_HOME: home, FORKGAUGE_WINDOW: 'example-window', SystemRoot: process.env.SystemRoot }
  const watch = spawn(process.execPath, [bridge, '--watch'], { env, windowsHide: true })
  const closed = once(watch, 'close')
  const output = createInterface({ input: watch.stdout })[Symbol.asyncIterator]()
  async function poll() {
    watch.stdin.write('next\n')
    const line = (await output.next()).value
    assert.doesNotMatch(line, /sample|00000000-|example-window|jsonl|private-content/)
    return JSON.parse(line)
  }
  try {
    assert.equal((await poll()).reason, 'thread-missing')
    await writeFile(file, '')
    assert.equal((await poll()).reason, 'waiting')
    await appendFile(file, prefix().join('\n') + '\n')
    assert.equal((await poll()).provisional, 350)
    const last = signal('task_complete', 't1', { last_agent_message: 'private-content' })
    await appendFile(file, last)
    assert.equal((await poll()).pending, true)
    await appendFile(file, '\n')
    const report = await poll()
    assert.equal(report.total, 350)
    assert.equal(report.matchKey.length, 64)
    assert.equal((await poll()).unchanged, true)
    const copy = path.join(root, 'copy.jsonl')
    await writeFile(copy, sessionLines())
    function key(scope) {
      return JSON.parse(execFileSync(process.execPath, [bridge], { input: JSON.stringify({ action: 'session', path: copy }),
        env: { ...env, FORKGAUGE_WINDOW: scope }, encoding: 'utf8' })).matchKey
    }
    assert.equal(key(env.FORKGAUGE_WINDOW), report.matchKey)
    assert.notEqual(key('second-window'), report.matchKey)
    assert.equal(key(''), undefined)
  } finally { watch.stdin.end() }
  assert.equal((await closed)[0], 0)
})
