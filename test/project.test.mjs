import test from 'node:test'
import assert from 'node:assert/strict'
import { appendFile, copyFile, mkdir, mkdtemp, readFile, readdir, writeFile } from 'node:fs/promises'
import { execFileSync } from 'node:child_process'
import path from 'node:path'
import os from 'node:os'
import { fileURLToPath } from 'node:url'
import { createHash, randomUUID } from 'node:crypto'
import { discoverProjects, createProjectMonitor, projectRecent, inspectProjectFile } from '../src/project.mjs'
import { harnessKey, directoryOf, harnessTotals, projectExports } from '../src/project-sources.mjs'

const thread = '00000000-0000-4000-8000-000000000001'
const other = '00000000-0000-4000-8000-000000000002'
const row = (type,payload) => JSON.stringify({type,payload})+'\n'
function pair(response,step,total=step) {
  const parts = n => ({input_tokens:n*8,cached_input_tokens:n,output_tokens:n*2,reasoning_output_tokens:0,total_tokens:n*10})
  const usage = parts(step), sum = parts(total)
  return row('token_usage_record',{response_id:response,usage,thread_token_usage:sum}) +
    row('event_msg',{type:'token_count',info:{last_token_usage:usage,total_token_usage:sum}})
}
function content(cwd,id,n=10,extra={},response='rsp-'+id) {
  return row('session_meta',{cwd,id,...extra}) + row('turn_context',{cwd}) +
    row('event_msg',{type:'user_message',message:'not-public-prompt'}) + pair(response,n)
}
const basename = id => 'rollout-2026-05-02T01-02-03-'+id+'.jsonl'
async function setup() {
  const root = await mkdtemp(path.join(os.tmpdir(),'fg-project-'))
  const a = path.join(root,'team-one','app'), b = path.join(root,'team-two','app')
  const sessions = path.join(root,'sessions'), archived = path.join(root,'archived_sessions')
  const env = {CODEX_HOME:root, LOCALAPPDATA:root,FORKGAUGE_WINDOW:'isolated'}
  for (const dir of [a,b,sessions,archived]) await mkdir(dir,{recursive:true})
  const save = async (id,text,archive=false) => {
    const file = path.join(archive ? archived : sessions,basename(id))
    await writeFile(file,text)
    return file
  }
  const grant = async () => (await discoverProjects({env})).items.find(row => row.directory === a)
  const open = async () => createProjectMonitor(await grant(),{env})
  return {a,b,sessions,archived,env,root,save,grant,open}
}

test('directory identity uses the entire path, handles the Windows namespace and rejects ambiguous roots',()=>{
  assert.equal(directoryOf('C:\\Team\\app\\').normalized,'c:/team/app')
  assert.equal(directoryOf('\\\\?\\C:\\TEAM\\app').normalized,'c:/team/app')
  for (const name of ['C:\\','..','app','C:\\x\\..\\y','C:\\lib.\\x','C:\\dir:secret','\\\\files\\share','//other/x','C:\\x\nbad'])
    assert.equal(directoryOf(name),null)
})
test('project picker reads only headers, suggests the launch directory and respects a pinned thread',async()=>{
  const {a,b,env,save,grant}=await setup()
  await save(thread,content(a,thread))
  await save(other,row('session_meta',{cwd:b,id:other})+'not-json\n')
  const picker=await discoverProjects({env,launch:a})
  assert.equal(picker.items.length,2)
  assert.equal(picker.items[0].directory,a)
  assert.equal(picker.items[0].suggested,true)
  assert.doesNotMatch(JSON.stringify(picker),/not-public|rollout-|00000000-/)
  const current=await grant()
  env.CODEX_THREAD_ID=other
  const pinned=await discoverProjects({env})
  assert.deepEqual(pinned.items.map(row=>row.directory),[b])
  assert.equal((await createProjectMonitor(current,{env}).poll()).reason,'project-mismatch')
  env.CODEX_HOME=b
  assert.equal((await createProjectMonitor(current,{env}).poll()).reason,'project-unavailable')
  assert.equal((await discoverProjects({env})).items.length,0)
})
test('project without sessions starts from the explicit launch folder, then picks up its first session',async()=>{
  const {a,b,env,save}=await setup()
  const [grant]=(await discoverProjects({env,launch:a})).items
  const monitor=createProjectMonitor(grant,{env})
  assert.equal((await monitor.poll()).reason,'project-wait')
  await save('foreign',content(b,'foreign'))
  assert.equal((await monitor.poll()).project.total,null)
  await save('first',content(a,'first'))
  assert.equal((await monitor.poll()).project.total,100)
})
test('latest file from another project never changes the reading; archiving, appending and duplicate polls do not inflate totals',async()=>{
  const {a,b,save,open}=await setup()
  const live=await save(thread,content(a,thread))
  await save('past',content(a,'past',20),true)
  const monitor=await open()
  const first=await monitor.poll()
  assert.equal(first.total,100)
  assert.equal(first.project.total,300)
  assert.equal(first.project.cached,30)
  assert.equal(first.project.verified,2)
  assert.deepEqual([first.project.active,first.project.archived],[1,1])
  assert.doesNotMatch(JSON.stringify(first),/not-public|team-one|00000000-|rsp-|rollout-/)
  await save(other,content(b,other,12345))
  assert.equal((await monitor.poll()).scannedBytes,0)
  const more=pair('next',7,17)
  await appendFile(live,more)
  const after=await monitor.poll()
  assert.equal(after.parsedBytes,Buffer.byteLength(more))
  assert.equal(after.project.total,370)
  await save(thread,content(a,thread)+more,true)
  const copy=await monitor.poll()
  assert.equal(copy.project.total,370)
  assert.equal(copy.project.duplicates,1)
  assert.equal((await monitor.poll()).scannedBytes,0)
  assert.equal((await (await open()).poll()).project.total,370)
})
test('same session with conflicting copies, inherited history and shared response identities are quarantined',async()=>{
  const {a,save,open}=await setup()
  await save('one',content(a,'one',10))
  await save('one',content(a,'one',13),true)
  await save('fork',content(a,'fork',99,{forked_from_id:'one'}))
  await save('dup1',content(a,'dup1',11,{},'copy'))
  await save('dup2',content(a,'dup2',12,{},'copy'))
  await save('safe',content(a,'safe',11))
  const {project}=await (await open()).poll()
  assert.deepEqual([project.total,project.blocked,project.verified],[110,4,1])
})
test('complete duplicate receipts are counted once; independent equal usage is counted twice and partial overlaps are excluded',async()=>{
  const {a,save,open}=await setup()
  await save('one',content(a,'one',12,{},'same-id'))
  await save('copy',content(a,'copy',12,{},'same-id'))
  await save('equal',content(a,'equal',12,{},'unrelated'))
  const monitor=await open()
  const first=(await monitor.poll()).project
  assert.deepEqual([first.total,first.duplicates,first.blocked],[240,1,0])
  await save('mixed',content(a,'mixed',12,{},'same-id')+pair('additional',3,15))
  const second=(await monitor.poll()).project
  assert.deepEqual([second.total,second.duplicates,second.blocked],[120,1,2])
})
test('the same ID in two projects invalidates both copies and cannot be inspected through recent',async()=>{
  const {a,b,save,env,grant}=await setup()
  await save('id',content(a,'id',11))
  const project=await grant()
  const monitor=createProjectMonitor(project,{env})
  assert.equal((await monitor.poll()).project.total,110)
  await save('id',content(b,'id',77),true)
  const after=await monitor.poll()
  assert.deepEqual([after.available,after.project.total,after.project.blocked],[false,null,1])
  assert.equal((await projectRecent({action:'recent',project},env)).items.length,0)
})
test('single-source and incomplete counts never join the verified sum; a changed cwd fails closed',async()=>{
  const {a,b,save,open}=await setup()
  await save('single',content(a,'single').split('\n').slice(0,-2).join('\n')+'\n')
  await save('mismatch',content(a,'mismatch')+row('turn_context',{cwd:b}))
  const file=await save('pending',content(a,'pending')+'{"type":"turn_')
  const monitor=await open()
  const {project}=await monitor.poll()
  assert.deepEqual([project.total,project.singles,project.singleTotal,project.blocked],[null,1,100,2])
  await appendFile(file,'context","payload":{}}\n')
  assert.equal((await monitor.poll()).project.total,100)
  await writeFile(file,content(b,'pending'))
  assert.equal((await monitor.poll()).project.total,null)
})
test('a change to the bound profile never falls back to another home; project-aware picker, handoff and manual file validation agree',async()=>{
  const {a,b,env,grant,save}=await setup()
  const allowed=await save(thread,content(a,thread))
  const foreign=await save(other,content(b,other))
  const project=await grant()
  const list=await projectRecent({action:'recent',project},env)
  assert.equal(list.items.length,1)
  assert.equal((await projectRecent({action:'inspect-recent',key:list.items[0].key,project},env)).total,100)
  assert.equal((await inspectProjectFile({path:allowed,project},env)).total,100)
  await assert.rejects(inspectProjectFile({path:foreign,project,handoff:true},env))
  const monitor=createProjectMonitor(project,{env})
  assert.equal((await monitor.poll()).project.total,100)
  env.LOCALAPPDATA=b
  const changed=await monitor.poll()
  assert.equal(changed.project,null)
  assert.equal(changed.available,false)
  await assert.rejects(projectRecent({action:'recent',project},env))
})

const fixtureTime=Date.parse('2026-05-02T12:00:00.000Z')
function event(projectId,id,value=50,kind='exact-local',op=id) {
  return {schemaVersion:1,eventId:id,timestamp:new Date(fixtureTime-1000).toISOString(),
    provider:{id:'rtk'},context:{projectId,harnessId:'codex',sessionId:null,operationId:op},
    measurement:{class:kind,beforeChars:150,afterChars:150-value},outcome:{changed:true}}
}
test('Token Harness project identity and metrics preserve units, classes, negative deltas and count an operation once',()=>{
  const salt='0'.repeat(64), key=harnessKey(directoryOf('C:\\Team\\app'),salt)
  assert.equal(key,'p_'+createHash('sha256').update(salt+'\0c:/team/app').digest('hex').slice(0,12))
  const row=event(key,'same')
  const tokens=event(key,'tok')
  Object.assign(tokens.measurement,{beforeTokens:38,afterTokens:42})
  const totals=harnessTotals([row,row,tokens,event(key,'est',13,'estimated-local'),event(key,'stage1',8,'exact-local','stack'),
    event(key,'stage2',8,'exact-local','stack'),event(key,'bad',60,'counterfactual'),event('foreign','other',120),
    {...event(key,'old'),timestamp:'2025-05-02T20:00:00Z'}],key,fixtureTime)
  assert.deepEqual([totals.operations,totals.duplicates,totals.skipped],[3,1,2])
  assert.deepEqual([totals.exactChars,totals.exactTokens,totals.estimateChars,totals.estimateTokens],[50,-4,13,null])
  assert.equal(harnessTotals([row,event(key,'same',45)],key,fixtureTime).operations,0)
  const original={...row,source:{nativeEventId:'provider-record'}}
  const imported={...original,eventId:'another-import'}
  const replay=harnessTotals([original,imported],key,fixtureTime)
  assert.deepEqual([replay.operations,replay.duplicates,replay.exactChars],[1,1,50])
  const conflict=harnessTotals([original,{...imported,measurement:{...imported.measurement,afterChars:0}}],key,fixtureTime)
  assert.deepEqual([conflict.operations,conflict.skipped,conflict.exactChars],[0,1,null])
})
test('read-only discovery handles calendar boundaries and refuses all-project data when attribution is missing',async()=>{
  const {a,b,env,root,save,grant}=await setup()
  await save(thread,content(a,thread))
  const dir=path.join(root,'TokenHarness'), metrics=path.join(dir,'metrics')
  await mkdir(metrics,{recursive:true})
  const salt='7'.repeat(64), key=harnessKey(directoryOf(a),salt)
  const permit=await grant()
  const info=createProjectMonitor(permit,{env,now:()=>fixtureTime})
  await writeFile(path.join(metrics,'events-2026-05.jsonl'),[event(key,'april-may'),
    event(harnessKey(directoryOf(b),salt),'other')].map(v=>JSON.stringify(v)).join('\n')+'\n')
  assert.equal((await info.poll()).project.harness.state,'unattributed')
  assert.deepEqual(await readdir(dir),['metrics'])
  await writeFile(path.join(dir,'attribution-salt'),salt+'\n')
  await writeFile(path.join(metrics,'events-2026-04.jsonl'),JSON.stringify({...event(key,'old',12),timestamp:'2026-04-30T21:00:00Z'})+'\n')
  const result=await createProjectMonitor(permit,{env,now:()=>fixtureTime}).poll()
  assert.equal(result.project.harness.exactChars,62)
  assert.equal(result.project.total,100)
  assert.doesNotMatch(JSON.stringify(result),new RegExp(key+'|'+salt))
})
test('five optional named exports are automatically detected as separate references, not additional usage',async()=>{
  const {a,save,open}=await setup()
  await save('export',content(a,'export'))
  const folder=path.join(a,'.forkgauge','reports')
  await mkdir(folder,{recursive:true})
  for(const name of ['agent-office','ccam','ccusage','codeburn','token-harness'])
    await copyFile(new URL('../examples/'+name+'.json',import.meta.url),path.join(folder,name+'.json'))
  await writeFile(path.join(folder,'other.json'),'non-report')
  const result=await (await open()).poll()
  assert.equal(result.project.total,100)
  assert.equal(result.project.reports.length,5)
  assert.ok(result.project.reports.every(r=>!('byDay' in r)))
  await writeFile(path.join(folder,'ccam.json'),await readFile(path.join(folder,'ccusage.json')))
  assert.equal((await projectExports(directoryOf(a))).rejected,1)
})
test('project worker protocol requires a grant before polling and stops at EOF',async()=>{
  const {a,b,save,grant,env}=await setup()
  await save(thread,content(a,thread))
  await save(other,content(b,other,99))
  const worker=fileURLToPath(new URL('../src/workbench.mjs',import.meta.url))
  const input=JSON.stringify(await grant())+'\nnext\nnext\n'
  const options={input,env:{...env,SystemRoot:process.env.SystemRoot},encoding:'utf8',windowsHide:true,timeout:15000}
  const data=execFileSync(process.execPath,[worker,'--project-watch'],options).trim().split('\n').map(s=>JSON.parse(s))
  assert.equal(data[0].project.total,100)
  assert.equal(data[1].unchanged,true)
  assert.equal(data[1].scannedBytes,0)
  assert.throws(()=>execFileSync(process.execPath,[worker,'--project-watch'],{...options,input:'next\n'}))
})

const origin=Date.parse('2026-06-01T12:00:00.000Z')
function inputAt(offset,message='private-input',extra={}) {
  return JSON.stringify({timestamp:new Date(origin+offset).toISOString(),type:'event_msg',
    payload:{type:'user_message',message,...extra}})+'\n'
}
async function portfolio() {
  const base=await setup()
  const {env,a,b,root,save}=base
  const c=path.join(root,'unselected','app')
  await mkdir(c,{recursive:true})
  const A=await save(thread,content(a,thread,10)+inputAt(-2000))
  const B=await save(other,content(b,other,20)+inputAt(-1000))
  const C=await save('unselected',content(c,'unselected',999)+inputAt(0))
  const {items}=await discoverProjects({env,multi:true,launch:a})
  const find=dir=>items.find(item=>item.directory===dir)
  const first=find(a), second=find(b)
  const binding={...first,projects:[first,second]}
  let time=origin
  const advance=(by=1000)=>{time+=by}
  const watch=(config={})=>createProjectMonitor({...binding,...config},{env,now:()=>time})
  return {...base,c,A,B,C,first,second,binding,watch,advance}
}
test('multi discovery supports a single consent across same-name folders and never silently extends it',async()=>{
  const {a,b,c,C,env,watch,first,second,advance}=await portfolio()
  env.CODEX_THREAD_ID=thread
  const picker=await discoverProjects({env,multi:true,launch:b})
  assert.deepEqual(picker.items.filter(it=>it.suggested).map(it=>it.directory),[a])
  assert.deepEqual(new Set(picker.items.map(it=>it.directory)),new Set([a,b,c]))
  const monitor=watch({launch:b})
  const read=await monitor.poll()
  assert.deepEqual(read.selection,{key:first.key,basis:'thread',stamp:origin-1000})
  assert.equal(read.project.total,100)
  assert.deepEqual(read.portfolio.map(p=>[p.key,p.total]),[[first.key,100],[second.key,200]])
  assert.doesNotMatch(JSON.stringify(read),/team-two|team-one|unselected|private-input|not-public|rsp-|00000000-/)
  advance()
  await appendFile(C,inputAt(1000))
  const next=await monitor.poll()
  assert.equal(next.scannedBytes,0)
  assert.equal(next.selection.key,first.key)
  env.CODEX_THREAD_ID=randomUUID()
  const unknown=await monitor.poll()
  assert.equal(unknown.reason,'project-mismatch')
  assert.equal(unknown.portfolio,undefined)
})
test('automatic focus follows user activity A-B-A, holds while editing and ignores background writes',async()=>{
  const {a,b,A,B,watch,first,second,advance}=await portfolio()
  const monitor=watch({launch:a})
  const initial=await monitor.poll()
  assert.equal(initial.selection.basis,'launch')
  assert.equal(initial.project.total,100)
  advance()
  await appendFile(B,row('event_msg',{type:'task_started'})+pair('background',5,25))
  const background=await monitor.poll()
  assert.equal(background.selection.key,first.key)
  assert.equal(background.portfolio[1].total,null) // open turn is provisional
  assert.equal(background.project.total,100)
  await appendFile(B,row('event_msg',{type:'task_complete'}))
  const finished=await monitor.poll()
  assert.equal(finished.portfolio[1].total,250)
  assert.equal(finished.selection.key,first.key)
  advance()
  await appendFile(B,inputAt(2000))
  const held=await monitor.poll({hold:true,display:first.key})
  assert.equal(held.selection.basis,'deferred')
  assert.equal(held.project.total,100)
  const toB=await monitor.poll({display:first.key})
  assert.deepEqual([toB.selection.key,toB.selection.basis,toB.total,toB.project.total],[second.key,'input',250,250])
  assert.notEqual(toB.matchKey,initial.matchKey)
  assert.notEqual(toB.unchanged,true)
  const retry=await monitor.poll({display:first.key})
  assert.equal(retry.total,250)
  assert.equal(retry.scannedBytes,0)
  advance()
  await appendFile(A,inputAt(3000))
  const toA=await monitor.poll()
  assert.equal(toA.selection.key,first.key)
  assert.equal(toA.scannedBytes,(await readFile(A)).length)
  assert.equal(toA.matchKey,initial.matchKey)
  assert.equal(toA.project.total,100)
  assert.equal((await monitor.poll()).scannedBytes,0)
  const pinned=watch({pinned:true})
  assert.equal((await pinned.poll()).selection.basis,'manual')
  advance()
  await appendFile(B,inputAt(4000))
  assert.equal((await pinned.poll()).selection.key,first.key)
  assert.equal((await watch().poll()).selection.key,second.key)
  assert.equal((await watch({stamp:origin+4000}).poll()).selection.key,first.key)
  assert.equal((await watch({launch:b}).poll()).selection.key,second.key)
})
test('ambiguous, invalid, stale, archived, forked and programmatic activity cannot take over the foreground',async()=>{
  const {a,b,A,B,save,watch,first,second,advance}=await portfolio()
  const monitor=watch({launch:a})
  await monitor.poll()
  advance()
  await appendFile(A,inputAt(1000))
  await appendFile(B,inputAt(1000))
  const tied=await monitor.poll()
  assert.deepEqual([tied.selection.basis,tied.selection.key],['ambiguous',first.key])
  advance()
  await save('old-history',content(b,'old-history')+inputAt(2000),true)
  await save('fork',content(b,'fork',30,{forked_from_id:'fork-origin'})+inputAt(2000))
  await save('delegate',content(b,'delegate',30,{source:{subagent:'review'}})+inputAt(2000))
  await save('job',content(b,'job',30,{source:'exec'})+inputAt(2000))
  await appendFile(B,inputAt(90000)+inputAt(2000,' ')+row('event_msg',{type:'user_message',message:'no-time'}))
  assert.equal((await monitor.poll()).selection.key,first.key)
  advance(30000)
  await monitor.poll()
  await save('copied',content(b,'copied')+inputAt(8000))
  const pending=inputAt(32000)
  await appendFile(B,pending.trimEnd())
  assert.equal((await monitor.poll()).selection.key,first.key)
  await appendFile(B,'\n')
  assert.equal((await monitor.poll()).selection.key,second.key)
  await appendFile(A,row('turn_context',{cwd:b})+inputAt(32000))
  assert.equal((await monitor.poll()).portfolio[0].total,null)
})
test('conflicting project receipts are excluded in both directions and legitimate equal usage is kept',async()=>{
  const {a,b,save,watch,first}=await portfolio()
  await save('same-size',content(b,'same-size',10))
  await save('repeat',content(a,'repeat',11,{},'cross-project'))
  await save('foreign-repeat',content(b,'foreign-repeat',11,{},'cross-project'))
  await save('also-repeat',content(b,'also-repeat',11,{},'cross-project'),true)
  const monitor=watch({launch:a})
  const result=await monitor.poll()
  assert.deepEqual(result.portfolio.map(p=>[p.total,p.blocked]),[[100,1],[300,2]])
  assert.equal(result.selection.key,first.key)
  assert.equal((await monitor.poll()).scannedBytes,0)
  await save('same-session',content(a,'same-session',13))
  await save('same-session',content(b,'same-session',14),true)
  assert.deepEqual((await monitor.poll()).portfolio.map(p=>[p.total,p.blocked]),[[100,2],[300,3]])
})
test('multi grants reject wrong scopes, duplicate grants, mismatched profiles and unapproved launch hints',async()=>{
  const {a,c,first,second,watch,env}=await portfolio()
  for (const projects of ['invalid',[],[second],[first,first],[first,{...second,directory:a}],[first,{...second,key:'wrong'}]]) {
    const data=await watch({projects}).poll()
    assert.equal(data.reason,'project-unavailable')
    assert.equal(data.portfolio,undefined)
  }
  assert.equal((await watch({launch:c}).poll()).reason,'project-mismatch')
  const monitor=watch()
  await monitor.poll()
  env.LOCALAPPDATA=c
  assert.equal((await monitor.poll()).reason,'project-unavailable')
})
test('worker returns only active inspector and compact summaries, and recognizes a view change without another write',async()=>{
  const {first,second,env,binding}=await portfolio()
  const worker=fileURLToPath(new URL('../src/workbench.mjs',import.meta.url))
  const input=JSON.stringify(binding)+'\nhold:'+first.key+'\nnext:'+first.key+'\nnext:'+second.key+'\n'
  const options={input,env:{...env,SystemRoot:process.env.SystemRoot},encoding:'utf8',windowsHide:true,timeout:15000}
  const [held,next,idle]=execFileSync(process.execPath,[worker,'--project-watch'],options).trim().split('\n').map(JSON.parse)
  assert.equal(held.selection.basis,'deferred')
  assert.equal(held.total,100)
  assert.equal(next.total,200)
  assert.equal(idle.scannedBytes,0)
  assert.equal(idle.unchanged,true)
  assert.doesNotMatch(JSON.stringify(next.portfolio),/matchKey|draft|cwd|label|reports|message|findings|user/)
})

test('a pinned project cannot be overwritten by an unrelated launch thread',async()=>{
  const {env,watch,first,second}=await portfolio()
  env.CODEX_THREAD_ID=other
  const conflict=await watch({pinned:true}).poll()
  assert.equal(conflict.reason,'project-mismatch')
  assert.equal(conflict.project,null)
  assert.equal((await watch().poll()).selection.key,second.key)
  env.CODEX_THREAD_ID=thread
  assert.equal((await watch({pinned:true}).poll()).selection.key,first.key)
})
test('shared Token Harness event and provider IDs are withheld for both authorized folders, regardless of ordering',async()=>{
  const {a,b,c,root,env,binding}=await portfolio()
  const salt='a'.repeat(64)
  const [ka,kb,kc]=[a,b,c].map(dir=>harnessKey(directoryOf(dir),salt))
  const dir=path.join(root,'TokenHarness')
  await mkdir(path.join(dir,'metrics'),{recursive:true})
  await writeFile(path.join(dir,'attribution-salt'),salt+'\n')
  const data=[
    event(ka,'same',80),event(kb,'same',80),
    {...event(kb,'native-B',90),source:{nativeEventId:'provider-1'}},
    {...event(ka,'native-A',90),source:{nativeEventId:'provider-1'}},
    event(ka,'unique-a',15),event(kb,'unique-b',20),event(kc,'unique-a',150)
  ]
  await writeFile(path.join(dir,'metrics','events-2026-05.jsonl'),data.map(v=>JSON.stringify(v)).join('\n')+'\n')
  for (const [launch,expected] of [[a,15],[b,20]]) {
    const monitor=createProjectMonitor({...binding,launch},{env,now:()=>fixtureTime})
    const result=await monitor.poll()
    const h=result.project.harness
    assert.deepEqual([h.operations,h.skipped,h.exactChars],[1,2,expected])
    assert.doesNotMatch(JSON.stringify(result),/provider-1|native-A|unique-b|unique-a/)
  }
})
test('project changes and temporary gaps remove stale readings without carrying another project context',async()=>{
  const {a,b,A,B,watch,first,second,advance}=await portfolio()
  const monitor=watch({launch:a})
  const initial=await monitor.poll()
  const original=await readFile(A)
  await writeFile(A,'')
  const missing=await monitor.poll()
  assert.deepEqual([missing.selection.key,missing.reason,missing.project.total,missing.total],
    [first.key,'project-wait',null,undefined])
  await writeFile(A,original)
  const restored=await monitor.poll()
  assert.equal(restored.matchKey,initial.matchKey)
  assert.equal(restored.project.total,100)
  advance()
  await appendFile(B,inputAt(1000)+row('turn_context',{cwd:a}))
  const foreign=await monitor.poll()
  assert.equal(foreign.selection.key,first.key)
  assert.equal(foreign.portfolio[1].total,null)
  advance()
  await writeFile(B,content(b,other,21)+inputAt(2000))
  const corrected=await monitor.poll()
  assert.equal(corrected.selection.key,second.key)
  assert.equal(corrected.project.total,210)
  assert.notEqual(corrected.matchKey,initial.matchKey)
})
