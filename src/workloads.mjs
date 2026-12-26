// Fixed, inspectable local transformations. The planner receives only the flow, never
// these implementations, initial values, acceptance targets or expected strategies.
const file = tokens => ({ kind: 'file', tokens })
const decision = tokens => ({ kind: 'decision', tokens })
const task = (id, read, write, fields = {}) => ({
  id, after: [], read, write, prompt: 100, output: 60, time: 8, local: null, ...fields
})
const base = {
  schema: 'forkgauge.flow/1', resources: { rule: decision(40), log: file(600), selected: file(120), count: file(10) },
  initial: ['rule', 'log'], history: 450, window: 16000, packet_limit: 900,
  slots: 2, cache_weight: [100, 300],
  fees: { compact: { tokens: 500, time: 2 }, handoff: { tokens: 200, time: 3 }, merge: { tokens: 150, time: 2 } },
  tasks: [task('filter', ['log', 'rule'], ['selected']), task('count', ['selected'], ['count'])]
}

const impl = {
  filter: (log, rule) => log.filter(n => n >= rule),
  count: selected => selected.length,
  replace: () => 6,
  left: (items, rule) => items.filter(n => n >= rule),
  right: (items, rule) => items.filter(n => n >= rule),
  join: (left, right) => left.concat(right).length,
  sort: items => [...items].sort((a, b) => a - b),
  unique: items => [...new Set(items)],
  summarize: (items, rule) => items.filter(n => n >= rule).length
}

function fixture(id, overrides, status, expected, initial = { rule: 5, log: [2, 5, 8, 8, 3, 1] }, target = 3) {
  return { id, flow: structuredClone({ ...base, ...overrides }), status, expected, initial, target }
}

export function workloads() {
  return [
    fixture('warm-review', {}, 'conditional', null),
    fixture('cold-context', { history: 11500 }, 'stable', 'handoff'),
    fixture('cache-flip', { history: 9000, cache_weight: [0, 1000] }, 'conditional', null),
    fixture('compact-cheap', { history: 9000, fees: { ...base.fees, compact: { tokens: 80, time: 1 } } },
      'conditional', null),
    fixture('tight-window', { history: 0, window: 840 }, 'stable', 'mixed'),
    fixture('missing-weight', { cache_weight: null }, 'unknown_weight', null),
    fixture('packet-too-small', { packet_limit: 20, tasks: [task('summarize', ['log', 'rule'], ['count'])] },
      'stable', 'continue'),
    fixture('no-fit', { window: 150 }, 'infeasible', null),
    fixture('batch-review', { tasks: [task('summarize', ['log', 'rule'], ['count'],
      { prompt: 900, output: 820, local: { prompt: 70, output: 20, time: 2 } })] }, 'stable', 'local'),
    fixture('two-modules', {
      resources: { rule: decision(40), a: file(200), b: file(200), x: file(40), y: file(40), count: file(10) },
      initial: ['rule'], objective: 'time',
      tasks: [task('left', ['a', 'rule'], ['x'], { time: 20 }),
        task('right', ['b', 'rule'], ['y'], { time: 18 }), task('join', ['x', 'y'], ['count'])]
    }, 'stable', 'parallel', { rule: 5, a: [3, 7, 8], b: [5, 9, 1] }, 4),
    fixture('shared-write', {
      tasks: [task('sort', ['log'], ['log']), task('unique', ['log'], ['log']),
        task('summarize', ['log', 'rule'], ['count'])], objective: 'time'
    }, 'stable', 'continue', { rule: 5, log: [8, 2, 8, 7, 9, 7, 4] }, 3),
    fixture('superseded-rule', {
      history: 11500, tasks: [task('replace', [], ['rule']), task('summarize', ['log', 'rule'], ['count'])]
    }, 'stable', 'handoff', { rule: 5, log: [5, 8, 3, 6] }, 2)
  ]
}

// Execute concrete list operations in memory. Files survive a reset. Decisions only
// survive through the explicit packet. Only declared input resources reach a task.
export function execute(workload, plan, omit = null) {
  const { flow, initial, target } = workload
  const world = new Map(Object.entries(initial))
  const done = new Set()
  const byId = new Map(flow.tasks.map(t => [t.id, t]))
  const failed = reason => ({ passed: false, reason, completed: done.size })
  for (const [index, segment] of plan.segments.entries()) {
    const visible = new Set(segment.mode === 'continue' ? flow.initial :
      segment.packet.filter(id => !(omit?.index === index && omit.id === id)))
    for (const id of segment.tasks) {
      const t = byId.get(id)
      if (!t || done.has(id) || t.after.some(after => !done.has(after))) return failed('task_order')
      if (t.read.some(key => !world.has(key) ||
          (flow.resources[key].kind === 'decision' && !visible.has(key)))) return failed('missing_input')
      const out = impl[id](...t.read.map(key => world.get(key)))
      world.set(t.write[0], out)
      visible.add(t.write[0])
      done.add(t.id)
    }
  }
  if (done.size !== flow.tasks.length || world.get('count') !== target) return failed('wrong_artifact')
  return { passed: true, completed: done.size, result: target }
}
