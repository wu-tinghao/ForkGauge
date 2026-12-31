# ForkGauge

[简体中文](README.zh-CN.md) · [Reproduction protocol](docs/protocol.md) · [Related projects (中文)](docs/toolbox.md)

ForkGauge audits Codex sessions locally. Find repeated reads, repeated failures and oversized tool outputs, then inspect the log lines behind each finding.

**Windows x64** · [Download ZIP](https://github.com/wu-tinghao/ForkGauge/releases/download/v0.2.0-alpha.13/ForkGauge-0.2.0-alpha.13-windows-x64.zip) · [SHA-256 checksum](https://github.com/wu-tinghao/ForkGauge/releases/download/v0.2.0-alpha.13/ForkGauge-0.2.0-alpha.13-windows-x64.zip.sha256) · **Unsigned EXE**

[All downloads](https://github.com/wu-tinghao/ForkGauge/releases/tag/v0.2.0-alpha.13) · [Privacy](docs/privacy.md) · [MIT license](LICENSE) · [Checks](https://github.com/wu-tinghao/ForkGauge/actions/workflows/checks.yml)

## Try it

**CLI on Windows, macOS or Linux.** With Git and Node.js 22 or newer installed, download the repository and run the synthetic demo. If you already downloaded the source ZIP, start with the last command from its extracted `ForkGauge` folder.

```sh
git clone https://github.com/wu-tinghao/ForkGauge.git
cd ForkGauge
node cli.mjs demo
```

The demo runs locally. In the sample, the same read returns the same 2,200 bytes and ForkGauge reports the matching line numbers. It also flags three repeated failures and one oversized tool result. Byte counts are shown in bytes. The report keeps them separate from Token use.

![ForkGauge desktop audit showing evidence lines and Token breakdown for a synthetic Codex session](docs/images/session-audit.png)

**Windows x64 desktop.** Requires .NET Framework 4.8. Verify the ZIP, then extract it completely and keep `app` next to `ForkGauge.exe`. Open the EXE, choose **试用示例** (Try demo), then **查看体检** (Inspect session). From the download folder, run `Get-FileHash -Algorithm SHA256 "ForkGauge-0.2.0-alpha.13-windows-x64.zip"` and compare the resulting hash with the checksum file. [Build instructions](docs/packaging.md).

Once you are ready to inspect your own records, choose **查找项目** (Find projects) and authorize the specific folders you want. The [project monitor](docs/project.md) groups usage by project and folds duplicate records. [See the multi-project screenshot](docs/images/project-usage.png).

| Mode | Data boundary |
| --- | --- |
| Demo | Built-in synthetic data. No account or model needed. |
| `doctor` | Reads the chosen session locally and prints findings with evidence lines. |
| Project monitor | Checks local metadata, then reads matching sessions within approved projects. Grants and numeric history stay on the machine. |
| Model connection | Optional. Review the receiver and text preview before confirming a send. The selected service can retain data under its own configuration. |

The [privacy guide](docs/privacy.md) covers storage, project revocation and provider sign-out. For feedback use [Issues](https://github.com/wu-tinghao/ForkGauge/issues) with synthetic inputs. For private reports see [SECURITY.md](SECURITY.md).

## More tools

The Windows desktop also provides local text cleanup, handoff drafts, and optional model routing. The CLI can plan and audit a workflow against explicit assumptions. See the [trial guide](docs/trial.md) and [desktop guide](docs/desktop.md) for these workflows.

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

See [the protocol](docs/protocol.md) for assumptions, schema limits, failure states and audit commands. ForkGauge uses the [MIT license](LICENSE).
