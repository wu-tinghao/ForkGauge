import { test } from 'node:test'
import { spawnSync } from 'node:child_process'
import { mkdtemp, writeFile } from 'node:fs/promises'
import os from 'node:os'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import assert from 'node:assert/strict'
import { demoLines } from '../src/demo.mjs'

const cwd = fileURLToPath(new URL('../', import.meta.url))
const cli = fileURLToPath(new URL('../cli.mjs', import.meta.url))
const run = (...args) => spawnSync(process.execPath, [cli, ...args], { cwd, encoding: 'utf8' })

test('draft CLI keeps the selected boundary, redacts raw event data and never guesses a missing prompt', async () => {
  const folder = await mkdtemp(path.join(os.tmpdir(),'workflow-'))
  const file = path.join(folder,'private-trace.jsonl')
  const lines = demoLines(cwd)
  await writeFile(file,lines.join('\n'))
  const result = run('draft',file,'--json')
  assert.equal(result.status,0,result.stderr)
  const draft = JSON.parse(result.stdout)
  assert.equal(draft.schema,'forkgauge.draft/1')
  assert.equal(draft.workflow.tasks[0].prompt,null)
  assert.doesNotMatch(result.stdout,/private-trace|notes\.md|test-run\.log|Fixture unavailable/)
  assert.equal(JSON.parse(run('draft',file,'--through',String(lines.length-1),'--json').stdout).status,'blocked')
  assert.match(run('draft',file,'--zh').stdout,/原序串行/)
})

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
    ['demo', '--json', '--json'], ['plan', 'private-path.jsonl'], ['unrecognized'], ['advise']]) {
    const result = run(...args)
    assert.equal(result.status, 2)
    assert.ok(!result.stderr.includes('private-path'))
    assert.equal(result.stdout, '')
  }
  for (const args of [['doctor', 'private-path.jsonl'], ['plan', 'examples/paired.json'],
    ['ledger', 'package.json'], ['doctor', '//private-path/project/file.jsonl'], ['plan', 'https://private-path/data.json'],
    ['advise', 'private-path.jsonl']]) {
    const result = run(...args)
    assert.equal(result.status, 1)
    assert.equal(result.stdout, '')
    assert.doesNotMatch(result.stderr, /private-path|file:\/\/|\.mjs:\d+/)
  }
})

test('advise CLI reads one session and returns a versioned, anonymous decision', async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), 'forkgauge-advise-'))
  const id = '00000000-0000-4000-8000-000000000001'
  const body = { input_tokens: 800, cached_input_tokens: 100, output_tokens: 50,
    reasoning_output_tokens: 0, total_tokens: 850 }
  const lines = [
    JSON.stringify({ type: 'session_meta', payload: { cwd, id } }),
    JSON.stringify({ type: 'event_msg', payload: { type: 'token_count',
      info: { last_token_usage: body, total_token_usage: body, model_context_window: 1000 } } }),
    JSON.stringify({ type: 'token_usage_record', payload: { thread_id: id, response_id: 'r1',
      usage: body, thread_token_usage: body } })
  ].join('\n') + '\n'
  const file = path.join(root, 'rollout.jsonl')
  await writeFile(file, lines)
  const json = run('advise', file, '--json')
  assert.equal(json.status, 0, json.stderr)
  const parsed = JSON.parse(json.stdout)
  assert.equal(parsed.schema, 'forkgauge.advise/1')
  assert.equal(parsed.decision, 'handoff')
  const prefix = run('advise', file, '--through', '2', '--json')
  assert.equal(prefix.status, 0, prefix.stderr)
  assert.equal(JSON.parse(prefix.stdout).evidence.status, 'single_source')
  assert.equal(run('advise', file, '--through', '4').status, 1)
  assert.equal(run('advise', file, '--through', '0').status, 2)
  assert.doesNotMatch(json.stdout, new RegExp(root.replace(/\\/g, '\\\\')))
  const text = run('advise', file, '--zh')
  assert.match(text.stdout, /考虑新会话交接/)
})

test('compare CLI reads two sessions and returns a versioned, anonymous verdict', async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), 'forkgauge-compare-'))
  const usage = total => ({ input_tokens: total, cached_input_tokens: 0, output_tokens: 0,
    reasoning_output_tokens: 0, total_tokens: total })
  const write = async (name, id, total) => {
    const body = usage(total)
    const lines = [
      JSON.stringify({ type: 'session_meta', payload: { cwd, id } }),
      JSON.stringify({ type: 'event_msg', payload: { type: 'token_count',
        info: { last_token_usage: body, total_token_usage: body, model_context_window: 10000 } } }),
      JSON.stringify({ type: 'token_usage_record', payload: { thread_id: id, response_id: name,
        usage: body, thread_token_usage: body } })
    ].join('\n') + '\n'
    const file = path.join(root, name + '.jsonl')
    await writeFile(file, lines)
    return file
  }
  const reference = await write('reference', '00000000-0000-4000-8000-000000000001', 5220)
  const candidate = await write('candidate', '00000000-0000-4000-8000-000000000002', 2610)
  const json = run('compare', reference, candidate, '--ref-accepted', '3', '--cand-accepted', '6', '--json')
  assert.equal(json.status, 0, json.stderr)
  const parsed = JSON.parse(json.stdout)
  assert.equal(parsed.schema, 'forkgauge.compare/1')
  assert.equal(parsed.comparable, true)
  assert.equal(parsed.check.direction, 'lower')
  assert.doesNotMatch(json.stdout, new RegExp(root.replace(/\\/g, '\\\\')))
  const text = run('compare', reference, candidate, '--ref-accepted', '3', '--cand-accepted', '6', '--zh')
  assert.match(text.stdout, /单位用量下降/)
  assert.equal(run('compare', reference, candidate, '--ref-accepted', '3').status, 2)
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
