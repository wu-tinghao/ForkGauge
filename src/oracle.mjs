// Separate, exhaustive reference for small synthetic workflows. No shortest-path or interval logic.
import { compile } from './graph.mjs'
import { requireValue } from './input.mjs'

export function enumerate(flow) {
  const { ordered, waves } = compile(flow)
  requireValue(ordered.length <= 7, 'Exhaustive oracle is limited to seven tasks.')
  const candidates = []
  const cost = ids => [...ids].reduce((s, id) => s + flow.resources[id].tokens, 0)
  const portable = id => flow.resources[id].kind === 'decision'
  function simulate(actions, scripts) {
    let prefix = flow.history + cost(flow.initial)
    let visible = new Set(flow.initial)
    const seen = new Set(flow.initial)
    let fresh = 0, reused = 0, elapsed = 0
    for (const [i, mode] of actions.entries()) {
      const task = ordered[i]
      const work = scripts && task.local ? task.local : task
      let imported = 0
      if (mode !== 'keep') {
        const needed = [...seen].filter(id => {
          const access = ordered.slice(i).find(t => t.read.includes(id) || t.write.includes(id))
          return access?.read.includes(id) && (mode === 'compact' || portable(id))
        })
        imported = cost(needed)
        if (imported > flow.packet_limit) return
        prefix = 0
        fresh += flow.fees[mode].tokens
        elapsed += flow.fees[mode].time
        visible = new Set(needed)
      }
      const load = task.read.filter(id => !visible.has(id))
      if (load.some(portable)) return
      const add = imported + cost(load) + work.prompt + work.output
      reused += prefix
      fresh += add
      prefix += add
      if (prefix > flow.window) return
      elapsed += work.time
      for (const id of task.read.concat(task.write)) { visible.add(id); seen.add(id) }
    }
    candidates.push({ fresh, reused, elapsed })
  }
  for (let code = 0; code < 3 ** ordered.length; code++) {
    const actions = ordered.map((_, i) => ['keep', 'compact', 'handoff'][Math.floor(code / (3 ** i)) % 3])
    simulate(actions, false)
    if (ordered.some(t => t.local)) simulate(actions, true)
  }
  if (waves.some(w => w.length > 1)) {
    let elapsed = 0, fresh = 0, feasible = true
    for (const wave of waves) {
      elapsed += Math.max(...wave.map(t => t.time)) + flow.fees.handoff.time
      if (wave.length > 1) {
        elapsed += flow.fees.merge.time
        fresh += flow.fees.merge.tokens
      }
      for (const t of wave) {
        const bill = t.prompt + t.output + cost(t.read)
        if (bill > flow.window || cost(t.read.filter(portable)) > flow.packet_limit) feasible = false
        fresh += bill + flow.fees.handoff.tokens
      }
    }
    if (feasible) candidates.push({ fresh, reused: 0, elapsed })
  }
  return candidates
}

export function checkOptimum(flow, report) {
  const options = enumerate(flow)
  const [from, to] = flow.cache_weight ?? [0, 1000]
  const timeFirst = flow.objective === 'time'
  let mismatches = 0
  for (let w = from; w <= to; w++) {
    const matches = report.intervals.filter(r => r.from <= w && w <= r.to)
    if (matches.length !== 1) { mismatches++; continue }
    const plan = matches[0].plan
    if (!plan || !options.length) {
      if (plan || options.length) mismatches++
      continue
    }
    const score = 1000 * (plan.projected_tokens - plan.eligible) + w * plan.eligible
    let equal = false, beaten = false
    for (const candidate of options) {
      const delta = (timeFirst && candidate.elapsed - plan.time) ||
        candidate.fresh * 1000 + w * candidate.reused - score || candidate.elapsed - plan.time ||
        candidate.fresh + candidate.reused - plan.projected_tokens
      if (delta === 0) equal = true
      if (delta < 0) beaten = true
    }
    if (!equal || beaten) mismatches++
  }
  return { feasible_variants: options.length, weights_checked: to - from + 1, mismatches }
}
