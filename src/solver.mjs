import { compile } from './graph.mjs'
import { sum } from './validate.mjs'

// All comparisons use integer thousandths of a scenario unit. This is never a price or a bill.
const empty = () => ({ fresh: 0, eligible: 0, generated: 0, overhead: 0, time: 0, peak: 0 })
const fixed = m => m.fresh + m.generated + m.overhead
export const raw = m => fixed(m) + m.eligible
export const score = (m, weight) => 1000 * fixed(m) + weight * m.eligible

function add(left, right) {
  return { fresh: left.fresh + right.fresh, eligible: left.eligible + right.eligible,
    generated: left.generated + right.generated, overhead: left.overhead + right.overhead,
    time: left.time + right.time, peak: Math.max(left.peak, right.peak) }
}

function prefer(a, b, weight, timeFirst) {
  if (!a) return b
  if (!b) return a
  const delta = (timeFirst && a.time - b.time) || score(a, weight) - score(b, weight) || a.time - b.time || raw(a) - raw(b) ||
    a.segments.length - b.segments.length
  return delta <= 0 ? a : b
}

function segmentTable(graph, scripts) {
  const { flow, ordered, cuts } = graph
  const size = id => flow.resources[id].tokens
  const edges = ordered.map(() => [])
  const failures = {}
  for (let start = 0; start < ordered.length; start++) {
    for (const mode of start === 0 ? ['continue', 'compact', 'handoff'] : ['compact', 'handoff']) {
      const cut = cuts[start]
      const freshStart = mode !== 'continue'
      const packet = mode === 'compact' ? cut.live.map(r => r.id) : mode === 'handoff' ? cut.required : []
      const transferred = sum(packet.map(size))
      if (freshStart && transferred > flow.packet_limit) {
        if (start === 0) failures[mode] = 'packet_limit'
        continue
      }
      const visible = new Set(freshStart ? packet : flow.initial)
      let context = freshStart ? 0 : flow.history + sum(flow.initial.map(size))
      const meter = empty()
      if (freshStart) {
        meter.overhead = flow.fees[mode].tokens
        meter.time = flow.fees[mode].time
      }
      for (let j = start; j < ordered.length; j++) {
        const task = ordered[j]
        const work = scripts && task.local ? task.local : task
        const fetch = task.read.filter(id => !visible.has(id))
        // Decision availability was checked by compile() and the exact live set above.
        if (fetch.some(id => flow.resources[id].kind === 'decision')) throw Error('Incomplete transfer')
        const fresh = work.prompt + sum(fetch.map(size)) + (j === start ? transferred : 0)
        meter.eligible += context
        meter.fresh += fresh
        meter.generated += work.output
        meter.time += work.time
        context += fresh + work.output
        meter.peak = context
        if (context > flow.window) {
          if (start === 0) failures[mode] = 'window'
          break
        }
        for (const id of [...task.read, ...task.write]) visible.add(id)
        edges[start].push({ ...meter, start, end: j + 1, mode, packet })
      }
    }
  }
  return { edges, failures, scripts }
}

function parallel(graph) {
  const { flow, waves } = graph
  if (waves.every(w => w.length === 1)) return { reason: 'no_safe_wave' }
  const total = empty()
  const segments = []
  for (const [i, wave] of waves.entries()) {
    let longest = 0
    for (const task of wave) {
      const packet = task.read.filter(id => flow.resources[id].kind === 'decision')
      if (sum(packet.map(id => flow.resources[id].tokens)) > flow.packet_limit) return { reason: 'packet_limit' }
      const fresh = task.prompt + sum(task.read.map(id => flow.resources[id].tokens))
      if (fresh + task.output > flow.window) return { reason: 'window' }
      total.fresh += fresh
      total.generated += task.output
      total.peak = Math.max(total.peak, fresh + task.output)
      total.overhead += flow.fees.handoff.tokens
      longest = Math.max(longest, task.time + flow.fees.handoff.time)
      segments.push({ mode: 'parallel', wave: i + 1, task: task.id, packet })
    }
    total.time += longest
    if (wave.length > 1) {
      total.overhead += flow.fees.merge.tokens
      total.time += flow.fees.merge.time
    }
  }
  return { plan: { ...total, scripts: false, segments } }
}

function asSingle(table, mode) {
  const edge = table.edges[0].find(e => e.mode === mode && e.end === table.edges.length)
  if (!edge) return { reason: table.failures[mode] }
  return { plan: { ...add(empty(), edge), scripts: table.scripts, segments: [edge] } }
}

// Shortest path over every feasible contiguous segmentation of the fixed reference order.
// A reset reconstructs its own packet, so the cost of a segment is independent of prior segment choices.
function shortest(table, weight, timeFirst) {
  const best = new Array(table.edges.length + 1)
  best[0] = { ...empty(), scripts: table.scripts, segments: [] }
  for (const [start, outgoing] of table.edges.entries()) {
    const prefix = best[start]
    if (!prefix) continue
    for (const e of outgoing) {
      const prior = best[e.end]
      if (prior && (timeFirst ? prefix.time + e.time > prior.time
        : score(prefix, weight) + score(e, weight) > score(prior, weight))) continue
      const candidate = { ...add(prefix, e), scripts: table.scripts, segments: [...prefix.segments, e] }
      best[e.end] = prefer(prior, candidate, weight, timeFirst)
    }
  }
  return best.at(-1) ?? null
}

function signature(plan) {
  if (!plan) return 'none'
  return (plan.scripts ? 'local/' : '') + plan.segments.map(s =>
    s.mode === 'parallel' ? 'p' + s.wave + '.' + s.task : s.mode + '.' + s.start + '-' + s.end).join('/')
}

function describe(plan, graph) {
  const segments = plan.segments.map(s => {
    if (s.mode === 'parallel') return { mode: s.mode, wave: s.wave, tasks: [s.task], packet: s.packet }
    const tasks = graph.ordered.slice(s.start, s.end).map(t => t.id)
    return { mode: s.mode, tasks, packet: s.packet }
  })
  const label = segments[0].mode === 'parallel' ? 'parallel' : segments.length > 1 ? 'mixed'
    : plan.scripts && segments[0].mode === 'continue' ? 'local' : segments[0].mode
  return { strategy: label, scripts: plan.scripts, segments,
    fresh: plan.fresh, eligible: plan.eligible, generated: plan.generated, overhead: plan.overhead,
    projected_tokens: raw(plan), time: plan.time, peak: plan.peak }
}

// The score of every feasible schedule is affine. A deterministic winner at both ends
// wins between them too. Recurse only where the winner changes, on the finite 0..1000 grid.
function sweep(low, high, choose, graph, reference) {
  const cache = new Map(), intervals = []
  function at(weight) {
    if (!cache.has(weight)) cache.set(weight, choose(weight))
    return cache.get(weight)
  }
  function visit(from, to) {
    const first = at(from)
    const key = signature(first)
    if (key === signature(at(to))) {
      const previous = intervals.at(-1)
      if (previous?.key === key) previous.to = to
      else intervals.push({ from, to, key, plan: first })
    } else {
      const mid = Math.floor((from + to) / 2)
      visit(from, mid)
      visit(mid + 1, to)
    }
  }
  visit(low, high)
  return { evaluations: cache.size, intervals: intervals.map(({ from, to, plan }) => ({
    from, to, plan: plan ? describe(plan, graph) : null,
    score_units: plan ? [from, to].map(w => score(plan, w) / 1000) : null,
    extra_units_to_tie_continue: reference && plan
      ? [from, to].map(w => (score(reference, w) - score(plan, w)) / 1000) : null
  })) }
}

export function solve(flow) {
  const graph = compile(flow)
  const base = segmentTable(graph, false)
  const local = graph.ordered.some(t => t.local) ? segmentTable(graph, true) : null
  const concurrent = parallel(graph)
  const choices = [
    ...['continue', 'compact', 'handoff'].map(name => [name, asSingle(base, name)]),
    ['parallel', concurrent], ['local', local ? asSingle(local, 'continue') : { reason: 'no_local_tasks' }]
  ]
  const [low, high] = flow.cache_weight ?? [0, 1000]
  const timeFirst = flow.objective === 'time'
  const reference = choices[0][1].plan
  const alternatives = choices.map(([strategy, { plan, reason }]) => plan
    ? { strategy, feasible: true, plan: describe(plan, graph), score_units: [low, high].map(w => score(plan, w) / 1000) }
    : { strategy, feasible: false, reason })
  const choose = w => {
    let serial = shortest(base, w, timeFirst)
    if (local) serial = prefer(serial, shortest(local, w, timeFirst), w, timeFirst)
    return prefer(serial, concurrent.plan ?? null, w, timeFirst)
  }
  const { intervals, evaluations } = sweep(low, high, choose, graph, reference)
  const status = !intervals[0].plan ? 'infeasible' : flow.cache_weight === null ? 'unknown_weight'
    : intervals.length === 1 ? 'stable' : 'conditional'
  return { schema: 'forkgauge.plan/1', provenance: 'scenario', status, weight_range: [low, high],
    inputs: { objective: flow.objective ?? 'usage', slots: flow.slots, history: flow.history, window: flow.window,
      packet_limit: flow.packet_limit, fees: flow.fees },
    order: graph.ordered.map(t => t.id), waves: graph.waves.map(w => w.map(t => t.id)),
    edges: graph.edges, boundaries: graph.cuts, alternatives, intervals, evaluations,
    recommendation: status === 'stable' ? intervals[0].plan : null,
    estimated_cost: null, subscription_debit: null }
}
