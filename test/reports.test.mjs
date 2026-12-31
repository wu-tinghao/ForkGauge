import test from 'node:test'
import assert from 'node:assert/strict'
import { fileURLToPath } from 'node:url'
import { projectReport } from '../src/connectors.mjs'
import { run } from '../src/workbench.mjs'
import { readDocument } from '../src/input.mjs'

const sources = ['agent-office', 'ccusage', 'ccam', 'codeburn', 'token-harness']
const example = name => fileURLToPath(new URL('../examples/' + name + '.json', import.meta.url))
const paths = sources.map(example)
const [office, daily, monitor, burn, harness] = await Promise.all(paths.map(readDocument))

test('one batch projects five reports without adding overlapping populations or subtracting filter savings', async () => {
  const summary = await run({ action: 'reports', paths })
  assert.deepEqual(Object.keys(summary), ['kind', 'reports'])
  assert.deepEqual(summary.reports.map(item => item.source), sources)
  assert.deepEqual(summary.reports.map(item => item.tokens ?? null), [2000, 2700, null, 2000, null])
  assert.equal(summary.reports[4].rows[0].amount, -35)
  for (const [index, file] of paths.entries())
    assert.deepEqual(await run({ action: 'document', path: file }), summary.reports[index])
  await assert.rejects(run({ action: 'reports', paths: [...paths, paths[0]] }))
  await assert.rejects(run({ action: 'reports', paths: [paths[0], paths[0]] }))
  await assert.rejects(run({ action: 'reports', paths: [paths[0], example('workflow')] }))
  await assert.rejects(run({ action: 'reports', paths: [] }))
})

test('Agent Office uses inclusive input and withholds partial costs and invalid ranges', () => {
  const projected = projectReport(office)
  assert.equal(projected.estimated, null)
  assert.equal(projected.unpriced, 1)
  const priced = structuredClone(office)
  for (const row of [...priced.rows, priced.total]) {
    row.known_price_calls = row.calls
    row.unknown_price_calls = 0
  }
  assert.equal(projectReport(priced).estimated, .012)
  assert.throws(() => projectReport({ ...office, start: '2025-02-31' }))
  assert.throws(() => projectReport({ ...office, end: '2025-01-01' }))
  assert.throws(() => projectReport({ ...office, rows: [] }))
  assert.throws(() => projectReport({ ...office, total: { ...office.total, calls: 50 } }))
})

test('ccusage adds cache once, ignores reasoning in output and rejects duplicates', () => {
  const data = structuredClone(daily)
  data.daily[0].reasoningOutputTokens = 20
  data.totals.reasoningOutputTokens = 20
  assert.deepEqual(projectReport(data).peak, { date: '2025-01-02', tokens: 2000 })
  assert.equal(projectReport(data).tokens, 2700)
  data.daily[1].date = data.daily[0].date
  assert.throws(() => projectReport(data))
  assert.throws(() => projectReport({ ...daily, totals: { ...daily.totals, totalTokens: 1 } }))
})

test('CCAM analytics retains only aggregate fields, no full backups or untrusted strings', () => {
  const data = { ...monitor, tool_usage: ['private-detail'], sessions_by_status: { 'private-name': 2 } }
  const projected = projectReport(data)
  assert.equal(projected.subagents, 2)
  assert.equal(projected.sessions, 2)
  assert.equal(projected.tokens, undefined)
  assert.throws(() => projectReport({ ...monitor, total_subagents: -1 }))
  assert.throws(() => projectReport({ events: [], sessions: [], token_usage: [] }))
  assert.throws(() => projectReport({ ...monitor, ...burn }))
  for (const report of [data, office, daily, burn, harness]) {
    assert.doesNotMatch(JSON.stringify(projectReport({ ...report, project: 'private-name' })), /private-|sample/)
  }
})
test('daily cross-checks group Office projects without forwarding raw source names', () => {
  const combined = structuredClone(office)
  combined.rows.push({ ...combined.rows[0], project: 'private-project' })
  for (const [key, value] of Object.entries(combined.total)) combined.total[key] = value * 2
  assert.deepEqual(projectReport(combined).byDay, { '2025-01-02': { tokens: 4000, cached: 2400 } })
  assert.deepEqual(projectReport(office).byDay['2025-01-02'], projectReport(daily).byDay['2025-01-02'])
  assert.equal(projectReport(office).byDay['2025-01-03'], undefined)
  assert.equal(projectReport(daily).byDay['2025-01-03'].tokens, 700)
  assert.doesNotMatch(JSON.stringify(projectReport(combined)), /private-project/)
})

test('inconsistent amounts, hidden raw backups and mislabeled units fail closed', () => {
  assert.throws(() => projectReport({ ...monitor, events: [] }))
  assert.throws(() => projectReport({ ...monitor, agents_by_status: { running: -1 } }))
  assert.throws(() => projectReport({ ...office, total: { ...office.total, estimated_cost_usd: 10 } }))
  assert.throws(() => projectReport({ ...daily, totals: { ...daily.totals, reasoningOutputTokens: 100 } }))
  assert.throws(() => projectReport({ ...burn, currency: ['USD'] }))
  assert.throws(() => projectReport({ ...harness, data: { ...harness.data, providers: [{ unit: 'tokens' }] } }))
})
