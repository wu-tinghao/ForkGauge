import { createReadStream } from 'node:fs'
import { createInterface } from 'node:readline'
import nativePath, { win32 } from 'node:path'
import { pathToFileURL } from 'node:url'

const fields = ['input_tokens', 'cached_input_tokens', 'output_tokens',
  'reasoning_output_tokens', 'total_tokens']
const valid = value => Number.isSafeInteger(value) && value >= 0
const number = value => valid(value) ? value : null
function sameDirectory(dir, { paths, cwd }) {
  if (typeof dir !== 'string' || !paths.isAbsolute(dir)) return false
  if (paths === win32) {
    dir = dir.replace(/^\\\\\?\\UNC\\/i, '\\\\').replace(/^\\\\\?\\/, '')
    if (!/^(?:[a-z]:[\\/]|\\\\[^\\]+\\[^\\]+)/i.test(dir)) return false
  }
  return paths.relative(cwd, dir) === ''
}

function counters(raw) {
  const result = Object.fromEntries(fields.map(key => [key, number(raw?.[key])]))
  const { input_tokens: input, output_tokens: output } = result
  if (result.total_tokens === null && input !== null && output !== null)
    result.total_tokens = number(input + output)
  if (input === null) result.cached_input_tokens = null
  return result.total_tokens === null ? null : result
}

function invalid(raw, parsed) {
  if (raw == null) return false
  if (!parsed || fields.some(key => raw[key] != null && !valid(raw[key]))) return true
  const { input_tokens: input, output_tokens: output, total_tokens: total } = parsed
  return (input != null && output != null && input + output !== total) ||
    input > total || output > total || parsed.cached_input_tokens > input
}

function disagree(left, right) {
  return left && right && fields.some(key => left[key] != null && right[key] != null && left[key] !== right[key])
}

function meter() {
  const ids = new Map()
  const anonymous = new Set()
  const points = []
  const snapshots = []
  const issues = []
  let total = null
  let duplicates = 0
  let events = 0
  let stopped = false
  function observe(rawSum, rawStep, id, line, timestamp) {
    events++
    if (stopped) return
    let sum = counters(rawSum)
    let step = counters(rawStep)
    if (invalid(rawSum, sum)) { issues.push([line, 'invalid_snapshot']); sum = null }
    if (invalid(rawStep, step)) { issues.push([line, 'invalid_delta']); step = null }
    if (!sum && !step) return issues.push([line, 'missing_usage'])
    if (id && ids.has(id)) {
      const prior = ids.get(id)
      if (disagree(prior.sum, sum) || disagree(prior.step, step) ||
          (!prior.sum && !step) || (!prior.step && !sum))
        issues.push([line, 'conflicting_response'])
      duplicates++
      return
    }
    if (id) ids.set(id, { sum, step })
    if (sum && total && sum.total_tokens === total.total_tokens) {
      duplicates++
      if (disagree(sum, total)) issues.push([line, 'conflicting_snapshot'])
      else if (id && step?.total_tokens) issues.push([line, 'stalled_snapshot'])
      return
    }
    if (sum && total && sum.total_tokens < total.total_tokens) {
      stopped = true
      return issues.push([line, 'rollback_or_replay'])
    }
    const delta = sum ? sum.total_tokens - (total?.total_tokens ?? 0) : step.total_tokens
    if (!sum && !id) {
      issues.push([line, 'unverified_delta_identity'])
      if (typeof timestamp === 'string' && timestamp) {
        const signature = JSON.stringify([timestamp, step])
        if (anonymous.has(signature)) { duplicates++; return }
        anonymous.add(signature)
      }
    }
    if (sum && step && fields.some(key => sum[key] != null && step[key] != null &&
        (!total || total[key] != null) && sum[key] - (total?.[key] ?? 0) !== step[key]))
      issues.push([line, 'gap_or_inherited_total'])
    if (sum && total && fields.some(key => sum[key] != null && total[key] != null && sum[key] < total[key])) {
      stopped = true
      issues.push([line, 'component_decreased'])
      return
    }
    if (!sum && total && !valid(total.total_tokens + delta)) {
      stopped = true
      return issues.push([line, 'counter_overflow'])
    }
    const input = step?.input_tokens ?? (sum?.input_tokens != null && total?.input_tokens != null
      ? number(sum.input_tokens - total.input_tokens) : null)
    total = sum ?? Object.fromEntries(fields.map(key => {
      const before = total ? total[key] : 0
      return [key, before == null || step[key] == null ? null : number(before + step[key])]
    }))
    points.push({ line, input, cumulative: total.total_tokens })
    snapshots.push(total)
  }
  return { observe, snapshot: () => ({ events, duplicates, total, points, snapshots, issues }) }
}

function reconcile(record, count, inherited, damaged, scope) {
  const issues = [...record.issues, ...count.issues].map(([, code]) => code)
  const dual = Boolean(record.total && count.total)
  let selected = (record.total || (!count.total && record.events)) ? record : count
  let status = dual ? 'verified' : selected.total ? 'single_source' : 'unknown'
  if (dual) {
    const shorter = record.points.length <= count.points.length ? record : count
    const longer = shorter === record ? count : record
    const aligned = shorter.points.every((point, index) => point.cumulative === longer.points[index].cumulative)
    const conflict = shorter.snapshots.some((snapshot, index) => {
      const other = longer.snapshots[index]
      return snapshot.total_tokens === other.total_tokens && disagree(snapshot, other)
    })
    if (record.total.total_tokens === count.total.total_tokens) {
      if (conflict || disagree(record.total, count.total)) status = 'conflict'
      else if (!aligned || shorter.points.length !== longer.points.length) status = 'incomplete'
      else if (fields.every(key => record.total[key] == null || count.total[key] != null) &&
          fields.some(key => record.total[key] == null && count.total[key] != null)) selected = count
    } else if (aligned && !conflict) {
      selected = longer
      status = 'incomplete'
    } else {
      status = 'conflict'
    }
  }
  if (status !== 'unknown' && (damaged || issues.length) && status !== 'conflict') status = 'incomplete'
  if (issues.some(code => code.startsWith('conflicting_'))) status = 'conflict'
  if (issues.includes('rollback_or_replay') || issues.includes('component_decreased')) status = 'discontinuous'
  if (inherited) status = 'inherited'
  const attributable = status === 'verified' || status === 'single_source'
  const tokens = attributable ? selected.total : null
  const ambiguous = ['conflict', 'inherited', 'discontinuous'].includes(status)
  const source = ambiguous || !selected.total ? null : selected === record ? 'token_usage_record' : 'token_count'
  const measurement = {
    status, scope, observed_total: source ? selected.total.total_tokens : null,
    partial_fields: !tokens || fields.some(key => tokens[key] == null)
  }
  return { selected, source, tokens, measurement }
}

function reads(environment) {
  const { paths, cwd } = environment
  const files = new Map()
  const seen = new Map()
  const calls = new Set()
  const repeats = []
  let recognized = 0
  let epoch = 0
  function observe(payload, line) {
    if (payload.call_id && calls.has(payload.call_id)) return
    if (payload.call_id) calls.add(payload.call_id)
    if (payload.type !== 'function_call' || !['exec_command', 'shell_command'].includes(payload.name)) {
      epoch++
      return
    }
    let args
    try { args = JSON.parse(payload.arguments) } catch { epoch++; return }
    const command = args?.cmd ?? args?.command
    if (typeof command !== 'string' || (args.workdir != null && !sameDirectory(args.workdir, environment))) {
      epoch++
      return
    }
    if (/[\r\n`]/.test(command) || /'[^']*;[^']*'|"[^"]*;[^"]*"/.test(command)) {
      epoch++
      return
    }
    for (const part of command.split(';')) {
      if (/^\s*(cd|sl|Set-Location|Push-Location|Pop-Location)\b/i.test(part)) { epoch++; break }
      parseRead(part.trim(), line, payload.call_id, !command.includes(';'))
    }
  }
  function parseRead(command, line, callId, standalone) {
    const match = command.match(/^(Get-Content|cat|head|tail|sed)\s+((?:-(?:TotalCount|First|Tail|Last|Encoding)\s+[\w-]+\s+)*)(?:-(?:LiteralPath|Path)\s+)?(?:-n\s+('?[\d,]+p?'?)\s+)?(?:'([^']+)'|"([^"]+)"|([^\s]+))((?:\s+-(?:TotalCount|First|Tail|Last|Encoding)\s+[\w-]+)*)$/i)
    if (!match) { epoch++; return }
    const [, tool, prefix, slice, single, double, plain, options] = match
    const name = single ?? double ?? plain
    if (/[$`;&|<>*?[\]\r\n]/.test(name) || name.startsWith('-') || name.startsWith('~')) {
      epoch++
      return
    }
    if (paths !== win32 && plain && name.includes('\\')) { epoch++; return }
    if (paths === win32 && /^[a-z]:[^\\/]/i.test(name)) { epoch++; return }
    const path = paths.relative(cwd, paths.resolve(cwd, name))
    if (!path || path === '..' || path.startsWith(`..${paths.sep}`) || paths.isAbsolute(path)) { epoch++; return }
    const key = paths === win32 ? path.toLowerCase() : path
    if (!files.has(key)) files.set(key, files.size + 1)
    const file = files.get(key)
    const flags = `${prefix} ${options}`.toLowerCase().trim().replace(/\s+/g, ' ')
    const range = `${file}:${tool.toLowerCase()}:${slice ?? ''}:${flags}`
    const prior = seen.get(range)
    environment.inspector?.read({ line, file, epoch, range, callId, standalone })
    if (prior) repeats.push({ file, from: prior.line, line, intervening_change_possible: prior.epoch !== epoch })
    seen.set(range, { line, epoch })
    recognized++
  }
  return { observe, snapshot: () => ({ recognized, repeats }) }
}

function quota(limits, line) {
  const percent = value => Number.isFinite(value) && value >= 0 && value <= 100 ? value : null
  const primary = percent(limits?.primary?.used_percent)
  const secondary = percent(limits?.secondary?.used_percent)
  const balance = limits?.credits?.balance
  const credits = limits?.credits?.has_credits !== false && !limits?.credits?.unlimited &&
    (typeof balance === 'number' || (typeof balance === 'string' && /^\d+(\.\d+)?$/.test(balance)))
    && Number.isFinite(Number(balance)) ? Number(balance) : null
  return primary == null && secondary == null && credits == null ? null : { line, primary, secondary, credits }
}

function difference(source, index, first = index) {
  const point = source.snapshots[index]
  const before = source.snapshots[first - 1]
  return Object.fromEntries(fields.map(key => [key, point[key] == null || (before && before[key] == null)
    ? null : point[key] - (before?.[key] ?? 0)]))
}

function matchingRound(record, count, start) {
  const length = record.points.length - start.records
  if (!length || length !== count.points.length - start.counts ||
      record.issues.length !== start.recordIssues || count.issues.length !== start.countIssues) return null
  for (let index = 0; index < length; index++) {
    const left = difference(record, start.records + index)
    const right = difference(count, start.counts + index)
    if (disagree(left, right) || invalid(left, left) || invalid(right, right)) return null
  }
  const prior = record.snapshots[start.records - 1]?.total_tokens ?? 0
  const last = record.points.at(-1).input
  return { from: start.line, requests: length, tokens: record.total.total_tokens - prior,
    input: last !== null && last === count.points.at(-1).input ? last : null }
}

function taskProgress() {
  const active = new Set()
  const ended = new Map()
  let started = 0, completed = 0, aborted = 0, collaborationHits = 0
  let duration = 0, timed = 0, uncertain = false
  function observe(event) {
    const payload = event?.payload
    if (!payload) return
    if (event.type === 'response_item' && ['function_call', 'custom_tool_call'].includes(payload.type) &&
        ['spawn_agent', 'multi_agent_v1__spawn_agent', 'multi_agent_v1.spawn_agent'].includes(payload.name)) collaborationHits++
    if (event.type !== 'event_msg') return
    if (payload.type === 'collab_agent_spawn_end') collaborationHits++
    if (!['task_started', 'task_complete', 'turn_aborted'].includes(payload.type)) return
    const id = typeof payload.turn_id === 'string' && payload.turn_id ? payload.turn_id : null
    if (id && ended.has(id)) {
      if (ended.get(id) !== payload.type) uncertain = true
      return
    }
    if (payload.type === 'task_started') {
      if (!active.has(id)) { active.add(id); started++ }
      else if (!id) uncertain = true
      return
    }
    let current = id
    if (!active.has(id) && active.size === 1 && (!id || active.has(null))) {
      current = active.values().next().value
    }
    if (!active.delete(current)) { uncertain = true; return }
    if (id || current) ended.set(id ?? current, payload.type)
    if (payload.type === 'turn_aborted') { aborted++; return }
    completed++
    if (valid(payload.duration_ms) && valid(duration + payload.duration_ms)) {
      duration += payload.duration_ms
      timed++
    }
  }
  const snapshot = () => ({ started, completed, aborted, open: active.size, uncertain, collaborationHits,
    meanDurationMs: !uncertain && completed > 0 && timed === completed ? Math.round(duration / completed) : null })
  return { observe, snapshot }
}

export function createAnalysis(environment = { paths: nativePath, cwd: process.cwd() }) {
  const records = meter()
  const counts = meter()
  const reading = reads(environment)
  const compactions = []
  const malformed = []
  let line = 0
  let window = null
  let limits = null
  let sessionId = null
  let inherited = false
  const progress = taskProgress()
  let start = null
  let peakRound = null, checkedRounds = 0
  function checkedRound(record, count, tasks) {
    if (!start || start.ambiguous || inherited || tasks.uncertain ||
      malformed.length !== start.malformed || compactions.length !== start.compactions) return null
    return matchingRound(record, count, start)
  }
  function push(text) {
    line++
    let event
    try { event = JSON.parse(text.replace(/^\uFEFF/, '')) } catch { event = null }
    if (typeof event?.type !== 'string' || !event.type) malformed.push(line)
    const payload = event?.payload
    if (line === 1 && (event?.type !== 'session_meta' || !sameDirectory(payload?.cwd, environment)))
      throw Error('session_meta missing or project mismatch')
    if (line > 1 && event?.type === 'session_meta') throw Error('multiple sessions')
    environment.inspector?.observe(event, line)
    progress.observe(event)
    if (event?.type === 'event_msg' && payload?.type === 'task_started') {
      const record = records.snapshot(), count = counts.snapshot()
      const state = progress.snapshot()
      if (!start || start.started !== state.started) {
        start = { line, started: state.started, turn: payload.turn_id, records: record.points.length,
          counts: count.points.length, recordIssues: record.issues.length, countIssues: count.issues.length,
          malformed: malformed.length, compactions: compactions.length, ambiguous: state.open !== 1 }
      }
    }
    if (event?.type === 'event_msg' && payload?.type === 'task_complete' && start && !start.closed) {
      const tasks = progress.snapshot()
      if (!tasks.open) {
        start.closed = true
        const round = checkedRound(records.snapshot(), counts.snapshot(), tasks)
        if (round) {
          checkedRounds++
          if (environment.onRound) {
            const left = difference(records.snapshot(), start.records + round.requests - 1, start.records)
            const right = difference(counts.snapshot(), start.counts + round.requests - 1, start.counts)
            const agreed = key => left[key] === right[key] ? left[key] : null
            environment.onRound({ from: start.line, to: line, turn: start.started, requests: round.requests,
              total: round.tokens, duration_ms: number(payload.duration_ms), input: agreed('input_tokens'),
              output: agreed('output_tokens'), cached: agreed('cached_input_tokens') })
          }
          if (!peakRound || round.tokens > peakRound.tokens) {
            peakRound = { ...round, to: line, turn: start.started, durationMs: number(payload.duration_ms) }
          }
        }
      }
    }
    if (event?.type === 'event_msg' && payload?.type === 'turn_aborted' && start) start.ambiguous = true
    if (line === 1) {
      sessionId = payload.id ?? payload.session_id ?? payload.thread_id
      inherited = Boolean(payload.forked_from_id || payload.forked_from || payload.parent_thread_id ||
        payload.source?.subagent?.thread_spawn?.parent_thread_id)
    } else if (event?.type === 'token_usage_record') {
      if (start?.turn && payload?.turn_id && payload.turn_id !== start.turn) start.ambiguous = true
      if (payload?.thread_id) {
        sessionId ??= payload.thread_id
        if (payload.thread_id !== sessionId) inherited = true
      }
      records.observe(payload?.thread_token_usage, payload?.usage, payload?.response_id, line, event.timestamp)
    } else if (event?.type === 'event_msg' && payload?.type === 'token_count') {
      if (start?.turn && payload?.turn_id && payload.turn_id !== start.turn) start.ambiguous = true
      const info = payload.info
      const identity = payload.response_id ?? (info?.total_token_usage == null && valid(event.ordinal) ? `ordinal:${event.ordinal}` : null)
      counts.observe(info?.total_token_usage, info?.last_token_usage, identity, line, event.timestamp)
      window = number(info?.model_context_window) ?? window
      limits = quota(payload.rate_limits, line) ?? limits
    } else if (event?.type === 'response_item' && ['function_call', 'custom_tool_call'].includes(payload?.type)) {
      reading.observe(payload, line)
    } else if (event?.type === 'compacted' || (event?.type === 'event_msg' && payload?.type === 'context_compacted')) {
      compactions.push(line)
    }
    return line
  }
  function snapshot(through = Infinity, pending = false) {
    if (!line || (through !== Infinity && line < through)) throw Error('empty or short session')
    const tasks = progress.snapshot()
    const openTask = tasks.open > 0
    const record = records.snapshot()
    const count = counts.snapshot()
    const scope = through === Infinity ? 'observed' : 'prefix'
    const checked = reconcile(record, count, inherited, malformed.length > 0 || pending, scope)
    const { selected, source, measurement } = checked
    const provisional = openTask && measurement.status === 'verified' ? checked.tokens.total_tokens : null
    if (openTask && checked.tokens) {
      measurement.status = 'incomplete'
      measurement.partial_fields = true
    }
    const total = openTask ? null : checked.tokens
    const eligible = !pending && !tasks.uncertain && !inherited && measurement.status !== 'discontinuous'
    const round = eligible ? checkedRound(record, count, tasks) : null
    const anomaly = record.points.find((point, index) => count.points[index] &&
      (point.cumulative !== count.points[index].cumulative || disagree(record.snapshots[index], count.snapshots[index])))
    const nearby = anomaly && compactions.find(marker => Math.abs(marker - anomaly.line) <= 8)
    const input = total?.input_tokens
    const cached = total?.cached_input_tokens
    const points = source ? selected.points : []
    const trend = points.filter(point => point.input != null)
    const diagnostics = []
    const readingReport = reading.snapshot()
    if (!total || fields.some(key => total[key] == null)) diagnostics.push('用量字段不完整，未知值不按零处理')
    if (measurement.status === 'conflict') diagnostics.push('计量证据冲突，请分别核对两源快照及响应标识')
    if (measurement.status === 'incomplete') diagnostics.push('事件缺失、双源覆盖不同或记录不完整，观察值仅供核查')
    if (measurement.status === 'inherited') diagnostics.push('检测到分叉或其他线程记录，当前会话净用量未知')
    if (measurement.status === 'discontinuous') diagnostics.push('累计回退或重放，相关来源仅保留断点前的计量')
    if (measurement.status === 'single_source') diagnostics.push('只有一个可用来源，缺少独立对账')
    if (openTask) diagnostics.push('截止行仍有任务在进行，可能缺尾')
    if (trend.length > 1 && trend.at(-1).input > trend[0].input)
      diagnostics.push('末次输入高于首次；结合缓存及压缩标记核查，不能据此判定应换会话')
    if (readingReport.repeats.length) diagnostics.push('同范围读取尝试重复，先检查中间修改及复核需要')
    return {
      lines: line, malformed, source, measurement,
      sources: { records: record.events, counts: count.events, record_total: record.total?.total_tokens ?? null,
        count_total: count.total?.total_tokens ?? null,
        other_issues: selected === record ? count.issues : record.issues },
      tokens: total, duplicates: selected.duplicates, issues: selected.issues,
      uncached_input: cached == null ? null : input - cached,
      cache_fraction: input && cached != null ? cached / input : null,
      estimated_cost: null, quota_snapshot: limits,
      context: { window, compaction_markers: compactions, points },
      reads: readingReport, diagnostics, open_task: openTask, tasks,
      peak_round: eligible && peakRound ? { ...peakRound, checked: checkedRounds } : null,
      provisional_total: provisional, round, divergence: anomaly ? { line: anomaly.line, nearby_marker: nearby ?? null } : null
    }
  }
  return { push, snapshot }
}

export async function analyze(lines, through = Infinity, environment = { paths: nativePath, cwd: process.cwd() }) {
  const analysis = createAnalysis(environment)
  for await (const text of lines) if (analysis.push(text) === through) break
  return analysis.snapshot(through)

}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const [file, flag, end, ...rest] = process.argv.slice(2)
  const through = flag === undefined ? Infinity : Number(end)
  if (!file || !file.endsWith('.jsonl') || rest.length ||
      (flag !== undefined && (flag !== '--through' || !valid(through) || !through))) {
    console.error('node usage.mjs <rollout.jsonl> [--through N]')
    process.exitCode = 2
  } else {
    try {
      const lines = createInterface({ input: createReadStream(file, 'utf8'), crlfDelay: Infinity })
      console.log(JSON.stringify(await analyze(lines, through), null, 2))
    } catch (error) {
      console.error(error.code ?? 'Check project directory, session header and line limit')
      process.exitCode = 1
    }
  }
}
