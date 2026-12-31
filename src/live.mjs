import path from 'node:path'
import os from 'node:os'
import { open, readdir, lstat } from 'node:fs/promises'
import { StringDecoder } from 'node:string_decoder'
import { createHash } from 'node:crypto'
import { createDoctor } from './doctor.mjs'
import { createFlowDraft, renderDraft } from './draft.mjs'
import { requireValue, sessionLines } from './input.mjs'
import { adviceFor, modes, thresholds } from './advisor.mjs'

export const maxLiveBytes = 64 * 1024 * 1024
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const localRoot = directory => typeof directory === 'string' && path.isAbsolute(directory) && !/^[\\/]{2}/.test(directory)

export function sessionsRoot(env = process.env) {
  const base = env.CODEX_HOME || path.join(env.USERPROFILE || os.homedir(), '.codex')
  requireValue(localRoot(base), 'Local home required')
  return path.join(base, 'sessions')
}

export function shortLabel(filename) {
  const match = path.basename(filename).match(/^rollout-(\d{2})(\d{2}-\d{2}-\d{2})T(\d{2}-\d{2}-\d{2})-/i)
  return match ? match[2].replaceAll('-', '/') + ' ' + match[3].replaceAll('-', ':') : '本机会话'
}

export function currentThread(env) {
  if (!env.CODEX_THREAD_ID) return null
  requireValue(uuid.test(env.CODEX_THREAD_ID), 'Invalid thread')
  return env.CODEX_THREAD_ID.toLowerCase()
}

export async function* walk(directory, depth = 0) {
  let entries
  try {
    const info = await lstat(directory)
    if (!info.isDirectory() || info.isSymbolicLink()) return
    entries = await readdir(directory, { withFileTypes: true })
  } catch (error) {
    if (error.code !== 'ENOENT') throw error
    return
  }
  for (const entry of entries) {
    if (entry.isSymbolicLink()) continue
    const full = path.join(directory, entry.name)
    if (entry.isDirectory() && depth < 3 && (depth === 0 ? /^\d{4}$/ : /^\d{2}$/).test(entry.name))
      yield* walk(full, depth + 1)
    else if (entry.isFile() && /^rollout-.*\.jsonl$/i.test(entry.name)) yield full
  }
}

export async function fileInfo(file, detected) {
  try {
    const info = await lstat(file)
    if (!info.isFile() || info.isSymbolicLink()) return null
    return { file, detected, label: shortLabel(file), size: info.size, mtimeMs: info.mtimeMs,
      ctimeMs: info.ctimeMs, identity: [info.dev, info.ino, info.birthtimeMs].join(':') }
  } catch (error) {
    if (error.code !== 'ENOENT') throw error
    return null
  }
}

export async function discoverSession({ env = process.env, root = null } = {}) {
  const directory = root ?? sessionsRoot(env)
  requireValue(localRoot(directory), 'Local sessions required')
  const thread = currentThread(env)
  let latest = null
  for await (const file of walk(directory)) {
    if (thread && !path.basename(file).toLowerCase().endsWith('-' + thread + '.jsonl')) continue
    const candidate = await fileInfo(file, thread ? 'current' : 'latest')
    if (candidate && (!latest || candidate.mtimeMs > latest.mtimeMs ||
        (candidate.mtimeMs === latest.mtimeMs && candidate.file > latest.file))) latest = candidate
  }
  return latest
}

async function recentFiles(env) {
  const thread = currentThread(env)
  const scope = env.FORKGAUGE_WINDOW
  requireValue(typeof scope === 'string' && scope.length > 0, 'Window required')
  const found = []
  for await (const file of walk(sessionsRoot(env))) {
    if (thread && !path.basename(file).toLowerCase().endsWith('-' + thread + '.jsonl')) continue
    const info = await fileInfo(file, thread ? 'current' : 'latest')
    if (!info?.size) continue
    const key = createHash('sha256').update([scope, file, info.identity].join('\0')).digest('hex')
    found.push({ ...info, key })
  }
  return found.sort((left, right) => right.mtimeMs - left.mtimeMs).slice(0, thread ? 1 : 8)
}

export async function recentSessions(env = process.env) {
  const files = await recentFiles(env)
  return { pinned: Boolean(currentThread(env)), items: files.map(({ key, label, size, mtimeMs }) =>
    ({ key, label, size, modified: Math.trunc(mtimeMs) })) }
}

export async function inspectRecent(key, handoff = false, env = process.env) {
  const selected = (await recentFiles(env)).find(item => item.key === key)
  requireValue(selected, 'List changed')
  return inspectSession(sessionLines(selected.file), false, { thread: currentThread(env), handoff,
    scope: env.FORKGAUGE_WINDOW })
}

export function doctorFor(head, thread = null, scope = process.env.FORKGAUGE_WINDOW) {
  const record = JSON.parse(head.replace(/^\uFEFF/, ''))
  const payload = record?.payload
  const cwd = payload?.cwd
  const id = payload?.id ?? payload?.session_id ?? payload?.thread_id
  requireValue(record?.type === 'session_meta' && typeof cwd === 'string', 'No session directory')
  requireValue(!thread || (typeof id === 'string' && id.toLowerCase() === thread), 'Thread mismatch')
  const paths = /^(?:[a-z]:[\\/]|\\\\)/i.test(cwd) ? path.win32 : path.posix
  requireValue(paths.isAbsolute(cwd), 'Missing absolute session directory')
  const collector = createFlowDraft()
  const doctor = createDoctor({ cwd, paths, lang: 'zh', onRound: collector.onRound })
  doctor.workflow = collector.finish
  if (scope && typeof id === 'string' && id.trim()) {
    doctor.matchKey = createHash('sha256').update(scope).update('\0').update(id.trim().toLowerCase()).digest('hex')
  }
  return doctor
}

function cue(finding) {
  const evidence = finding.evidence
  const lines = evidence.attempts?.flat() ?? evidence.pairs?.[0] ?? [evidence.call, evidence.result]
  return { rule: finding.rule_id, title: finding.observation, action: finding.action,
    note: finding.alternative, lines: lines.slice(0, 8).join('、'),
    count: evidence.attempts?.length ?? evidence.pairs?.length ?? 1, bytes: evidence.bytes ?? null }
}

export function projectSession(doctor, demo, pending = false) {
  const report = doctor.snapshot(Infinity,pending)
  const graph = doctor.workflow(report)
  const flowDraft = graph.workflow ? { count: graph.observations.length, missing: graph.missing.length,
    text: JSON.stringify(graph.workflow, null, 2), turns: graph.observations, serial: graph.serial } : { reason: renderDraft(graph,'zh') }
  const { tasks, tokens, context, coverage, measurement } = report
  const total = tokens?.total_tokens ?? null
  const completed = tasks.completed
  const findings = report.findings.slice(0, 20).map(cue)
  const strategies = Object.fromEntries(modes.map(mode => [mode, adviceFor(report, mode)]))
  const window = context.window
  const last = context.last?.input ?? null
  const validInput = total !== null || report.provisional_total !== null
  const ratio = window && last !== null && last <= window && validInput ? last / window : null
  const contextAdvice = ratio === null ? null : {
    window, last, ratio, markers: context.compaction_markers.length,
    level: ratio >= thresholds.review ? 'high' : ratio >= thresholds.notice ? 'medium' : 'low'
  }
  return {
    kind: 'session', demo, status: measurement.status, total, provisional: report.provisional_total, flowDraft,
    sources: report.observed_sources, round: report.round, peakRound: report.peak_round, divergence: report.divergence,
    cached: tokens?.cached_input_tokens ?? null, fresh: report.uncached_input,
    output: tokens?.output_tokens ?? null, input: tokens?.input_tokens ?? null, cacheFraction: report.cache_fraction,
    calls: coverage.calls, paired: coverage.paired, lines: report.lines, shellCalls: coverage.shell_calls,
    repeats: coverage.confirmed_pairs, repeatedBytes: coverage.same_output_bytes,
    first: context.first?.input ?? null, last, peak: context.peak?.input ?? null, points: context.known_inputs,
    context: { first: context.first, last: context.last, peak: context.peak, compactions: context.compaction_markers.length },
    contextAdvice, tasks,
    efficiency: { completed, tokensPerTask: completed > 0 && !tasks.uncertain && !tasks.open && total !== null
      ? Math.round(total / completed) : null },
    findings, found: report.findings.length, hasLargeOutput: report.findings.some(item => item.rule_id === 'large-output'),
    suggestions: findings.slice(0, 5), advisor: strategies.balanced, strategies,
    collaboration: { used: tasks.collaborationHits > 0, hits: tasks.collaborationHits }
  }
}

function handoffText(value) {
  if (typeof value !== 'string') return ''
  const text = value.trim().replace(/-----BEGIN[^\n]*PRIVATE KEY-----[\s\S]*?(?:-----END[^\n]*PRIVATE KEY-----|$)/gi, '〔密钥已隐藏〕')
  return text.length > 2400 ? text.slice(0, 1200) + '\n…〔中段省略，请核对〕…\n' + text.slice(-1200) : text
}

function updateDraft(draft, line) {
  let event
  try { event = JSON.parse(line) } catch { return }
  const message = event?.payload
  if (event?.type !== 'event_msg' || !message) return
  if (message.type === 'task_started') {
    draft.request = draft.reply = ''
    draft.closed = false
  } else if (message.type === 'user_message') {
    draft.request = handoffText(message.message)
    draft.reply = ''
    draft.closed = false
  } else if (message.type === 'agent_message' && message.phase === 'final_answer') {
    draft.reply = handoffText(message.message)
  } else if (message.type === 'task_complete') {
    draft.reply = handoffText(message.last_agent_message) || draft.reply
    draft.closed = true
  } else if (message.type === 'turn_aborted') {
    draft.reply = ''
    draft.closed = false
  }
}

export async function inspectSession(lines, demo = false, { thread = null, scope, handoff = false } = {}) {
  let doctor
  const draft = { request: '', reply: '', closed: false }
  for await (const line of lines) {
    doctor ??= doctorFor(line, thread, scope)
    doctor.push(line)
    if (handoff) updateDraft(draft, line)
  }
  requireValue(doctor, 'Empty session')
  const result = projectSession(doctor, demo)
  if (handoff) result.draft = { request: draft.request, reply: draft.closed ? draft.reply : '' }
  if (doctor.matchKey) result.matchKey = doctor.matchKey
  return result
}

export async function checkpoint(handle, offset) {
  const length = Math.min(offset, 1024)
  const bytes = Buffer.alloc(length)
  if (length && (await handle.read(bytes, 0, length, offset - length)).bytesRead !== length)
    throw Error('Session changed while reading')
  return createHash('sha256').update(bytes).digest('hex')
}

export async function append(handle, state, end, thread, observe = null, scope) {
  const decoder = new StringDecoder('utf8')
  const chunk = Buffer.alloc(64 * 1024)
  let partial = ''
  let position = state.offset
  while (position < end) {
    const { bytesRead } = await handle.read(chunk, 0, Math.min(chunk.length, end - position), position)
    if (!bytesRead) throw Error('Short session')
    const bytes = chunk.subarray(0, bytesRead)
    const last = bytes.lastIndexOf(10)
    const rows = (partial + decoder.write(bytes)).split('\n')
    partial = rows.pop()
    for (const row of rows) {
      const line = row.endsWith('\r') ? row.slice(0, -1) : row
      if (observe) observe(line)
      state.doctor ??= doctorFor(line, thread, scope)
      state.doctor.push(line)
    }
    if (last >= 0) state.offset = position + last + 1
    position += bytesRead
  }
  state.guard = await checkpoint(handle, state.offset)
}

export function createLiveMonitor({ env = process.env, root = null } = {}) {
  let state = null
  function unavailable(reason) {
    state = null
    return { kind: 'live', available: false, reason }
  }
  async function poll() {
    try {
      const thread = currentThread(env)
      let found = thread && state?.thread === thread ? await fileInfo(state.file, 'current') : null
      found ??= await discoverSession({ env, root })
      if (!found) return unavailable(thread ? 'thread-missing' : 'no-session')
      if (found.size > maxLiveBytes) return unavailable('too-large')
      if (!found.size) return unavailable('waiting')
      const same = state && found.file === state.file && found.identity === state.identity && thread === state.thread
      if (same && found.size === state.size && found.mtimeMs === state.mtimeMs)
        return { kind: 'live', available: true, unchanged: true }
      const handle = await open(found.file, 'r')
      try {
        const info = await handle.stat()
        if (!info.isFile() || [info.dev, info.ino, info.birthtimeMs].join(':') !== found.identity || info.size < found.size)
          return unavailable('waiting')
        const resume = same && found.size > state.size && state.guard === await checkpoint(handle, state.offset)
        if (!resume) state = { offset: 0, thread }
        const from = state.offset
        await append(handle, state, found.size, thread)
        Object.assign(state, found)
        if (!state.doctor) return unavailable('waiting')
        const pending = state.offset < found.size
        return { ...projectSession(state.doctor, false, pending), kind: 'live', schema: 'forkgauge.live/1', available: true,
          ...(state.doctor.matchKey ? { matchKey: state.doctor.matchKey } : {}),
          detected: found.detected, label: found.label, size: found.size, mtimeMs: Math.trunc(found.mtimeMs),
          pending, newSession: !resume, parsedBytes: found.size - from, capturedAt: new Date().toISOString() }
      } finally { await handle.close() }
    } catch { return unavailable('unreadable') }
  }
  return { poll }
}

export async function liveSnapshot(options) {
  return createLiveMonitor(options).poll()
}
