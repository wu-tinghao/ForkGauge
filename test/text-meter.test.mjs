import test from 'node:test'
import assert from 'node:assert/strict'
import { createHash } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { spawnSync } from 'node:child_process'
import { fileURLToPath } from 'node:url'
import { measure } from '../src/text-meter.mjs'

const folder = new URL('../vendor/gpt-tokenizer/', import.meta.url)
const digest = bytes => createHash('sha256').update(bytes).digest('hex')
test('offline meter uses only the pinned gpt-tokenizer 4.1.2 subset', () => {
  const manifest = readFileSync(new URL('files.json', folder))
  assert.equal(digest(manifest), '9af235822555eb82da422eabbc2aed1792010d6857a0a8d5198d092dd04bc7c7')
  const files = JSON.parse(manifest)
  assert.equal(Object.keys(files).length, 24)
  for (const [name, expected] of Object.entries(files))
    assert.equal(digest(readFileSync(new URL(name, folder))), expected, name)
})

const a = '仅整理文字，不调用工具，不虚构。\n\n把下面的记录整理成两行待办，每行写负责人和任务，不超过60字。小林周五交初稿，周六检查格式，检查人待定。'
const b = a.replace('小林周五交初稿，周六检查格式，检查人待定。','小周周二交清单，周三核对数量，核对人待定。')
test('reference counts exclude service envelopes, special strings are ordinary text', () => {
  const input = [a,b,'Hello, world!','<|endoftext|>']
  assert.deepEqual(measure(input), { counts: [49,51,4,7].map(tokens => ({tokens})) })
  assert.ok(measure(['😀中文\nabc'.repeat(4200)]).counts[0].tokens > 10000)
})

test('worker rejects oversized, ill-formed, or non-text requests and emits no material', () => {
  for (const input of [null, 'a', [''], [null], ['a'.repeat(48001)], ['\ud800'], Array(5).fill('x')])
    assert.throws(() => measure(input), RangeError)
  const worker = fileURLToPath(new URL('../src/text-meter.mjs', import.meta.url))
  for (const input of [JSON.stringify([a]), '{"unknown":"PRIVATE_ONLY"}', '{broken']) {
    const p = spawnSync(process.execPath, [worker], { input, encoding: 'utf8', windowsHide: true })
    assert.equal(p.stderr, '')
    assert.equal(p.status, input.startsWith('[') ? 0 : 1)
    assert.equal(p.stdout, p.status === 0 ? '{"counts":[{"tokens":49}]}' : '')
  }
})
