import path from 'node:path'
import { open } from 'node:fs/promises'
import { createHash } from 'node:crypto'
import { requireValue, sessionLines } from './input.mjs'
import { append, checkpoint, currentThread, fileInfo, inspectSession, maxLiveBytes, projectSession, sessionsRoot, walk } from './live.mjs'
import { directoryOf, fingerprint, harnessForProject, localTree, projectExports } from './project-sources.mjs'

const headLimit = 512 * 1024
const stable = (a,b) => a && b && a.identity === b.identity && a.size === b.size &&
  a.mtimeMs === b.mtimeMs && a.ctimeMs === b.ctimeMs
const safeId = value => typeof value === 'string' && /^[a-z0-9_-]{1,160}$/i.test(value) ? value.toLowerCase() : null

function scopeId(dir, env) {
  const home = directoryOf(sessionsRoot(env))
  requireValue(home, 'Local profile required')
  // Grants do not follow a different Codex home or another metrics profile.
  return fingerprint(['forkgauge.project/1',home.normalized,directoryOf(env.LOCALAPPDATA)?.normalized ?? '',
    dir.normalized].join('\0'))
}
function header(line) {
  const record = JSON.parse(line.replace(/^\uFEFF/,''))
  const data = record?.payload
  const dir = directoryOf(data?.cwd)
  const id = safeId(data?.id ?? data?.session_id ?? data?.thread_id)
  requireValue(record?.type === 'session_meta' && dir && id, 'Unscoped session')
  for (const alt of [data.id,data.thread_id,data.session_id])
    if (alt != null) requireValue(safeId(alt) === id, 'Conflicting identity')
  // Agent jobs, inherited histories and unattended exec sessions can have
  // user_message events too. They never imply foreground user activity.
  const interactive = !data.forked_from_id && !data.forked_from && !data.parent_thread_id &&
    !data.agent_role && !data.agent_nickname && (data.thread_source == null || data.thread_source === 'user') &&
    (data.source == null || ['cli','vscode','app-server','desktop'].includes(data.source))
  return { dir, id, interactive }
}
async function openKnown(info) {
  requireValue(await localTree(path.dirname(info.file)), 'Untrusted directory')
  const handle = await open(info.file, 'r')
  try {
    const stat = await handle.stat()
    requireValue(stat.isFile() && stat.nlink === 1 && stat.size >= info.size &&
      [stat.dev,stat.ino,stat.birthtimeMs].join(':') === info.identity, 'Session replaced')
    return handle
  } catch (error) { await handle.close(); throw error }
}
async function readHeader(info) {
  const handle = await openKnown(info)
  try {
    const bytes = Buffer.alloc(Math.min(headLimit,info.size))
    let n = 0
    while (n < bytes.length) {
      const read = await handle.read(bytes,n,Math.min(8192,bytes.length-n),n)
      if (!read.bytesRead) break
      const end = bytes.subarray(n,n+read.bytesRead).indexOf(10)
      if (end >= 0) return header(new TextDecoder('utf-8',{ fatal:true }).decode(bytes.subarray(0,n+end)))
      n += read.bytesRead
    }
    throw Error('Incomplete header')
  } finally { await handle.close() }
}
async function inventory(env, cache = new Map()) {
  const active = sessionsRoot(env)
  const files = [], next = new Map(), roots = [], scopes = new Map()
  let unreadable = 0
  async function index(file,kind) {
    try {
      const info = await fileInfo(file,kind)
      if (!info?.size) return
      const old = cache.get(file)
      const meta = stable(info,old) ? old.meta : await readHeader(info)
      const name = meta.dir.normalized
      if (!scopes.has(name)) scopes.set(name,scopeId(meta.dir,env))
      const item = { ...info, meta, key:scopes.get(name) }
      files.push(item)
      next.set(file,item)
    } catch { unreadable++ }
  }
  for (const [kind, folder] of [['active',active], ['archive',path.join(path.dirname(active),'archived_sessions')]]) {
    if (!await localTree(folder)) continue
    roots.push(kind)
    // Bound open files and header buffers on a cold scan. Completion order
    // cannot affect focus or attribution. The file list is sorted below.
    const batch = []
    for await (const file of walk(folder)) {
      batch.push(index(file,kind))
      if (batch.length === 8) { await Promise.all(batch); batch.length = 0 }
    }
    await Promise.all(batch)
  }
  // A repeated session ID in two unrelated workspaces is not a reliable
  // project identifier, even if one copy is newer than the other.
  const owners = new Map(), ambiguous = new Set()
  for (const file of files) {
    const id = file.meta.id
    if (owners.has(id) && owners.get(id) !== file.key) ambiguous.add(id)
    owners.set(id,file.key)
  }
  for (const file of files) file.ambiguous = ambiguous.has(file.meta.id)
  const thread = currentThread(env)
  const pinned = thread ? files.filter(f => !f.ambiguous && f.meta.id === thread &&
    path.basename(f.file).toLowerCase().endsWith('-'+thread+'.jsonl')) : []
  const threadKeys = new Set(pinned.map(f => f.key))
  const required = thread ? (threadKeys.size === 1 ? pinned[0].key : 'missing') : null
  files.sort((a,b) => b.mtimeMs - a.mtimeMs || a.file.localeCompare(b.file))
  return { files, next, unreadable, required, thread, roots }
}

// Only directory names, count and binding tokens leave this step. No event
// bodies are parsed for a session until the project has been explicitly chosen.
export async function discoverProjects({env = process.env, launch = null, multi = false} = {}) {
  const {files,required,unreadable} = await inventory(env)
  const hint = directoryOf(launch)
  const groups = new Map()
  for (const file of files) {
    if (!multi && required && required !== file.key) continue
    const dir = file.meta.dir
    const row = groups.get(file.key) ?? { key:file.key, directory:dir.display,
      suggested: required ? file.key === required : dir.normalized === hint?.normalized, files:0 }
    row.files++
    groups.set(file.key,row)
  }
  if ((!required || multi) && hint && await localTree(hint.display)) {
    const key = scopeId(hint,env)
    if (!groups.has(key)) groups.set(key,{ key, directory:hint.display,suggested:!required,files:0 })
  }
  const items = [...groups.values()].sort((a,b) => Number(b.suggested)-Number(a.suggested))
  return { items, pinned:Boolean(required), missingThread:required === 'missing', unreadable }
}
function checkedProject(grant,env) {
  const dir = directoryOf(grant?.directory)
  requireValue(dir && scopeId(dir,env) === grant.key,'Profile or project changed')
  return dir
}
function belongs(event, meta) {
  if (event?.type === 'turn_context') {
    const cwd = event.payload?.cwd
    requireValue(cwd == null || directoryOf(cwd)?.normalized === meta.dir.normalized, 'Changed working directory')
  }
  if (event?.type === 'token_usage_record' || event?.type === 'event_msg') {
    const thread = event.payload?.thread_id
    requireValue(thread == null || safeId(thread) === meta.id,'Foreign thread')
  }
}
async function* scopedLines(file, env, grant) {
  const dir = checkedProject(grant,env)
  const info = await fileInfo(file,'manual')
  requireValue(info && info.size <= maxLiveBytes && await localTree(path.dirname(file)), 'Local file required')
  const meta = await readHeader(info)
  requireValue(meta.dir.normalized === dir.normalized,'Wrong project')
  let first = true
  for await (const line of sessionLines(file)) {
    if (first) {
      const check = header(line)
      requireValue(check.id === meta.id && check.dir.normalized === dir.normalized,'Session changed')
      first = false
    } else {
      const event = JSON.parse(line)
      belongs(event,meta)
    }
    yield line
  }
  requireValue(stable(info,await fileInfo(file,'manual')), 'Session changed')
}
export async function inspectProjectFile(input,env=process.env) {
  return inspectSession(scopedLines(input.path,env,input.project),false,{handoff:input.handoff === true,scope:env.FORKGAUGE_WINDOW})
}
export async function projectRecent(input,env=process.env) {
  checkedProject(input.project,env)
  const {files,required} = await inventory(env)
  const scope = env.FORKGAUGE_WINDOW
  requireValue(scope && (!required || required === input.project.key),'Scope changed')
  const found = files.filter(f => f.key === input.project.key && !f.ambiguous).slice(0,8).map(f => ({
    key:fingerprint([scope,f.file,f.identity].join('\0')),label:f.label,size:f.size,modified:Math.trunc(f.mtimeMs),file:f.file
  }))
  if (input.action === 'recent') return { pinned:false, project:true, items:found.map(({file,...item})=>item) }
  const match = found.find(f => f.key === input.key)
  requireValue(match,'List changed')
  return inspectProjectFile({...input,path:match.file},env)
}

function observe(state,meta,line) {
  if (!state.doctor) {
    const actual = header(line)
    requireValue(actual.dir.normalized === meta.dir.normalized && actual.id === meta.id,'Header changed')
  } else {
    const event = JSON.parse(line)
    belongs(event,meta)
    const p = event?.payload
    if (meta.interactive && event?.type === 'event_msg' && p?.type === 'user_message' &&
        typeof p.message === 'string' && (p.message.trim() || p.images?.length || p.local_images?.length || p.file_ids?.length) &&
        typeof event.timestamp === 'string' && /^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?(?:Z|[+-]\d\d:\d\d)$/.test(event.timestamp)) {
      const stamp = Date.parse(event.timestamp)
      if (Number.isSafeInteger(stamp) && stamp > 0 && stamp <= state.sampleTime)
        state.inputAt = Math.max(state.inputAt ?? 0,stamp)
    }
    if (event?.type === 'token_usage_record' || (event?.type === 'event_msg' && p?.type === 'token_count')) {
      if (typeof p?.response_id === 'string' && p.response_id) {
        const id = fingerprint(p.response_id)
        state.responses.add(id)
        const u = p.usage
        if (event.type === 'token_usage_record' && Number.isSafeInteger(u?.total_tokens))
          state.parts.set(id,[u.total_tokens,u.input_tokens,u.cached_input_tokens,u.output_tokens,u.reasoning_output_tokens])
      } else if (event.timestamp && p?.info?.total_token_usage) {
        const u = p.info.total_token_usage
        state.anonymous.add(fingerprint(JSON.stringify([event.timestamp,u.total_tokens,u.input_tokens,u.output_tokens])))
      }
    }
  }
  state.hash.update(line).update('\n')
}

async function analyze(info, env, previous, sampleTime) {
  requireValue(info.size <= maxLiveBytes,'Too large')
  const handle = await openKnown(info)
  try {
    const resume = previous && previous.info.file === info.file && previous.info.identity === info.identity &&
      previous.info.meta.id === info.meta.id && previous.info.key === info.key && previous.info.size < info.size &&
      previous.guard === await checkpoint(handle,previous.offset) &&
      previous.head === await checkpoint(handle,Math.min(previous.offset,1024))
    const state = resume ? previous : {offset:0,responses:new Set(),parts:new Map(),anonymous:new Set(),hash:createHash('sha256')}
    const start = state.offset
    state.sampleTime = sampleTime
    await append(handle,state,info.size,info.meta.id,line => observe(state,info.meta,line),env.FORKGAUGE_WINDOW)
    requireValue(state.doctor && stable(info,await fileInfo(info.file,info.detected)),'File changed')
    state.info = info
    state.head = await checkpoint(handle,Math.min(state.offset,1024))
    const pending = state.offset < info.size
    const session = projectSession(state.doctor, false, pending)
    const allIdentified = state.parts.size && state.responses.size === state.parts.size &&
      Array.from(state.parts.values()).reduce((n,part)=>n+part[0],0) === session.total
    const evidence = allIdentified ? fingerprint(JSON.stringify([session.status,session.total,
      Array.from(state.parts).sort((a,b)=>a[0].localeCompare(b[0]))])) : null
    const summary = { info, signature:state.hash.copy().digest('hex'), evidence, inputAt:state.inputAt ?? 0,
      identified:state.responses.size > 0, responses:state.responses.size ? state.responses : state.anonymous, pending,
      status:session.status,total:session.total,cached:session.cached,fresh:session.fresh,output:session.output,
      repeats:session.repeats,findings:session.found }
    const reading = { ...session, matchKey:state.doctor.matchKey, kind:'live', available:true, pending,
      detected:'project',label:info.label, size:info.size, mtimeMs:Math.trunc(info.mtimeMs),
      newSession:!resume,parsedBytes:info.size-start,capturedAt:new Date().toISOString() }
    return { state, summary, reading }
  } finally { await handle.close() }
}
function aggregate(files, cache, disputed = new Set()) {
  const groups = new Map()
  for (const f of files) {
    const group = groups.get(f.meta.id) ?? []
    group.push(f)
    groups.set(f.meta.id,group)
  }
  const excluded = new Set(), candidates = [], owners = new Map(), known = new Set()
  let duplicates = 0, blocked = 0
  for (const group of groups.values()) {
    const rows = group.map(f => cache.get(f.file))
    if (rows.some(row => !row || row.invalid || disputed.has(row))) { blocked++; continue }
    const signatures = new Set(rows.map(row => row.signature))
    const sameProof = rows[0].evidence && rows.every(row => row.evidence === rows[0].evidence)
    if ((signatures.size !== 1 && !sameProof) || (rows.length > 1 && rows.some(row => row.pending))) {
      blocked++
      continue
    }
    const row = rows.find(item => item.info.detected === 'active') ?? rows[0]
    duplicates += rows.length - 1
    if (row.pending || !['verified','single_source'].includes(row.status) || !Number.isSafeInteger(row.total)) {
      blocked++
      continue
    }
    // Only identical complete sets of stable response IDs and counters can
    // collapse across session boundaries. Partial overlaps stay unassigned.
    if (row.evidence && known.has(row.evidence)) { duplicates++; continue }
    if (row.evidence) known.add(row.evidence)
    candidates.push(row)
    for (const id of row.responses) {
      const other = owners.get(id)
      if (other) { excluded.add(other); excluded.add(row) }
      else owners.set(id,row)
    }
  }
  const eligible = candidates.filter(row => !excluded.has(row))
  const verified = eligible.filter(row => row.status === 'verified')
  const singles = eligible.filter(row => row.status === 'single_source')
  function sum(rows,key) {
    if (!rows.length || rows.some(row => !Number.isSafeInteger(row[key]))) return null
    const value = rows.reduce((s,row) => s+row[key],0)
    return Number.isSafeInteger(value) ? value : null
  }
  return { sessions:groups.size, duplicates, blocked:blocked + excluded.size,
    active:files.filter(f=>f.detected === 'active').length, archived:files.filter(f=>f.detected === 'archive').length,
    verified:verified.length,total:sum(verified,'total'),cached:sum(verified,'cached'), fresh:sum(verified,'fresh'),
    output:sum(verified,'output'), singles:singles.length, singleTotal:sum(singles,'total'),
    repeats:sum(eligible,'repeats'),findings:sum(eligible,'findings') }
}

// One inventory for all grants. Responses with conflicting project identities
// cannot be attributed by recency, even if the session IDs differ.
function conflicts(cache) {
  const owners = new Map(), shared = new Set(), disputed = new Set()
  for (const row of cache.values()) {
    if (!row.identified) continue
    for (const id of row.responses) {
      const prior = owners.get(id)
      if (!prior) owners.set(id,row.info.key)
      else if (prior !== row.info.key) shared.add(id)
    }
  }
  if (shared.size) for (const row of cache.values()) if (row.identified)
    for (const id of row.responses) if (shared.has(id)) { disputed.add(row); break }
  return disputed
}

function activity(files,cache,disputed) {
  const best = new Map(), seen = new Map(), unsafe = new Set()
  for (const info of files) {
    const row = cache.get(info.file)
    const id = info.meta.id
    if (!row || row.invalid || row.pending || disputed.has(row) ||
        ['inherited','discontinuous','conflict'].includes(row.status)) { unsafe.add(id); continue }
    const other = seen.get(id)
    if (other && row.signature !== other.signature && (!row.evidence || row.evidence !== other.evidence))
      unsafe.add(id)
    seen.set(id,row)
  }
  for (const info of files) {
    if (info.detected !== 'active' || unsafe.has(info.meta.id)) continue
    const row = cache.get(info.file)
    if (row.inputAt && row.inputAt > (best.get(info.key)?.inputAt ?? 0)) best.set(info.key,row)
  }
  return best
}

function choose(binding,required,launch,signals,previous) {
  const prior = previous ?? { key:binding.key,basis:'remembered',stamp:binding.stamp ?? 0 }
  const stamp = Array.from(signals.values()).reduce((max,row) => Math.max(max,row.inputAt),0)
  const high = Math.max(prior.stamp,stamp)
  if (required) return { key:required,basis:'thread',stamp:high }
  if (binding.pinned) return { key:binding.key,basis:'manual',stamp:high }
  if (!previous && launch) return { key:launch,basis:'launch',stamp:high }
  // A copied older log, a changed mtime, an archive or background output must
  // not take focus. An explicit tie requires a subsequent, distinct user turn.
  if (stamp <= prior.stamp || (previous && stamp < previous.sampleTime - 3000)) {
    return { key:prior.key,basis:prior.basis,stamp:high }
  }
  const candidates = [...signals.values()].filter(row => row.inputAt === stamp)
  return candidates.length === 1 ?
    { key:candidates[0].info.key,basis:previous ? 'input' : 'recent-input',stamp:high } :
    { key:prior.key,basis:'ambiguous',stamp:high }
}

// Retain one incremental doctor, scoped to the displayed session. Inactive
// sessions keep counters, timestamps and one-way receipt fingerprints only.
// Legacy single-directory callers continue to use the alpha.11 wire format.
export function createProjectMonitor(grant,{env=process.env, now=Date.now}={}) {
  let headers = new Map(), cache = new Map(), latest, previousExtras, lastValue, focus
  const multi = Array.isArray(grant?.projects)
  const reset = reason => {
    headers.clear()
    cache.clear()
    latest = previousExtras = lastValue = null
    return {kind:'live',available:false,reason,project:null}
  }
  async function poll({display=null,hold=false}={}) {
    try {
      const current = checkedProject(grant,env)
      const list = multi ? grant.projects : [grant]
      requireValue((grant.projects == null || multi) && list.length && list.length <= 128,'Invalid scope')
      const dirs = new Map(list.map(item => [item.key,checkedProject(item,env)]))
      requireValue(dirs.size === list.length && dirs.get(grant.key)?.normalized === current.normalized &&
        (!display || dirs.has(display)) && (grant.stamp == null || Number.isSafeInteger(grant.stamp) && grant.stamp >= 0),
        'Invalid binding')
      const {files,next,thread,required,unreadable,roots} = await inventory(env,headers)
      if (required && (!dirs.has(required) || grant.pinned && grant.key !== required))
        return reset('project-mismatch')
      let launch = null
      if (multi && grant.launch && !required && !grant.pinned) {
        const hint = directoryOf(grant.launch)
        launch = hint && scopeId(hint,env)
        if (!dirs.has(launch)) return reset('project-mismatch')
      }
      headers = next
      const timestamp = now()
      const matched = files.filter(f=>dirs.has(f.key))
      const fresh = new Map(), buckets = new Map(list.map(item=>[item.key,[]]))
      let parsedBytes = 0, recentResult, incoming
      const expected = required ?? (hold && display ? display : focus?.key ?? (grant.pinned ? grant.key : launch ?? grant.key))
      for (const info of matched) {
        buckets.get(info.key).push(info)
        if (info.ambiguous) continue
        const old = cache.get(info.file)
        if (stable(old?.info,info)) { fresh.set(info.file,old); continue }
        try {
          const sameFile = latest?.state.info.file === info.file
          const result = await analyze(info,env,sameFile ? latest.state : null,timestamp)
          parsedBytes += result.reading.parsedBytes
          fresh.set(info.file,result.summary)
          if (info.key === expected && (!thread || info.meta.id === thread) &&
              (!recentResult || (recentResult.summary.info.detected !== 'active' && info.detected === 'active') ||
               (multi && info.detected === 'active' && result.summary.inputAt > recentResult.summary.inputAt)))
            recentResult = result
          // A new user turn may change the destination of this very poll.
          // Keep just the leading candidate until all conflicts are known.
          // It can become the inspector without re-reading its entire file.
          if (multi && !hold && !thread && !grant.pinned && info.key !== expected &&
              info.detected === 'active' && result.summary.inputAt > (incoming?.summary.inputAt ?? 0))
            incoming = result
        } catch (error) {
          if (!error.code && stable(info,await fileInfo(info.file,info.detected)))
            fresh.set(info.file,{info,invalid:true})
        }
      }
      cache = fresh
      const disputed = dirs.size > 1 ? conflicts(cache) : new Set()
      const signals = multi ? activity(matched,cache,disputed) : new Map()
      focus = { ...choose(grant,required,launch,signals,focus),sampleTime:timestamp }
      const deferred = multi && hold && display && display !== focus.key
      if (deferred && required && display !== required) return reset('project-mismatch')
      const key = deferred ? display : focus.key
      const dir = dirs.get(key)
      const active = buckets.get(key)
      const safe = active.filter(f=>!f.ambiguous && !disputed.has(cache.get(f.file)))
      const target = thread ? safe.find(f=>f.meta.id === thread && f.detected === 'active') ??
        safe.find(f=>f.meta.id === thread) : signals.get(key)?.info ?? safe.find(f=>f.detected === 'active') ?? safe[0]
      let selected = null
      if (target && !cache.get(target.file)?.invalid) {
        if (recentResult?.summary.info.file === target.file) selected = recentResult
        else if (incoming?.summary.info.file === target.file) selected = incoming
        else if (latest?.summary === cache.get(target.file)) selected = latest
        else if (cache.has(target.file)) {
          // A switch to a previously summarized session rebuilds just its own
          // inspector. Never carry a draft or workflow from the prior project.
          selected = await analyze(target,env,null,timestamp)
          requireValue(selected.summary.signature === cache.get(target.file).signature,'Session changed')
          parsedBytes += selected.reading.parsedBytes
          cache.set(target.file,selected.summary)
        }
      }
      const sameSession = selected === latest && (!display || display === key)
      latest = selected
      if (!previousExtras || previousExtras.key !== key || timestamp < previousExtras.time ||
          timestamp - previousExtras.time >= 30000) {
        const harness = await harnessForProject(dir,env,timestamp,[...dirs.values()])
        const reports = await projectExports(dir)
        previousExtras = { key,time:timestamp,harness,...reports }
      }
      const totals = new Map([...buckets].map(([id,bucket])=>[id,aggregate(bucket,cache,disputed)]))
      const project = { ...totals.get(key),unreadable,roots,harness:previousExtras.harness,
        reports:previousExtras.reports,rejected:previousExtras.rejected }
      const scope = multi ? {
        selection:{key,basis:deferred ? 'deferred' : focus.basis,stamp:focus.stamp},
        portfolio:[...totals].map(([key,s])=>({ key,total:s.total,verified:s.verified,singleTotal:s.singleTotal,
          singles:s.singles,blocked:s.blocked,duplicates:s.duplicates }))
      } : {}
      const digest = fingerprint(JSON.stringify([key,project,scope]))
      const unchanged = sameSession && digest === lastValue
      lastValue = digest
      if (!selected) return {kind:'live',available:false,reason:target ? 'project-unreadable' : 'project-wait',
        unchanged,project,scannedBytes:parsedBytes,...scope}
      return { ...(sameSession ? {kind:'live',available:true,unchanged:true} : selected.reading),
        project,projectChanged:!unchanged,scannedBytes:parsedBytes,...scope }
    } catch { return reset('project-unavailable') }
  }
  return {poll}
}
