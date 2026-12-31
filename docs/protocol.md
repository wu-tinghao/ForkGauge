# Reproduction protocol · workflow-v1

Run the commands in [the quick start](../README.md) from the repository root. Use the same commit for a comparison. The tool makes no network or model calls. The CLI exits 0 for a valid report, 1 for input or benchmark failure and 2 for invalid syntax. A valid report may explicitly withhold a recommendation.

## Evidence levels

| Entry | Evidence | Cannot establish |
| --- | --- | --- |
| `doctor` | Selected events, source agreement, observed output equality and line locations | Necessity, avoided model tokens, money or subscription debit |
| `plan` | A conditional calculation from the supplied graph | Correctness of undeclared dependencies, real model quality or latency |
| `bench` | Local execution of fixed small transformations plus an exhaustive cost cross-check | A real agent benchmark or the savings of changing a workflow |
| `ledger` | Union of identified requests across declared intervals | Completeness outside supplied intervals |
| `replay` | Matched controls, submitted outcomes, attempts and requests | Authentication, random assignment, causality or generalization |

All examples are synthetic. Labels in user-supplied workflow files appear in plan output. Use aliases, never raw prompts, internal names, command lines or paths. Input JSON documents are limited to 8 MiB. The session reader streams a selected local JSONL file up to its initial size. A very long individual line still needs memory.

## Check a session

The first line must be a single matching `session_meta` header. `--through N` includes line N. Invalid or short input is rejected. No search of the home directory occurs. Local mounts, alias resolution and symlinks remain under the caller's control.

The meter reconciles `token_usage_record` and `event_msg.token_count`. It never adds the two sources together. Only `verified` and `single_source` supply attributable tokens. Agreement cannot exclude common missing tails. A partial source, conflict, reset, inherited session or missing usage limits what can be attributed. Cached and reasoning components stay separate from the input-plus-output total. Trend points reflect reported request input. They do not measure exact remaining context.

The inspector supports a conservative subset of shell reads and recognizes structured exit data or a leading Codex process envelope. It compares exact UTF-8 output using in-memory fingerprints. Only complete, nonempty, equal successful read results count. Unrecognized tools, changed results, overlapping calls, incomplete result wrappers and task boundaries limit coverage. A reported long output is at least 8,192 visible bytes. A repeated failure needs three successive, identical, completed nonzero calls with the same result. An external edit, a hidden truncation or an unobserved result can change the interpretation. Large and repeated output findings may overlap. Never add them up as savings.

## Draft a workflow from a session

Run `node cli.mjs draft <session.jsonl> --json` in the project recorded in that file. The command accepts the same inclusive `--through N` boundary as `doctor`. The `forkgauge.draft/1` result contains observed counters separately from a reviewable `workflow`. A blocked draft has a reason and no workflow. Only complete, aligned turns with two reconciled sources qualify. The selected span must have no unassigned usage, ambiguous boundaries, aborted turns, compaction or observed delegation. The solver supports up to 48 tasks. Longer spans are never silently truncated.

Each node initially represents one observed turn. Its synthetic name follows the turn number. Consecutive edges preserve order. Actual dependencies, files and necessary decisions still need review. The draft contains no task text, paths, identifiers from the log, commands or replies. The session viewer never dispatches the plan.

For a run of single-request turns the draft treats the first input as entirely fresh. It then subtracts the preceding input plus output from the next input under an explicit full-retention assumption. This reproduces the original serial total when the assumption holds. A matching total cannot validate the assumption. Multiple requests in one turn, missing components, a window mismatch or a smaller input stop this derivation for the remaining turns. Output and elapsed milliseconds are historical quantities. An unrepresentable field stays null.

Review the `missing` fields, resources, history and relationships. Supply the transfer limit and fees in tokens and milliseconds. Set `cache_weight` only if you have a defensible scenario. Extract the reviewed `workflow` object for `plan` or use the in-app editor. The existing compiler checks the document. The draft deliberately fails those checks before review.

## Interpret advisory thresholds

The defaults in [advisor.mjs](../src/advisor.mjs) are engineering heuristics. They were chosen to stage reminders with increasing input pressure. They have no measured link to a subscription, price or provider limit. The fill ratio divides the latest observed request input by the reported model window. It cannot measure the precise remaining context.

| Condition | Effect |
| --- | --- |
| Fill at least 50% | Remind the user to record progress at a natural boundary in balanced mode. |
| Fill at least 80% | Review a possible transition. Missing cache evidence withholds the choice. |
| Fast mode below 90% | With cache data, allow the next check to finish before reconsidering. |
| Session cached share at least 50% at review | Consider compaction if background remains shared. A lower share suggests considering handoff only for separable work. |

These boundaries do not set the solver weight. Revisit them with matched workloads and accepted results, including rework and any loss of cache reuse. A subscription objective would need attributable debits, an explicit reset policy, competing use and a definition of a completed deliverable. Tokens alone cannot establish those quantities.

## Compute a schedule

Start with [workflow.json](../examples/workflow.json), schema `forkgauge.flow/1`. All numeric inputs are nonnegative safe integers, subject to [validation](../src/graph.mjs). Use 1–48 tasks and at most 128 resources. Use short ASCII labels. The input explicitly sets each assumption.

- `resources` gives the current representation size of each `file` or `decision`. `initial` lists already present resources. `history` is other retained context and excludes their sizes.
- `tasks` supply `id`, explicit dependencies `after`, version-sensitive `read` and `write` lists, extra `prompt`, `output` and positive `time`. Writes are part of the work estimate. A read uses the previous version before a write replaces it. `local` is either null or a caller-validated replacement with its own prompt, output and time for review. All declared replacements are considered together. No scripts are run.
- `window` caps a single task's modeled input plus output. `packet_limit` caps the retained packet at a reset. `slots` caps workers in each wave. `fees` gives direct extra tokens and time for compacting, preparing a handoff or merging a wave. Include preparation, checking, setup and likely rework in those scenario assumptions. Fees are external to the retained working context.
- `cache_weight` is an inclusive pair of integers from 0 to 1,000 or null. It represents the effective weight of **all retained context** relative to fresh input. Zero makes retained context free in this scenario. At 1,000 it counts in full. Actual hit rate, API price and account quota have different meanings. Null explores the whole grid and withholds a recommendation. `objective` defaults to `usage`, optionally `time`.

For task i, add newly loaded files, the prompt, and any new transfer packet. The previous context is eligible for reuse. The new context is previous context plus these fresh inputs plus output. The model treats the new context as eligible on the next task. Initial context includes the declared history and initial resources. Every reset clears it.

`projected_tokens = fresh + generated + overhead + eligible`

`score_units = fresh + generated + overhead + eligible × weight / 1000`

The optimizer minimizes the weighted score, then time, then raw projected tokens, then number of segments. With `time` priority, elapsed time comes first. All comparisons use integer thousandths. Units are hypothetical. An endpoint margin of 0.9 means that adding one full unit to the selected schedule would eliminate its advantage over continuing at that endpoint. A different competitor may overtake sooner.

The reference order is a stable topological order of explicit dependencies and declared resource hazards. Read-after-write, write-after-read and write-after-write follow input order. Equal file aliases are required for conflict detection. Missing aliases or undeclared dependencies can make a proposed grouping unsafe. Cycles fail validation.

A resource crosses a cut only if it was available earlier and its first later access reads the current version. An overwrite before any read kills that requirement. A compact packet retains all such resources. A handoff packet transfers only live decisions. Files are reloaded on first use. These are projections of transfer policies, without assumptions about an actual provider's summarizer.

The serial solver tests every contiguous segmentation of this fixed order with either kind of reset, including a reset before the first task. It also tests one separate parallel policy, a greedy ready-task wave schedule. Each task in this policy starts fresh, receives its own required decisions, reloads declared files and pays a handoff fee. A wave takes the maximum worker time plus any multi-worker merge time. The search excludes other task orders, hybrid serial/parallel waves and arbitrary subsets of local replacements. Optimality holds only inside this family.

The score for each schedule is affine in the reuse weight. If both grid endpoints choose the same schedule using the same tie rules, the entire interval has that winner. Otherwise the solver subdivides it. Adjacent intervals may have the same broad label yet differ in cut positions. Inspect `intervals[].plan.segments` and `boundaries`. A stable answer is conditional on all other inputs remaining fixed.

## Reproduce or challenge the benchmark

```sh
node cli.mjs bench --json
node --test test/solver.test.mjs
```

The [12 fixtures](../src/workloads.mjs) run short list operations, including filtering, counting, sorting and joining. The optimizer receives only the flow. The runner checks the final integer under feasible fixed policies and winning intervals. The same plan may appear twice. It deliberately drops one decision from one packet per negative control. Parallel waves execute deterministically in memory, without real worker concurrency. These are structural controls. A missing mandatory input fails before task execution.

The [reference enumerator](../src/oracle.mjs) separately simulates all keep, compact and handoff sequences for up to seven tasks, plus the same parallel policy. It checks objective values at every declared integer weight. It shares the graph compiler with the optimizer. Separate tests exercise ordering, hazards, malformed inputs, the absent-choice case and 64 deterministic generated workflows. The 4,012 grid checks are repeated calculations on 12 fixtures, not independent trials.

Two initial assumptions changed after enumeration. Warm reuse favors continuing only through 256‰ in its fixture. Cheap compaction alone wins only through 250‰ in its fixture. The original inputs stay fixed. These cases are regression checks, not blind holdouts. Change a single assumption in a copy, retain the changed input and inspect the new boundaries.

## Reconcile requests and matched runs

[overlap.json](../examples/overlap.json) uses `forkgauge.ranges/1`. Each inclusive range declares a stable stream alias, start, end, completeness and a list of requests. Each request uses a line, globally unique request alias across the data set, nonnegative tokens and measurement status. Only verified or single-source entries with a known identity and amount count toward the known subtotal. Zero is valid. A deliberately empty, complete range declares zero requests. Conflicting amounts, disputed positions, missing identities, unresolved statuses, incomplete ranges and inconsistent overlapping coverage prevent a complete total. Aliases must be consistent across copied sources. The ledger cannot discover an omitted file.

[paired.json](../examples/paired.json) uses `forkgauge.experiment/1`. Declare `synthetic` or `user-reported`. Each pair uses the same task, starting snapshot, model, effort, settings, environment, checks, token budget and first-pass stopping rule. Supply all sequential attempts with elapsed wall time in milliseconds or null, named boolean check results or null, and complete request ranges. Include setup, failed attempts, verification, retries and handoff work. Use disjoint observations across arms and pairs. Mark the run closed only when its outcome is final.

One failed acceptance gate, mismatched control, exceeded budget, incomplete trial, reused observation or unresolved meter withholds the pooled result. Missing time withholds the time comparison. The signed difference is baseline minus candidate. Leave-one-out positions identify single pairs whose removal changes the direction, including ties. Repeated attempts are included, and overlapping requests count once within a run. There is no significance or causal claim. A single paired result can motivate a new test but cannot establish a general effect.
