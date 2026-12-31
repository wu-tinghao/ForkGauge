// Read-only adapters for an explicitly selected project. Never execute a program
// from a discovered directory or use an unscoped report as a project total.
import path from 'node:path'
import { lstat, open } from 'node:fs/promises'
import { createHash } from 'node:crypto'
import { requireValue } from './input.mjs'
import { projectReport } from './connectors.mjs'

export const fingerprint = text => createHash('sha256').update(text).digest('hex')
export function directoryOf(value) {
  if (typeof value !== 'string' || !value || value.length > 4096 ||
      /[\x00-\x1f\x7f\u202a-\u202e\u2066-\u2069]/.test(value)) return null
  const plain = value.replace(/^\\\\\?\\(?=[a-z]:[\\/])/i, '')
  if (/^[\\/]{2}/.test(plain)) return null
  const win = /^[a-z]:[\\/]/i.test(plain)
  if (!win && (process.platform === 'win32' || !plain.startsWith('/'))) return null
  if (win && /[:*?"<>|]/.test(plain.slice(2))) return null
  const parts = plain.split(win ? /[\\/]/ : /\//)
  if (parts.some(s => s === '..' || s === '.' || (win && /[ .]$/.test(s)))) return null
  const api = win ? path.win32 : path.posix
  const display = api.normalize(plain).replace(/[\\/]$/, '')
  if (!display || (win && display.length <= 2)) return null
  return { display, normalized: win ? display.replaceAll('\\','/').toLowerCase() : display }
}

// Check ancestors too. An ordinary file below a junction is still outside the grant.
export async function localTree(folder) {
  const identity = directoryOf(folder)
  if (!identity || !path.isAbsolute(identity.display)) return false
  const root = path.parse(identity.display).root
  let current = root
  try {
    for (const name of identity.display.slice(root.length).split(path.sep)) {
      current = path.join(current, name)
      const info = await lstat(current)
      if (!info.isDirectory() || info.isSymbolicLink()) return false
    }
    return true
  } catch { return false }
}

async function readSmall(file, limit) {
  const before = await lstat(file)
  requireValue(before.isFile() && !before.isSymbolicLink() && before.nlink === 1 &&
    before.size > 0 && before.size <= limit, 'Unsupported input')
  const handle = await open(file, 'r')
  try {
    const info = await handle.stat()
    requireValue(info.dev === before.dev && info.ino === before.ino && info.size === before.size, 'Changed input')
    const bytes = Buffer.alloc(info.size)
    const read = await handle.read(bytes, 0, bytes.length, 0)
    const after = await handle.stat()
    requireValue(read.bytesRead === bytes.length && after.size === info.size && after.ctimeMs === info.ctimeMs, 'Changing input')
    return new TextDecoder('utf-8', { fatal: true }).decode(bytes)
  } finally { await handle.close() }
}

// Token Harness 0.1.36, normalized event schema 1. Reproduce only its public
// project-id convention. No salt creation, CLI, config lookup or global fallback.
export function harnessKey(project, salt) {
  requireValue(/^[0-9a-f]{32,}$/i.test(salt), 'No attribution')
  return 'p_' + fingerprint(salt + '\0' + project.normalized).slice(0,12)
}

const natural = value => Number.isSafeInteger(value) && value >= 0
function metric(row) {
  const m = row.measurement
  if (row.schemaVersion !== 1 || !m || !row.outcome || row.outcome.errorCode != null ||
      row.outcome.bypassReason != null || row.outcome.changed !== true ||
      !['exact-local','estimated-local'].includes(m.class)) return null
  const tokens = m.beforeTokens != null || m.afterTokens != null
  const [before, after] = tokens ? [m.beforeTokens, m.afterTokens] : [m.beforeChars, m.afterChars]
  if (!natural(before) || !natural(after)) return null
  return { field: (m.class === 'exact-local' ? 'exact' : 'estimate') + (tokens ? 'Tokens' : 'Chars'),
    delta: before - after }
}
function metricIdentities(row) {
  const ids = []
  if (typeof row.eventId === 'string' && row.eventId) ids.push('event:'+row.eventId)
  if (typeof row.source?.nativeEventId === 'string' && row.source.nativeEventId)
    ids.push('origin:'+JSON.stringify([row.provider?.id,row.source.nativeEventId]))
  return ids
}
export function harnessTotals(rows, key, now, foreignIds = new Set()) {
  const operations = new Map(), events = new Map()
  const result = { state: 'ready', operations: 0, skipped: 0, duplicates: 0,
    exactTokens: null, exactChars: null, estimateTokens: null, estimateChars: null }
  for (const row of rows) {
    const context = row?.context
    if (context?.projectId !== key) continue
    const time = Date.parse(row.timestamp)
    if (!Number.isFinite(time) || time > now || time < now - 7 * 86400000) continue
    const measurement = metric(row)
    if (!measurement) { result.skipped++; continue }
    const id = row.eventId
    if (typeof id !== 'string' || !id || typeof context.operationId !== 'string' || !context.operationId) {
      result.skipped++
      continue
    }
    const operation = JSON.stringify([context.harnessId,context.sessionId,context.operationId])
    const signature = JSON.stringify([operation,time,row.provider?.id,measurement.field,
      row.measurement.beforeChars,row.measurement.afterChars,row.measurement.beforeTokens,row.measurement.afterTokens])
    const ids = metricIdentities(row)
    if (ids.some(id=>foreignIds.has(id))) {
      operations.set(operation,null)
      continue
    }
    const previous = ids.map(k=>events.get(k)).filter(Boolean)
    for (const key of ids) if (!events.has(key)) events.set(key,{signature,operation})
    if (previous.length) {
      if (previous.every(prior=>prior.signature === signature)) { result.duplicates++; continue }
      for (const prior of previous) operations.set(prior.operation,null)
      operations.set(operation,null)
      continue
    }
    // Stacked providers may describe the same operation twice. Do not add the
    // stages or choose the most flattering estimate.
    operations.set(operation, operations.has(operation) ? null : measurement)
  }
  for (const value of operations.values()) {
    if (!value) { result.skipped++; continue }
    const sum = (result[value.field] ?? 0) + value.delta
    requireValue(Number.isSafeInteger(sum), 'Metric overflow')
    result[value.field] = sum
    result.operations++
  }
  return result
}
export async function harnessForProject(project, env, now = Date.now(), grants = [project]) {
  const local = directoryOf(env.LOCALAPPDATA)
  if (!local) return { state: 'absent' }
  const root = path.join(local.display, 'TokenHarness')
  const folder = path.join(root, 'metrics')
  if (!await localTree(folder)) return { state: 'absent' }
  let key, allowed
  try {
    const salt = (await readSmall(path.join(root,'attribution-salt'),1024)).trim()
    key = harnessKey(project,salt)
    allowed = new Set(grants.map(dir=>harnessKey(dir,salt)))
    requireValue(allowed.has(key) && allowed.size === grants.length,'Ambiguous attribution')
  }
  catch { return { state: 'unattributed' } }
  const months = new Set([now, now - 7*86400000].map(t => new Date(t).toISOString().slice(0,7)))
  const rows = [], foreignIds = new Set()
  let incomplete = false
  for (const month of months) {
    try {
      const text = await readSmall(path.join(folder, 'events-' + month + '.jsonl'), 16 * 1024 * 1024)
      for (const line of text.split('\n')) {
        if (!line.trim()) continue
        try {
          const row = JSON.parse(line)
          if (row?.context?.projectId === key) rows.push(row)
          else if (allowed.has(row?.context?.projectId)) {
            // Check only stable identities, never add another project's metrics.
            const at = Date.parse(row.timestamp)
            if (Number.isFinite(at) && at <= now && at >= now - 7*86400000)
              for (const id of metricIdentities(row)) foreignIds.add(id)
          }
        } catch { incomplete = true }
      }
    } catch (error) { if (error.code !== 'ENOENT') incomplete = true }
  }
  try { return { ...harnessTotals(rows, key, now, foreignIds), incomplete } }
  catch { return { state: 'invalid' } }
}

export const reportNames = ['agent-office','ccusage','ccam','codeburn','token-harness']
export async function projectExports(project) {
  // Only exact documented filenames. Location is not proof of the scope of a
  // report, even when a user put it in the project. Keep it outside all totals.
  const folder = path.join(project.display, '.forkgauge', 'reports')
  if (!await localTree(folder)) return { reports: [], rejected: 0 }
  const reports = []
  let rejected = 0
  for (const source of reportNames) {
    try {
      const report = projectReport(JSON.parse(await readSmall(path.join(folder, source + '.json'), 8 * 1024 * 1024)))
      requireValue(report.source === source, 'Wrong source')
      const fields = ['source','calls','currency','estimated','unpriced','sessions','subagents',
        'days','tokens','inflated','totalRows']
      reports.push(Object.fromEntries(fields.filter(k=>Object.hasOwn(report,k)).map(k=>[k,report[k]])))
    } catch (error) { if (error.code !== 'ENOENT') rejected++ }
  }
  return { reports, rejected }
}
