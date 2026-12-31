// Source-only diagnostic. Read pinned public source as data. No HTTP, CLI,
// executable gateway, credentials, model or user session is involved.
import assert from 'node:assert/strict'
import { createHash } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { measure } from '../src/text-meter.mjs'

const root = process.argv[2]
if (!root) throw Error('Pass the local Magpie v0.1.7651 source directory, not a profile.')
const sha256 = value => createHash('sha256').update(value).digest('hex')
function source(name, digest) {
  const bytes = readFileSync(join(root, 'internal', name))
  if (sha256(bytes) !== digest) throw Error('Re-audit changed upstream source before comparing: ' + name)
  return bytes.toString('utf8')
}
const account = source('provider/account.go', 'd7dc8cebd5bb17737631a044df6de2ed1e524202eaf253514dec6d9c287df16e')
const codex = source('provider/codex_request.go', 'db87c59abbce3244a1826afb3c4a8ebaede1c1b8257c002b350f1ede99e4ee70')
const text = source('provider/chatgpt_api.go', 'dbf32b67e419f66e0fde3cf9d3c04bfa4528175e5efcfc5a37e7bc4c047c0a91')
const extra = source('provider/extrabody.go', 'd1072ec598c60c8edf5a12ab1f38da2b06d0613418e2b504f6bdccbca22d0595')
const gateway = source('gateway/gateway.go', 'fe2fb31cd03aa3b1fe928447d18da42230d350a989e1f3bb3980b76c70c77853')
const responses = source('gateway/responses.go', '63e5f53939fa878736bf8612fdaf192e239057b5256d8c161f10449699d35b70')
const catalog = JSON.parse(source('codexcat/codex_instructions.json',
  'bbabeaef774ec6933348ea612bb6d4fd46129d65d191905e654eaf97b40d564f'))
const block = (s, start, end) => s.split('\n').slice(start-1,end).join('\n')
assert.match(block(gateway,14569,14580), /readChat\(body, facts\)/)
assert.match(block(gateway,14691,14698), /return buildResponses\(/)
assert.match(block(responses,2159,2167), /out\["instructions"\] = r.System/)
assert.match(block(gateway,12895,12901), /p\.Prepare\(body\)/)
assert.match(block(account,394,401), /p\.Account\.body\(body\)/)
assert.match(block(account,1494,1499), /acct\.body, acct\.uncapped = codexBody/)
assert.match(block(codex,554,570), /savedPrompts\.get[^]*codexCLIPrompts\.get[^]*codexcat\.Official/)
assert.match(block(codex,643,671), /if !lite[^]*codex = codexInstructions\(model\)[^]*DeveloperMessage\(own\)[^]*m\["instructions"\] = codex/)
assert.match(block(extra,70,75), /ExtraBodyReserved.*"instructions"/)
assert.match(block(text,972,997), /a\.body, a\.uncapped = siwcBody/)
assert.doesNotMatch(block(text,778,839), /codexInstructions\(|codexBody\(|codexcat\.Official/)
assert.equal(catalog.codex,'rust-v0.172.0')
const model = 'gpt-5.6-luna'
const base = catalog.instructions[model]
const template = measure([base]).counts[0].tokens
assert.equal(template,3552)
const desktop = readFileSync(new URL('../desktop/Direct.cs',import.meta.url),'utf8')
const value = key => JSON.parse(desktop.match(new RegExp('const string '+key+' = ("[^"]*");'))[1])
assert.equal(value('SampleModel'),model)
const prompts = ['SampleTask','SampleTaskB','CombinedSample'].map(key => value('ShortIntro')+'\n\n'+value(key))
const bodies = measure(prompts).counts.map(row => row.tokens)
assert.deepEqual(bodies,[49,51,82])
const receipts = [[3649,3200,51],[3651,3300,69],[3682,3300,118],[3649,3300,91]]
const samples = receipts.map(([input, cached, output],index) => {
  const body = bodies[index % 3]
  return {body,input,gap:input-body,cached,fresh:input-cached,output,total:input+output}
})
assert.ok(samples.every(row => row.gap === 3600))
const change = key => samples[0][key] + samples[1][key] - samples[2][key]
const paired = Object.fromEntries(['cached','fresh','output','total'].map(key => [key,change(key)]))
assert.deepEqual(paired,{cached:3200,fresh:418,output:2,total:3620})
console.log(JSON.stringify({scope:'pinned public source + synthetic counters; no inference or billing estimate',
  magpie:'v0.1.7651', codex:catalog.codex, model, encoding:'o200k_base', public_template_sha256:sha256(base),
  public_template_tokens:template, unexplained_if_same_template:samples[0].gap-template, samples, paired},null,2))
