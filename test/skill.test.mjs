import test from 'node:test'
import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { mkdtemp, readFile, writeFile } from 'node:fs/promises'
import os from 'node:os'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const cli = fileURLToPath(new URL('../cli.mjs', import.meta.url))
const skill = fileURLToPath(new URL('../skills/forkgauge/SKILL.md', import.meta.url))

test('skill metadata and the two prescribed commands resolve and run locally', async () => {
  const text = await readFile(skill, 'utf8')
  assert.match(text, /^---\nname: forkgauge\n/)
  assert.match(text, /\ndescription: .+/)
  assert.match(text, /cli\.mjs" doctor/)
  assert.match(text, /cli\.mjs" advise/)
  assert.equal(path.resolve(path.dirname(skill), '../../cli.mjs'), cli)

  const root = await mkdtemp(path.join(os.tmpdir(), 'forkgauge-skill-'))
  const id = '00000000-0000-4000-8000-000000000001'
  const body = { input_tokens: 800, cached_input_tokens: 100, output_tokens: 50,
    reasoning_output_tokens: 0, total_tokens: 850 }
  const lines = [
    JSON.stringify({ type: 'session_meta', payload: { cwd: root, id } }),
    JSON.stringify({ type: 'event_msg', payload: { type: 'token_count',
      info: { last_token_usage: body, total_token_usage: body, model_context_window: 1000 } } }),
    JSON.stringify({ type: 'token_usage_record', payload: { thread_id: id, response_id: 'r1',
      usage: body, thread_token_usage: body } })
  ].join('\n') + '\n'
  const file = path.join(root, 'rollout.jsonl')
  await writeFile(file, lines)

  const doctor = spawnSync(process.execPath, [cli, 'doctor', file, '--zh'], { cwd: root, encoding: 'utf8' })
  assert.equal(doctor.status, 0, doctor.stderr)
  assert.match(doctor.stdout, /会话体检/)
  assert.doesNotMatch(doctor.stdout, new RegExp(root.replace(/\\/g, '\\\\')))

  const advise = spawnSync(process.execPath, [cli, 'advise', file, '--zh'], { cwd: root, encoding: 'utf8' })
  assert.equal(advise.status, 0, advise.stderr)
  assert.match(advise.stdout, /考虑新会话交接/)
  assert.doesNotMatch(advise.stdout, new RegExp(root.replace(/\\/g, '\\\\')))
})
