# ForkGauge

A local CLI for checking where a coding session spent context and deciding how to organize the next task. Private development preview. Node.js 22+, standard library only.

```sh
node cli.mjs demo
node cli.mjs demo --zh
node --test
```

Run the check from the directory recorded in the chosen Codex session. Replace the two paths with local files.

```sh
node "/path/to/forkgauge/cli.mjs" doctor "/path/to/session.jsonl"
node "/path/to/forkgauge/cli.mjs" doctor "/path/to/session.jsonl" --through 100 --json
```

The demo is synthetic. Findings include source line numbers, counterexamples and actions for the next pass. Only full, matching nonempty outputs of successful, sequential reads count as confirmed repeats. Large outputs and repeated failures are review cues. File bytes and token counts stay separate. No model calls, telemetry, hooks, account discovery or directory scan.

`usage.mjs` retains the original JSON meter interface. Treat its output as private. The newer doctor omits identifiers, command text, file names, content, fingerprints and quota balances. Review even anonymous counts before sharing.
