import path from 'node:path'
import { readFile, stat } from 'node:fs/promises'
import { execFile } from 'node:child_process'
import { promisify } from 'node:util'
import { fileURLToPath } from 'node:url'
import { natural, sum, record } from './validate.mjs'
import { readDocument, requireValue } from './input.mjs'

const execute = promisify(execFile)
const isolatedHome = fileURLToPath(new URL('../desktop/', import.meta.url))
const definitions = {
  codeburn: {
    release: '0.9.29', entry: 'dist/cli.js',
    args: ['report', '--provider', 'codex', '--period', 'today', '--format', 'json']
  },
  'token-harness': {
    release: '0.1.36', entry: 'token-harness.mjs',
    args: ['metrics', '--since', '7d', '--read-only', '--json']
  }
}

export async function installed(name) {
  requireValue(Object.hasOwn(definitions, name), 'Unsupported tool')
  const { release, entry } = definitions[name]
  const root = process.env.APPDATA
  if (process.platform !== 'win32' || !local(root)) return null
  const directory = path.join(root, 'npm', 'node_modules', name)
  try {
    const pkg = JSON.parse(await readFile(path.join(directory, 'package.json'), 'utf8'))
    if (pkg.name !== name || !/^\d+\.\d+\.\d+$/.test(pkg.version)) return null
    return { version: pkg.version, compatible: pkg.version === release && process.allowedNodeEnvironmentFlags.has('--allow-net'),
      directory, entry: path.join(directory, entry) }
  } catch { return null }
}

export async function inventory() {
  const entries = await Promise.all(Object.keys(definitions).map(async name => {
    const tool = await installed(name)
    return [name, tool ? { version: tool.version, compatible: tool.compatible } : null]
  }))
  return Object.fromEntries(entries)
}

export function projectCodeburn(report) {
  const data = report?.overview
  requireValue(data && natural(data.calls) && natural(data.sessions) && typeof report.periodKey === 'string' &&
    typeof report.currency === 'string' && /^[A-Z]{3}$/.test(report.currency) && Number.isFinite(data.cost) && data.cost >= 0 &&
    Array.isArray(report.unpricedModels), 'Expected a CodeBurn JSON report')
  const pieces = ['input', 'output', 'cacheRead', 'cacheWrite'].map(key => data.tokens?.[key])
  requireValue(pieces.every(natural), 'Missing CodeBurn breakdown')
  return { source: 'codeburn', calls: data.calls, sessions: data.sessions,
    tokens: sum(pieces), currency: report.currency, unpriced: report.unpricedModels.length,
    estimated: data.calls && !report.unpricedModels.length ? data.cost : null }
}

export function projectHarness(report) {
  const data = report?.data
  requireValue(report?.schemaVersion === 1 && report.status === 'ok' && report.exitCode === 0 &&
    ['metrics', 'savings'].includes(report.command) && data &&
    natural(data.errors) && natural(data.inflatedOperations ?? data.inflated), 'Expected Token Harness JSON')
  const rows = report.command === 'metrics' ? data.providers : data.rows
  requireValue(Array.isArray(rows), 'Missing provider rows')
  const entries = []
  for (const row of rows) {
    requireValue(record(row), 'Invalid provider')
    if (row.class === 'counterfactual' || row.operations === 0) continue
    requireValue(natural(row.operations) && Number.isSafeInteger(row.saved) &&
      ['chars', 'characters', 'tokens'].includes(row.unit), 'Unknown measurement')
    const provider = ['rtk', 'harnesstrim'].includes(row.providerId) ? row.providerId : '其他来源'
    const observed = row.class === 'exact-local' || row.measurement === 'Measured local output'
    entries.push({ provider, amount: row.saved, unit: row.unit === 'tokens' ? 'tokens' : 'characters',
      operations: row.operations, observed })
  }
  return { source: 'token-harness', errors: data.errors, inflated: data.inflatedOperations ?? data.inflated,
    rows: entries.slice(0, 12), totalRows: entries.length }
}

function day(value) {
  requireValue(typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value) &&
    Number.isFinite(Date.parse(value)) && new Date(value).toISOString().slice(0, 10) === value, 'Invalid day')
  return value
}

function checkedTotals(rows, totals, keys) {
  requireValue(record(totals) && Array.isArray(rows) && rows.every(record), 'Missing report rows')
  for (const key of keys) {
    requireValue(natural(totals[key]) && totals[key] === sum(rows.map(row => row[key])), 'Report total mismatch')
  }
}

function dailyTotals(rows, dateKey, totalKey, cacheKey) {
  const byDay = new Map()
  for (const row of rows) {
    const date = row[dateKey]
    const current = byDay.get(date) ?? { tokens: 0, cached: 0 }
    current.tokens = sum([current.tokens, row[totalKey]])
    current.cached = sum([current.cached, row[cacheKey]])
    byDay.set(date, current)
  }
  return Object.fromEntries(byDay)
}

function projectOffice(report) {
  const { rows, total } = report
  const start = day(report.start), end = day(report.end)
  requireValue(start <= end, 'Invalid range')
  checkedTotals(rows, total, ['calls', 'input_tokens', 'cached_input_tokens', 'output_tokens', 'total_tokens',
    'known_price_calls', 'unknown_price_calls'])
  for (const row of rows) {
    const date = day(row.day)
    requireValue(Number.isFinite(row.estimated_cost_usd) && row.estimated_cost_usd >= 0 &&
      date >= start && date <= end && row.cached_input_tokens <= row.input_tokens &&
      row.calls === sum([row.known_price_calls, row.unknown_price_calls]) &&
      row.total_tokens === sum([row.input_tokens, row.output_tokens]), 'Inconsistent Agent Office row')
  }
  const price = total.estimated_cost_usd
  const estimated = rows.reduce((amount, row) => amount + row.estimated_cost_usd, 0)
  const tolerance = (rows.length + 1) * (0.00000000005 + Number.EPSILON * Math.max(1, price))
  requireValue(Number.isFinite(price) && price >= 0 && Number.isFinite(estimated) &&
    Math.abs(estimated - price) <= tolerance, 'Missing or inconsistent cost estimate')
  return { source: 'agent-office', start, end, calls: total.calls, tokens: total.total_tokens,
    byDay: dailyTotals(rows, 'day', 'total_tokens', 'cached_input_tokens'),
    cached: total.cached_input_tokens, unpriced: total.unknown_price_calls, currency: 'USD',
    estimated: total.calls && !total.unknown_price_calls ? price : null }
}

function projectDaily(report) {
  const { daily, totals } = report
  const fields = ['inputTokens', 'cacheReadTokens', 'cacheCreationTokens', 'outputTokens']
  checkedTotals(daily, totals, [...fields, 'totalTokens'])
  if (Object.hasOwn(totals, 'reasoningOutputTokens')) checkedTotals(daily, totals, ['reasoningOutputTokens'])
  const days = new Set()
  let peak = null
  for (const row of daily) {
    const date = day(row.date)
    requireValue(!days.has(date) && row.totalTokens === sum(fields.map(key => row[key])) &&
      natural(row.reasoningOutputTokens) && row.reasoningOutputTokens <= row.outputTokens, 'Inconsistent ccusage row')
    days.add(date)
    if (!peak || peak.tokens < row.totalTokens || (peak.tokens === row.totalTokens && peak.date > date))
      peak = { date, tokens: row.totalTokens }
  }
  const ordered = [...days].sort()
  return { source: 'ccusage', start: ordered.at(0) ?? null, end: ordered.at(-1) ?? null,
    byDay: dailyTotals(daily, 'date', 'totalTokens', 'cacheReadTokens'),
    days: days.size, tokens: totals.totalTokens, cached: totals.cacheReadTokens, peak }
}

function projectMonitor(report) {
  requireValue(!['events', 'sessions', 'token_usage', 'backups', 'messages'].some(key => Object.hasOwn(report, key)),
    'Import analytics only')
  const counters = report.tokens
  requireValue(record(counters) && ['total_input', 'total_output', 'total_cache_read', 'total_cache_write']
    .every(key => natural(counters[key])) && natural(report.total_subagents) && record(report.sessions_by_status)
    && record(report.agents_by_status) && Array.isArray(report.daily_sessions), 'Expected CCAM analytics')
  sum(Object.values(report.agents_by_status))
  return { source: 'ccam', sessions: sum(Object.values(report.sessions_by_status)),
    subagents: report.total_subagents, input: counters.total_input, output: counters.total_output,
    cacheRead: counters.total_cache_read, cacheWrite: counters.total_cache_write }
}

export function projectReport(report) {
  requireValue(record(report), 'Unsupported report')
  const matches = [
    [report.periodKey !== undefined && report.overview, projectCodeburn],
    [report.schemaVersion === 1 && report.command, projectHarness],
    [report.rows && report.total && report.start && report.end, projectOffice],
    [report.daily && report.totals, projectDaily],
    [report.tokens && report.sessions_by_status, projectMonitor]
  ].filter(([match]) => match)
  requireValue(matches.length === 1, 'Unknown or ambiguous report')
  return matches[0][1](report)
}

export async function importReports(files) {
  requireValue(Array.isArray(files) && files.length > 0 && files.length <= 5, 'Select one to five reports')
  const reports = []
  for (const file of files) {
    const report = projectReport(await readDocument(file))
    requireValue(!reports.some(item => item.source === report.source), 'Choose a single report per source')
    reports.push(report)
  }
  return { kind: 'reports', reports }
}

const local = value => typeof value === 'string' && /^[A-Za-z]:[\\/]/.test(value) && !value.includes('*')

export async function query(name, folders = {}) {
  const tool = await installed(name)
  requireValue(tool?.compatible, 'Use a supported version or import JSON')
  const burn = name === 'codeburn'
  const source = burn ? folders.codex ?? process.env.CODEX_HOME ?? path.join(process.env.USERPROFILE, '.codex')
    : folders.local ?? process.env.LOCALAPPDATA
  requireValue(local(source), 'Local directory required')
  const roots = burn ? ['sessions', 'archived_sessions'].map(folder => path.join(source, folder))
    : [path.join(source, 'TokenHarness', 'metrics')]
  const readable = []
  for (const root of roots) {
    try {
      if ((await stat(root)).isDirectory()) readable.push(root)
    } catch (error) {
      if (error.code !== 'ENOENT') throw error
    }
  }
  if (!readable.length) return { source: name, missing: true }
  const grants = [tool.directory, isolatedHome, ...readable].map(root => '--allow-fs-read=' + root)
  const env = {
    SystemRoot: process.env.SystemRoot, HOME: isolatedHome, USERPROFILE: isolatedHome, APPDATA: isolatedHome,
    LOCALAPPDATA: burn ? isolatedHome : source, CODEX_HOME: burn ? source : isolatedHome,
    CODEBURN_WSL: 'off', CODEBURN_FX_NO_FETCH: '1', CODEBURN_PRICING_SNAPSHOT_ONLY: '1',
    CODEBURN_SUPPRESS_CACHE_WRITES: '1', CODEBURN_PARSE_WORKERS: '0', NO_COLOR: '1'
  }
  const { stdout, stderr } = await execute(process.execPath,
    ['--permission', ...grants, '--import=./limited-fs.mjs', tool.entry, ...definitions[name].args],
    { cwd: isolatedHome, env, windowsHide: true, timeout: 60000, maxBuffer: 16 * 1024 * 1024 })
  const report = JSON.parse(stdout.replace(/^\uFEFF/, ''))
  requireValue(burn ? report.periodKey === 'today' : report.data?.scope === 'all-projects', 'Unexpected scope')
  const result = burn ? projectCodeburn(report) : projectHarness(report)
  return { ...result, warnings: Boolean(stderr.trim()), captured: new Date().toISOString() }
}
