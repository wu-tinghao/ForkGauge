import { requireValue } from './input.mjs'
import { exactKeys, label, labels, list, natural, positive, record, sum } from './validate.mjs'

const units = v => natural(v) && v <= 1_000_000
const work = v => units(v.prompt) && units(v.output) && units(v.time) && v.time > 0
const fee = v => exactKeys(v, ['tokens', 'time']) && units(v.tokens) && units(v.time)
const intersects = (left, right) => left.filter(v => right.includes(v))
const keys = ['schema', 'resources', 'initial', 'history', 'window', 'packet_limit', 'cache_weight',
  'slots', 'fees', 'tasks']

export function compile(flow) {
  requireValue((exactKeys(flow, keys) || (exactKeys(flow, [...keys, 'objective']) &&
    ['usage', 'time'].includes(flow.objective))) && flow.schema === 'forkgauge.flow/1', 'Expected forkgauge.flow/1.')
  const { tasks, resources, fees, initial, cache_weight: weight } = flow
  requireValue(record(resources) && labels(Object.keys(resources), 128) &&
    Object.values(resources).every(r => exactKeys(r, ['kind', 'tokens']) &&
      ['decision', 'file'].includes(r.kind) && units(r.tokens) && r.tokens > 0), 'Invalid resources.')
  const resourceList = values => labels(values, 128) && values.every(key => Object.hasOwn(resources, key))
  requireValue(resourceList(initial) && units(flow.history) && positive(flow.window) && flow.window <= 100_000_000 &&
    units(flow.packet_limit) && positive(flow.slots) && flow.slots <= 48, 'Invalid context or worker limits.')
  requireValue(weight === null || (list(weight, 2) && weight.length === 2 && weight.every(natural) &&
    weight[0] <= weight[1] && weight[1] <= 1000), 'Expected a cache weight interval in thousandths or null.')
  requireValue(exactKeys(fees, ['compact', 'handoff', 'merge']) && Object.values(fees).every(fee),
    'Expected numeric compact, handoff and merge fees.')
  requireValue(list(tasks, 48) && tasks.length && tasks.every(t =>
    exactKeys(t, ['id', 'after', 'read', 'write', 'prompt', 'output', 'time', 'local']) &&
    label(t.id) && labels(t.after, 48) && resourceList(t.read) && resourceList(t.write) && work(t) &&
    (t.local === null || (exactKeys(t.local, ['prompt', 'output', 'time']) && work(t.local)))) &&
    labels(tasks.map(t => t.id)), 'Invalid task, resource reference or duplicate ID.')

  // Source order is the reference order for data hazards. Explicit dependencies can point forward.
  const index = new Map(tasks.map((t, i) => [t.id, i]))
  const edges = []
  const predecessors = tasks.map(() => new Set())
  function edge(i, j, reason, names = []) {
    requireValue(index.has(i) && index.has(j) && i !== j, 'Unknown or self dependency.')
    edges.push({ from: i, to: j, reason, resources: names })
    predecessors[index.get(j)].add(index.get(i))
  }
  for (const [i, t] of tasks.entries()) {
    for (const id of t.after) edge(id, t.id, 'declared')
    for (let j = 0; j < i; j++) {
      const earlier = tasks[j]
      for (const [a, b, reason] of [[earlier.write, t.read, 'write-read'],
        [earlier.read, t.write, 'read-write'], [earlier.write, t.write, 'write-write']]) {
        const names = intersects(a, b)
        if (names.length) edge(earlier.id, t.id, reason, names)
      }
    }
  }
  const waves = [], done = new Set()
  while (done.size < tasks.length) {
    const ready = tasks.map((_, i) => i).filter(i => !done.has(i) && [...predecessors[i]].every(p => done.has(p)))
    requireValue(ready.length, 'Dependency cycle or an order that reverses a data hazard.')
    const wave = ready.slice(0, flow.slots)
    waves.push(wave.map(i => tasks[i]))
    for (const i of wave) done.add(i)
  }
  // Keep serial reference order independent of the number of parallel workers.
  const ordered = []
  done.clear()
  while (done.size < tasks.length) {
    const i = tasks.findIndex((_, j) => !done.has(j) && [...predecessors[j]].every(k => done.has(k)))
    done.add(i)
    ordered.push(tasks[i])
  }

  const visible = new Set(initial)
  const cuts = []
  for (const [i, task] of ordered.entries()) {
    // A resource need only cross a cut if the next access reads its current version.
    const needed = new Map(), unexamined = new Set(visible)
    for (let k = i; k < ordered.length && unexamined.size; k++) {
      for (const r of ordered[k].read) if (unexamined.delete(r)) needed.set(r, ordered[k].id)
      for (const r of ordered[k].write) unexamined.delete(r)
    }
    const live = [...needed].map(([id, first_use]) => ({ id, first_use, ...resources[id] }))
    const mandatory = live.filter(r => r.kind === 'decision')
    cuts.push({ before: task.id, live, required: mandatory.map(v => v.id),
      required_tokens: sum(mandatory.map(v => v.tokens)), live_tokens: sum(live.map(v => v.tokens)) })
    for (const id of task.read) {
      requireValue(resources[id].kind === 'file' || visible.has(id), 'A decision is read before it exists.')
      visible.add(id)
    }
    for (const id of task.write) visible.add(id)
  }
  return { flow, ordered, waves, edges, cuts }
}
