# Where does segmentation add anything?

Snapshot of the `workflow-v1` suite. The question is narrower than overall solver correctness. Can a mid-task reset beat the best feasible policy already in the fixed menu, at the same inputs and priorities?

## Result

Of 12 scenarios, nine have both a supplied weight interval and a feasible fixed policy. In six of those nine, the flexible search adds no advantage. It improves the objective on part of the weight range in the other three. **All three use the same two-step filter/count task.** A fourth scenario can meet its context limit only by splitting. It uses that same task, too.

| Fixture | Better grid points | Tied | Interpretation |
| --- | ---: | ---: | --- |
| warm-review | 44 | 157 | Continue wins through 256‰. A reset before counting wins from 257‰. |
| cache-flip | 626 | 375 | The position of a reset matters. |
| compact-cheap | 50 | 151 | A second reset becomes worthwhile starting at 251‰. |
| cold-context, packet-too-small, batch-review, two-modules, shared-write, superseded-rule | 0 each | 201 each | A fixed policy already matches the best score. |
| tight-window | — | — | No fixed policy fits. Mixed fits. |
| missing-weight | — | — | Uncalibrated. The sweep is illustrative. |
| no-fit | — | — | No policy fits. |

For `warm-review`, the first step leaves 1,250 units of reusable context. Restarting before counting pays 200 in transfer overhead and reloads 120 from a file. The threshold is (200 + 120) / 1,250 = 0.256. At equality, continuing is faster. This calculation is specific to the declared inputs. Its value is in exposing what would change the decision.

The comparator selects the strongest of continue, one initial compaction, one initial handoff, a parallel wave schedule and local substitutions at each grid point. That menu is a subset of the solver's alternatives. A zero loss count follows from the search design when implemented correctly. It does not show superiority to an experienced user, a production scheduler or a different cost model.

The 12 cases contain five distinct ordered task-name sequences. Seven use filter/count. The 48 checks include repeated plans. Missing-decision tests exercise an explicit required-input check. They cannot establish that a model will remember an unstated constraint. Both enumerator and solver share the graph compiler. Each task consumes only one modeled model call. A real task may take many turns, change its output volume or require repair when its context changes. The current score gives fresh input and output equal weight and does not identify actual cache hits.

## Reproduce

Run `node --input-type=module` with the following program on standard input from the repository root. The program reads the original fixture definitions without changing the assumptions.

```js
import { workloads } from './src/workloads.mjs'
import { solve, score } from './src/solver.mjs'

for (const { id, flow } of workloads()) {
  const r = solve(flow)
  const candidates = r.alternatives.filter(x => x.feasible).map(x => x.plan)
  let better = 0, tied = 0, worse = 0
  if (!flow.cache_weight || !candidates.length) {
    console.log(id, !flow.cache_weight ? 'no weight' : r.status === 'infeasible' ? 'no fit' : 'mixed only')
    continue
  }
  function compare(a, b, w) {
    return (flow.objective === 'time' && a.time - b.time) ||
      score(a, w) - score(b, w) || a.time - b.time || a.projected_tokens - b.projected_tokens
  }
  for (const { from, to, plan } of r.intervals) {
    for (let w = from; w <= to; w++) {
      const best = candidates.reduce((a, b) => compare(a, b, w) <= 0 ? a : b)
      const delta = compare(plan, best, w)
      if (delta < 0) better++
      else if (delta > 0) worse++
      else tied++
    }
  }
  console.log(id, { better, tied, worse })
}
```

## Evidence needed before a real recommendation

1. Freeze the task state, acceptance checks, model, effort, time limit, context and cost assumptions before seeing outcomes. Record abstentions.
2. Include each attempt, transfer, failed check and repair. Isolate cache state across treatments when possible. Report shared-cache uncertainty.
3. Compare against the user's normal practice, always continue, native compaction and a simple fixed rule. Keep unknown inputs unknown.
4. Use held-out task families with materially different dependency patterns. Measure time spent preparing the graph as well as tool runtime and task completion. Keep token components, money and subscription quotas separate.
5. If the decision reverses on a plausible range of assumptions, offer a conditional explanation or abstain. Retain losses alongside wins.

See [the protocol](protocol.md) and [prior projects](toolbox.md). This repository contains no independent human trials or paid model evaluations.
