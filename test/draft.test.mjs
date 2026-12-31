import test from 'node:test'
import assert from 'node:assert/strict'
import { draftSession, renderDraft } from '../src/draft.mjs'
import { solve } from '../src/solver.mjs'
import { inspectSession, run } from '../src/workbench.mjs'
import { demoLines } from '../src/demo.mjs'

function session(inputs = [120, 200, 290]) {
  const lines = []
  const add = (type, payload) => lines.push(JSON.stringify({ type, payload }))
  const event = (type, fields = {}) => add('event_msg', { type, ...fields })
  add('session_meta', { cwd: process.cwd(), id:'not-public-id' })
  let total = { input_tokens:0, cached_input_tokens:0, output_tokens:0, reasoning_output_tokens:0 }
  for (const [index, input] of inputs.entries()) {
    const turn_id = 'not-public-turn-'+index
    event('task_started', { turn_id })
    event('user_message', {message:'not-public-query'})
    const usage = { input_tokens:input, cached_input_tokens: Math.min(35,input), output_tokens:20, reasoning_output_tokens:9 }
    total = Object.fromEntries(Object.entries(total).map(([k,v]) => [k, v+usage[k]]))
    add('token_usage_record', { turn_id, usage, response_id:'not-public-response-'+index })
    event('token_count', {info: { model_context_window:8000, total_token_usage:total, last_token_usage:usage }})
    event('task_complete', { turn_id, duration_ms:1000+index })
  }
  return lines
}
test('draft is sequential, strips identifiers and reconciles the whole serial replay without counting retained context twice', async () => {
  const draft = await draftSession(session())
  assert.equal(draft.status,'review_required')
  assert.deepEqual(draft.serial,{fresh:250,carried:360,generated:60,total:670})
  assert.match(renderDraft(draft,'zh'),/沿用上下文 360/)
  assert.doesNotMatch(JSON.stringify(draft),/not-public/)
  const {workflow, observations} = draft
  assert.deepEqual(workflow.tasks.map(t => t.prompt),[120,60,70])
  assert.deepEqual(workflow.tasks.map(t => t.after),[[],['step-1'],['step-2']])
  assert.deepEqual(observations.map(r => [r.from,r.to,r.total,r.cached]),[[2,6,140,35],[7,11,220,35],[12,16,310,35]])
  assert.equal(observations[1].prompt_basis,'full_retention_scenario')
  assert.equal(workflow.cache_weight,null)
  assert.equal(workflow.fees.compact.tokens,null)
  assert.equal(workflow.packet_limit,null)
  assert.throws(() => solve(workflow))
  await assert.rejects(run({action:'draft-plan',reviewed:true,text:JSON.stringify(workflow)}))
  workflow.packet_limit = 1000
  for (const fee of Object.values(workflow.fees)) Object.assign(fee,{tokens:180,time:5})
  const solved = solve(workflow)
  assert.equal(solved.status,'unknown_weight')
  assert.equal(solved.recommendation,null)
  assert.equal(solved.alternatives[0].plan.projected_tokens,140+220+310)
  const text = JSON.stringify(workflow)
  await assert.rejects(run({action:'draft-plan', reviewed:false,text}))
  assert.equal((await run({action:'draft-plan',reviewed:true,text})).kind,'schedule')
  assert.deepEqual(JSON.parse((await inspectSession(session())).flowDraft.text),(await draftSession(session())).workflow)
})
test('no invented prompt on multiple requests, a shrinking window, unknown duration or excessive counters',async () => {
  const example = await draftSession(demoLines())
  assert.equal(example.observations[0].requests,3)
  assert.equal(example.observations[0].total,5220)
  assert.equal(example.workflow.tasks[0].prompt,null)
  assert.equal(example.serial,null)
  assert.equal(example.workflow.tasks[0].time,null)
  assert.equal(example.workflow.window,null)
  assert.ok(example.missing.includes('tasks[0].prompt'))
  assert.doesNotMatch(JSON.stringify(example),/notes\.md|example-test|Fixture unavailable/)
  const shrunk = await draftSession(session([230,180,330]))
  assert.equal(shrunk.serial,null)
  assert.deepEqual(shrunk.workflow.tasks.map(t => t.prompt),[230,null,null])
  const high = await draftSession(session([1000001]))
  assert.equal(high.workflow.tasks[0].prompt,null)
  assert.match(renderDraft(shrunk,'zh'),/待补齐/)
})
test('unverified, incomplete, unrelated, aborted, multi-agent or oversized sessions are withheld, never silently truncated',async () => {
  const add = (type, payload = {}) => JSON.stringify({type:'event_msg',payload:{type,...payload}})
  const base = session()
  const cases = [
    base.map((s,i)=>i===4 ? s.replace('"token_count"', '"token_count","turn_id":"misplaced"') : s),
    base.filter(s => !s.includes('token_usage_record')), base.slice(0,-1), [...base,'broken'],
    [base[0].replace('"cwd"', '"forked_from_id":"not-public","cwd"'),...base.slice(1)],
    [...base,add('task_started'),add('turn_aborted')],
    [...base,add('collab_agent_spawn_end')], [...base,add('context_compacted')],
    [base[0],base[3],base[4],...base.slice(6)],
    base.map((s,i)=>i===3 ? s.replace('120','121') : s),
    session(Array.from({length:49},(_,i) => 120+i*50))
  ]
  for (const [i,lines] of cases.entries()) {
    const draft = await draftSession(lines)
    assert.equal(draft.status,'blocked','case '+i)
    assert.equal(draft.workflow,null)
    assert.equal(draft.observations.length,0)
    assert.match(renderDraft(draft,'zh'),/暂不生成/)
  }
  assert.equal((await draftSession(session(Array.from({length:48},(_,i)=>120+i*50)))).workflow.tasks.length,48)
  assert.equal((await draftSession(base,{through:6})).workflow.tasks.length,1)
  assert.equal((await draftSession(base,{through:5})).status,'blocked')
})
