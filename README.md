# ForkGauge

[简体中文](README.zh-CN.md) · [Reproduction protocol](docs/protocol.md) · [Related projects (中文)](docs/toolbox.md)

ForkGauge checks Codex session usage across projects, flags repeated reads and reconciles duplicate records. Try the synthetic demo with Node.js 22+ from the repository root.

```sh
node cli.mjs demo
```

The demo runs offline and shows three findings in a 5,220-token sample. Try [the workflow benchmark](docs/evidence.md) to compare strategies.

[Usage examples](docs/overhead.md) · [Trial guide](docs/trial.md) · [Build instructions](docs/packaging.md)

**Start here** · ForkGauge 0.2.0-alpha.12 comes in one Windows x64 ZIP. Extract everything, keep the `app` folder beside `ForkGauge.exe`, and open the program. It bundles Node and a gateway. No gateway starts on launch. Running from source requires Node.js 22+.

Select **查找项目** (Find projects), check the full paths you want, then choose **授权所选项目** (Allow selected projects) once. The [project monitor](docs/project.md) restores the selection after restart. It follows the specified thread, launch folder or new user input within approved folders. Use **项目详情** to pin a folder, view history, add projects, pause or revoke. The monitor keeps protected numeric snapshots per folder and excludes conflicting receipts. It grants no model access. Report imports are optional.

**Enter a task and click “自动处理” (Process automatically).** Local rules handle Chinese to-do lists, ordered line transformations, frequency counts, log condensation and CSV or TSV conversion. These tasks work with the EXE alone. Keep the full folder for the bundled gateway, offline token estimates and session analysis.

Use “分项示例” for a mixed task. Local material stays out of the model preview, follow-up revisions and review. Separate requests are the default for independent model tasks. Sharing a single request requires the explicit first line “独立任务（允许合并）”. Compare the estimated text size with the service receipt after a confirmed submission. An estimate cannot establish billing or quota savings.

The first time you need a model, choose “仅允许本机” (local only) or “允许本机和已有账号” (local and existing accounts). Use “更改权限” to change this choice for the current window. ForkGauge checks Ollama and LM Studio first. If allowed and needed, it checks existing ChatGPT authorization, the official Codex CLI’s default login and configured gateways, giving a remembered source priority. It never signs you in automatically or reuses browser cookies.

ForkGauge stops at a preview. Check the recipient, model and full text before confirming. Sending may use quota or incur charges. To choose a model yourself, open “手动选模型” and “更多接入方式”. See the [trial guide (中文)](docs/trial.md), [desktop guide (中文)](docs/desktop.md) and [packaging notes](docs/packaging.md).

**When does a fresh thread cost more than continuing?** Give ForkGauge a small task graph and a range of assumptions about context reuse. It computes the points where the preferred schedule changes, shows the decisions a handoff must preserve, and can check paired results for counterexamples.

The following local CLI examples use the Node.js 22+ standard library. They require no installation, account, key or remote service.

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
node "/path/to/forkgauge/cli.mjs" advise "/path/to/session.jsonl" --zh
node "/path/to/forkgauge/cli.mjs" compare "/path/to/reference.jsonl" "/path/to/candidate.jsonl" --ref-accepted 3 --cand-accepted 6 --zh
```

The demo is synthetic. Findings include source line numbers, counterexamples and actions for the next pass. Only full, matching nonempty outputs of successful, sequential reads count as confirmed repeats. Large outputs and repeated failures are review cues. File bytes and token counts stay separate. No model calls, telemetry, hooks, account discovery or directory scan.

`advise` returns a bounded "continue / consider compaction / consider a fresh handoff" decision with its break-even condition when usage is attributable and the context window is visible. It reports "insufficient evidence" otherwise, and never compacts, dispatches or switches models by itself. When the check confirms repeated identical reads of the same range, it adds a "consider a local script" alternative for counting, filtering or diffing steps. Parallel work still requires task independence and feasibility facts in `plan`.

`compare` runs a same-standard comparison across two explicitly selected sessions. Enter only the accepted-outcome counts; usage totals and measurement state are read automatically. It reports the direction of per-unit usage and the strict maximum total that would still beat the reference, and withholds the verdict unless both totals are cross-checked, available and from different sources. A single comparison cannot prove the change came from one suggestion.

`usage.mjs` retains the original JSON meter interface. Treat its output as private. The newer doctor omits identifiers, command text, file names, content, fingerprints and quota balances. Review even anonymous counts before sharing.

See [the protocol](docs/protocol.md) for assumptions, schema limits, failure states and audit commands. This preview has no public release or redistribution license yet.
