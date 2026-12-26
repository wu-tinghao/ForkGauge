import { test } from 'node:test'
import { spawnSync } from 'node:child_process'
import { fileURLToPath } from 'node:url'
import assert from 'node:assert/strict'

const cwd = fileURLToPath(new URL('../', import.meta.url))
const cli = fileURLToPath(new URL('../cli.mjs', import.meta.url))
const run = (...args) => spawnSync(process.execPath, [cli, ...args], { cwd, encoding: 'utf8' })

test('all CLI commands produce parseable, versioned, anonymous JSON', () => {
  for (const [args, schema] of [
    [['demo'], 'doctor'], [['bench'], 'benchmark'], [['plan', 'examples/workflow.json'], 'plan'],
    [['ledger', 'examples/overlap.json'], 'ledger'], [['replay', 'examples/paired.json'], 'replay']
  ]) {
    const a = run(...args, '--json'), b = run(...args, '--json')
    assert.equal(a.status, 0, a.stderr)
    assert.equal(a.stderr, '')
    assert.equal(a.stdout, b.stdout)
    assert.equal(JSON.parse(a.stdout).schema, 'forkgauge.' + schema + '/1')
    assert.ok(!a.stdout.includes(cwd))
  }
})

test('usage errors, invalid documents and missing local files have private error messages and exit codes', () => {
  for (const args of [['doctor'], ['doctor', 'private-path.jsonl', '--through', '0'],
    ['doctor', 'private-path.jsonl', '--through', '12bad'], ['demo', '--through', '2'],
    ['demo', '--json', '--json'], ['plan', 'private-path.jsonl'], ['unrecognized']]) {
    const result = run(...args)
    assert.equal(result.status, 2)
    assert.ok(!result.stderr.includes('private-path'))
    assert.equal(result.stdout, '')
  }
  for (const args of [['doctor', 'private-path.jsonl'], ['plan', 'examples/paired.json'],
    ['ledger', 'package.json'], ['doctor', '//private-path/project/file.jsonl'], ['plan', 'https://private-path/data.json']]) {
    const result = run(...args)
    assert.equal(result.status, 1)
    assert.equal(result.stdout, '')
    assert.doesNotMatch(result.stderr, /private-path|file:\/\/|\.mjs:\d+/)
  }
})

test('help, Chinese output, standalone legacy demo and no-input behavior work', () => {
  assert.match(run().stdout, /doctor/)
  assert.match(run('--help', '--zh').stdout, /离线/)
  assert.match(run('demo', '--zh').stdout, /合成示例/)
  assert.match(run('bench', '--zh').stdout, /12\/12/)
  const old = spawnSync(process.execPath, ['demo.mjs'], { cwd, encoding: 'utf8' })
  assert.equal(old.status, 0)
  const v = JSON.parse(old.stdout)
  assert.equal(v.tokens.total_tokens, 220)
  assert.equal(v.reads.repeats.length, 1)
})
