# ForkGauge

[简体中文](README.zh-CN.md) · [Reproduction protocol](docs/protocol.md) · [Related projects (中文)](docs/toolbox.md)

**When does a fresh thread cost more than continuing?** Give ForkGauge a small task graph and a range of assumptions about context reuse. It computes the points where the preferred schedule changes, shows the decisions a handoff must preserve, and can check paired results for counterexamples.

Private development preview. Node.js 22+, standard library only. Run directly from this folder. No install, account, model key or remote service.

```sh
node cli.mjs demo
node cli.mjs bench
node cli.mjs plan examples/workflow.json
node cli.mjs ledger examples/overlap.json
node cli.mjs replay examples/paired.json
node --test
```

Add `--zh` for Chinese or `--json` for machine-readable output. All included data is synthetic.

| Question | Command | What to inspect |
| --- | --- | --- |
| Which work can overlap? | `plan` | In the example, implementation and fixtures can overlap. Verification waits for both. |
| What could overturn the plan? | `plan` | The example favors continuing up to 45‰ and a handoff at 46‰. These are scenario weights. |
| Can we check the solver? | `bench` | 12 fixtures, 48 output checks, 4,012 weight checks and 26 deliberate decision omissions. |
| Did overlap inflate the total? | `ledger` | The shared 15-token request counts once. The union is 32. |
| Can we trust the pooled comparison? | `replay` | One retry included. Removing the first pair reverses the result. |

The benchmark runs small deterministic operations. It measures no LLM behavior. The plan optimizes a documented family of schedules. It does not launch agents, compress a thread or change the workspace.

**How much does the extra search help?** In six of nine comparable fixtures a fixed policy already ties it. The three partial improvements share one two-step task. [See the baseline comparison and limits](docs/evidence.md).

## Check one session

Run the check from the directory recorded in the chosen Codex session. Replace the two paths with local files.

```sh
node "/path/to/forkgauge/cli.mjs" doctor "/path/to/session.jsonl"
node "/path/to/forkgauge/cli.mjs" doctor "/path/to/session.jsonl" --through 100 --json
```

The demo is synthetic. Findings include source line numbers, counterexamples and actions for the next pass. Only full, matching nonempty outputs of successful, sequential reads count as confirmed repeats. Large outputs and repeated failures are review cues. File bytes and token counts stay separate. No model calls, telemetry, hooks, account discovery or directory scan.

`usage.mjs` retains the original JSON meter interface. Treat its output as private. The newer doctor omits identifiers, command text, file names, content, fingerprints and quota balances. Review even anonymous counts before sharing.

See [the protocol](docs/protocol.md) for assumptions, schema limits, failure states and audit commands. This preview has no public release or redistribution license yet.
