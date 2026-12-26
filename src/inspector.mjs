import { createHash } from 'node:crypto'

// Equality checks live for one invocation only. Neither hashes nor raw content go in the report.
const digest = value => createHash('sha256').update(value).digest('hex')
const isId = value => typeof value === 'string' && value.length > 0
const shells = new Set(['exec_command', 'shell_command'])
const outputThreshold = 8192

function parseResult(raw, line) {
  let envelope = raw
  if (typeof raw === 'string' && raw.trimStart().startsWith('{')) {
    try { envelope = JSON.parse(raw) } catch { return null }
  }
  let body, exit, truncated = false
  if (typeof envelope === 'object' && envelope !== null) {
    body = envelope.output
    exit = envelope.exit_code ?? envelope.metadata?.exit_code
    truncated = Boolean(envelope.truncated || envelope.metadata?.truncated || envelope.session_id)
  } else if (typeof raw === 'string') {
    // Parse the wrapper before the body. A line in stdout can never override exit status.
    const prefix = raw.slice(0, 1024).match(/^(?:Chunk ID: [^\n]*\n)?(?:Wall time: [^\n]*\n)?Process exited with code (-?\d+)\r?\n(?:Original token count: \d+\r?\n)?Output:\r?\n/)
    if (!prefix) return null
    body = raw.slice(prefix[0].length)
    exit = Number(prefix[1])
  }
  if (typeof body !== 'string' || !Number.isSafeInteger(exit)) return null
  truncated ||= /\btokens? truncated\b|output truncated|\[truncated\]/i.test(body)
  return { line, exit, bytes: Buffer.byteLength(body), hash: digest(body), truncated }
}

function signature(call) {
  try {
    const args = JSON.parse(call.arguments)
    const command = args?.cmd ?? args?.command
    if (typeof command === 'string' && command.length > 0)
      return digest(call.name + '\n' + JSON.stringify(args))
  } catch { /* Unknown shell arguments are a barrier, never a match. */ }
  return null
}

export function createInspector() {
  const calls = new Map()
  const history = []
  const reads = []
  let boundary = 0
  let unmatched = 0
  let ambiguous = 0
  let unsupported = 0
  let totalCalls = 0
  let shellCalls = 0

  function observe(event, line) {
    const p = event?.payload
    if (!event || event.type === 'compacted' ||
        (event.type === 'event_msg' && ['task_started', 'turn_aborted', 'task_complete', 'context_compacted'].includes(p?.type))) {
      boundary++
      return
    }
    if (event.type !== 'response_item' || !p) return
    const id = p.call_id
    if (p.type === 'function_call' || p.type === 'custom_tool_call') {
      if (isId(id) && calls.has(id)) {
        const prior = calls.get(id)
        if (digest(JSON.stringify(p)) !== prior.identity) {
          prior.invalid = true
          ambiguous++
          boundary++
        }
        return
      }
      const shell = p.type === 'function_call' && shells.has(p.name)
      const call = { line, shell, boundary, key: shell ? signature(p) : null, identity: digest(JSON.stringify(p)) }
      history.push(call)
      if (isId(id)) calls.set(id, call)
      totalCalls++
      if (shell) shellCalls++
    } else if (p.type === 'function_call_output') {
      const call = calls.get(id)
      if (!call) { unmatched++; return }
      if (!call.shell) return
      const result = parseResult(p.output, line)
      if (!result) { unsupported++; call.invalid = true; return }
      if (call.result) {
        const old = call.result
        if (result.hash !== old.hash || result.exit !== old.exit || result.truncated !== old.truncated) {
          call.invalid = true
          ambiguous++
        }
      } else call.result = result
    }
  }

  function read({ callId, ...entry }) {
    reads.push({ ...entry, boundary, call: entry.standalone ? calls.get(callId) : null })
  }

  function finish() {
    const resultOf = call => call?.invalid ? null : call?.result
    const previous = new Map()
    const groups = new Map()
    const outputs = []
    const failures = []
    let confirmed = 0, bytes = 0, rechecks = 0, unconfirmed = 0, changed = 0
    for (const entry of reads) {
      const prior = previous.get(entry.range)
      previous.set(entry.range, entry)
      if (!prior) continue
      const before = resultOf(prior.call)
      const after = resultOf(entry.call)
      if (prior.epoch !== entry.epoch || prior.boundary !== entry.boundary) { rechecks++; continue }
      if (!before || !after || before.truncated || after.truncated || before.exit || after.exit ||
          before.line >= entry.line || !before.bytes) {
        unconfirmed++
        continue
      }
      if (before.hash !== after.hash) { changed++; continue }
      const key = entry.range + '/' + entry.epoch + '/' + entry.boundary + '/' + before.hash
      let group = groups.get(key)
      if (!group) {
        group = { file: entry.file, pairs: [], bytes: 0 }
        groups.set(key, group)
      }
      group.pairs.push([prior.line, before.line, entry.line, after.line])
      group.bytes += after.bytes
      confirmed++
      bytes += after.bytes
    }
    let chain = []
    function flush() {
      if (chain.length >= 3) {
        failures.push({ attempts: chain.map(c => [c.line, c.result.line]), exit: chain[0].result.exit })
      }
      chain = []
    }
    let paired = 0, truncated = 0, outputBytes = 0
    for (const call of history) {
      const result = resultOf(call)
      if (result) {
        paired++
        outputBytes += result.bytes
        if (result.truncated) truncated++
        if (result.bytes >= outputThreshold)
          outputs.push({ call: call.line, result: result.line, bytes: result.bytes, truncated: result.truncated })
      }
      const last = chain.at(-1)
      if (!call.key || !result?.exit || !result.bytes || result.truncated) { flush(); continue }
      if (last && (last.boundary !== call.boundary || last.key !== call.key ||
          last.result.line >= call.line || last.result.hash !== result.hash || last.result.exit !== result.exit)) flush()
      chain.push(call)
    }
    flush()
    return {
      repeats: [...groups.values()], failures, outputs,
      coverage: { calls: totalCalls, shell_calls: shellCalls, paired, unmatched, ambiguous,
        unsupported, truncated, reported_output_bytes: outputBytes, output_threshold_bytes: outputThreshold,
        reads: reads.length, confirmed_pairs: confirmed, same_output_bytes: bytes,
        possible_rechecks: rechecks, unconfirmed_pairs: unconfirmed, changed_results: changed }
    }
  }

  return { observe, read, finish }
}
