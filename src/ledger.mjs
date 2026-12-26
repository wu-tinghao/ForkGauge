import { requireValue } from './input.mjs'
import { exactKeys, label, list, natural, positive, sum } from './validate.mjs'

const statuses = new Set(['verified', 'single_source', 'unknown', 'incomplete', 'inherited', 'conflict', 'discontinuous'])
const usable = new Set(['verified', 'single_source'])

// A source denotes one immutable event stream. An ID is globally unique inside one ledger.
// Source+line catches two different identities claiming the same position. An ID links copied ranges.
export function ledger(ranges, onIdentity = () => {}) {
  requireValue(list(ranges, 10000) && ranges.length > 0, 'Expected at least one range.')
  const positions = new Map(), byId = new Map(), gaps = new Set()
  const observed = new Map()
  let events = 0
  for (const range of ranges) {
    requireValue(exactKeys(range, ['source', 'start', 'end', 'complete', 'requests']) &&
      label(range.source) && positive(range.start) && positive(range.end) && range.end >= range.start &&
      typeof range.complete === 'boolean' && list(range.requests, 100000), 'Invalid range.')
    if (!observed.has(range.source)) observed.set(range.source, new Set())
    if (!range.complete) gaps.add([range.source, range.start, range.end].join('/'))
    for (const item of range.requests) {
      requireValue(exactKeys(item, ['line', 'id', 'tokens', 'status']) && positive(item.line) &&
        item.line >= range.start && item.line <= range.end && (item.id === null || label(item.id)) &&
        (item.tokens === null || natural(item.tokens)) && statuses.has(item.status), 'Invalid request in range.')
      events++
      observed.get(range.source).add(item.line)
      const position = range.source + '/' + item.line
      const key = item.id === null ? 'line/' + position : 'id/' + item.id
      onIdentity(key)
      onIdentity('pos/' + position)
      if (!byId.has(key)) byId.set(key, { tokens: new Set(), uncertain: false, conflict: false, single: false })
      const group = byId.get(key)
      if (item.tokens !== null) group.tokens.add(item.tokens)
      if (item.id === null || !usable.has(item.status) || item.tokens === null) group.uncertain = true
      if (item.status === 'single_source') group.single = true
      if (item.status === 'conflict') group.conflict = true
      if (positions.has(position) && positions.get(position) !== key) {
        group.conflict = true
        byId.get(positions.get(position)).conflict = true
      }
      positions.set(position, key)
    }
  }

  // A declared complete interval cannot omit a request visible in an overlapping interval.
  const sorted = new Map([...observed].map(([source, lines]) => [source, [...lines].sort((a, b) => a - b)]))
  for (const range of ranges) {
    if (!range.complete) continue
    const lines = sorted.get(range.source)
    const lower = value => {
      let lo = 0, hi = lines.length
      while (lo < hi) {
        const mid = Math.floor((lo + hi) / 2)
        if (lines[mid] < value) lo = mid + 1
        else hi = mid
      }
      return lo
    }
    if (lower(range.end + 1) - lower(range.start) !== new Set(range.requests.map(r => r.line)).size)
      gaps.add([range.source, range.start, range.end].join('/'))
  }
  const amounts = []
  let conflicts = 0, singleSource = 0
  for (const group of byId.values()) {
    if (group.conflict || group.tokens.size > 1) conflicts++
    else if (!group.uncertain && group.tokens.size === 1) {
      amounts.push(group.tokens.values().next().value)
      if (group.single) singleSource++
    }
  }
  const pending = byId.size - amounts.length
  const known = sum(amounts)
  return {
    schema: 'forkgauge.ledger/1', events, identities: byId.size, duplicates: events - byId.size,
    confirmed: amounts.length, single_source: singleSource, conflicts, pending, gaps: gaps.size,
    known_tokens: known, total_tokens: pending || gaps.size ? null : known,
    estimated_cost: null, subscription_debit: null
  }
}

export function reconcileRanges(document) {
  requireValue(exactKeys(document, ['schema', 'ranges']) && document.schema === 'forkgauge.ranges/1',
    'Expected forkgauge.ranges/1.')
  return ledger(document.ranges)
}

export function renderLedger(report, lang) {
  const t = (en, zh) => lang === 'zh' ? zh : en
  return [
    'ForkGauge  /  ' + t('Request ledger', '请求去重'),
    t('Confirmed requests ', '已确认请求 ') + report.confirmed +
      t('  ·  duplicates ', '  ·  重复 ') + report.duplicates + t('  ·  pending ', '  ·  未决 ') + report.pending +
      t('  ·  conflicting ', '  ·  其中冲突 ') + report.conflicts + t('  ·  incomplete ranges ', '  ·  不完整区间 ') + report.gaps,
    t('Known tokens ', '已知 tokens ') + report.known_tokens + t('  ·  total ', '  ·  完整总量 ') + (report.total_tokens ?? '?'),
    t('Single-source requests ', '单一来源请求 ') + report.single_source +
      t('  ·  spend and subscription debits unknown', '  ·  费用与订阅扣减未知')
  ].join('\n')
}
