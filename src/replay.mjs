import { requireValue } from './input.mjs'
import { exactKeys, label, labels, list, natural, positive, sum } from './validate.mjs'
import { ledger } from './ledger.mjs'

const controlLabels = ['task', 'snapshot', 'model', 'effort', 'settings', 'environment', 'stop']
const controlKeys = [...controlLabels, 'checks', 'budget_tokens']
const strategies = new Set(['continue', 'compact', 'handoff', 'parallel', 'local', 'mixed'])
const direction = delta => delta > 0 ? 'lower' : delta < 0 ? 'higher' : 'equal'

function checkControls(controls) {
  requireValue(exactKeys(controls, controlKeys) && controlLabels.every(k => label(controls[k])) &&
    controls.stop === 'first-pass' && labels(controls.checks, 128) && controls.checks.length && positive(controls.budget_tokens),
  'Missing or invalid experiment controls.')
}

function evaluateRun(run, onIdentity) {
  requireValue(exactKeys(run, ['controls', 'attempts', 'closed']) && typeof run.closed === 'boolean' &&
    list(run.attempts, 128) && run.attempts.length, 'Expected run with attempts and closure flag.')
  checkControls(run.controls)
  let passed = false, incomplete = !run.closed
  const ranges = []
  const times = []
  for (const attempt of run.attempts) {
    requireValue(exactKeys(attempt, ['elapsed_ms', 'results', 'ranges']) &&
      (attempt.elapsed_ms === null || natural(attempt.elapsed_ms)) &&
      exactKeys(attempt.results, run.controls.checks) &&
      Object.values(attempt.results).every(v => typeof v === 'boolean' || v === null) &&
      list(attempt.ranges, 10000) && attempt.ranges.length, 'Invalid attempt or acceptance checks.')
    if (passed) incomplete = true // This protocol stops at the first passing attempt.
    passed = Object.values(attempt.results).every(v => v === true)
    if (Object.values(attempt.results).includes(null)) incomplete = true
    ranges.push(...attempt.ranges)
    times.push(attempt.elapsed_ms)
  }
  const usage = ledger(ranges, onIdentity)
  const withinBudget = usage.total_tokens === null ? null : usage.total_tokens <= run.controls.budget_tokens
  return { attempts: run.attempts.length, retries: run.attempts.length - 1,
    elapsed_ms: times.includes(null) ? null : sum(times), passed, within_budget: withinBudget,
    incomplete, usage }
}

function comparison(pair, position, register) {
  requireValue(exactKeys(pair, ['baseline', 'candidate']), 'Expected baseline and candidate.')
  const baseline = evaluateRun(pair.baseline, key => register(key, position, 'baseline'))
  const candidate = evaluateRun(pair.candidate, key => register(key, position, 'candidate'))
  const a = pair.baseline.controls, b = pair.candidate.controls
  const reasons = []
  if (controlLabels.some(k => a[k] !== b[k]) || a.budget_tokens !== b.budget_tokens ||
      a.checks.length !== b.checks.length || a.checks.some(k => !b.checks.includes(k))) reasons.push('control_mismatch')
  if (baseline.incomplete || candidate.incomplete) reasons.push('open_or_incomplete')
  if (!baseline.passed || !candidate.passed) reasons.push('acceptance_failed')
  if (baseline.within_budget === false || candidate.within_budget === false) reasons.push('budget_exceeded')
  if (baseline.usage.total_tokens === null || candidate.usage.total_tokens === null) reasons.push('usage_unresolved')
  return { position: position + 1, baseline, candidate, reasons }
}

export function replay(document) {
  requireValue(exactKeys(document, ['schema', 'provenance', 'baseline', 'candidate', 'pairs']) &&
    document.schema === 'forkgauge.experiment/1' && ['synthetic', 'user-reported'].includes(document.provenance) &&
    strategies.has(document.baseline) && strategies.has(document.candidate) && document.baseline !== document.candidate &&
    list(document.pairs, 512) && document.pairs.length, 'Expected paired forkgauge.experiment/1 data.')
  const owners = new Map(), reused = new Set()
  function register(key, position, arm) {
    const prior = owners.get(key)
    if (prior && (prior.position !== position || prior.arm !== arm)) {
      reused.add(position)
      reused.add(prior.position)
    } else owners.set(key, { position, arm })
  }
  const pairs = document.pairs.map((p, index) => comparison(p, index, register))
  for (const [i, pair] of pairs.entries()) {
    if (reused.has(i)) pair.reasons.push('reused_observation')
    const ok = pair.reasons.length === 0
    pair.token_difference = ok ? pair.baseline.usage.total_tokens - pair.candidate.usage.total_tokens : null
    pair.elapsed_difference_ms = ok && pair.baseline.elapsed_ms != null && pair.candidate.elapsed_ms != null
      ? pair.baseline.elapsed_ms - pair.candidate.elapsed_ms : null
    pair.outcome = ok ? direction(pair.token_difference) : 'withheld'
  }
  const valid = pairs.filter(p => !p.reasons.length)
  const all = valid.length === pairs.length
  const totals = arm => {
    const runs = pairs.map(p => p[arm])
    return {
      passed: runs.filter(r => r.passed).length, retries: sum(runs.map(r => r.retries)),
      tokens: all ? sum(runs.map(r => r.usage.total_tokens)) : null,
      elapsed_ms: all && runs.every(r => r.elapsed_ms !== null) ? sum(runs.map(r => r.elapsed_ms)) : null
    }
  }
  const baseline = totals('baseline'), candidate = totals('candidate')
  const delta = all ? baseline.tokens - candidate.tokens : null
  const outcome = all ? direction(delta) : 'withheld'
  const fragile = all && pairs.length > 1 ? pairs.filter(p => direction(delta - p.token_difference) !== outcome)
    .map(p => p.position) : null
  const counts = Object.fromEntries(['lower', 'equal', 'higher', 'withheld']
    .map(key => [key, pairs.filter(p => p.outcome === key).length]))
  return {
    schema: 'forkgauge.replay/1', provenance: document.provenance,
    strategies: [document.baseline, document.candidate], pairs,
    summary: { comparable: valid.length, counts, baseline, candidate, outcome, token_difference: delta,
      elapsed_difference_ms: baseline.elapsed_ms == null || candidate.elapsed_ms == null
        ? null : baseline.elapsed_ms - candidate.elapsed_ms,
      leave_one_out_changes: fragile, extra_tokens_to_tie: delta > 0 ? delta : null },
    estimated_cost: null, subscription_debit: null
  }
}

export function renderReplay(report, lang) {
  const t = (en, zh) => lang === 'zh' ? zh : en
  const s = report.summary
  const row = arm => [s[arm].tokens ?? '?', t('tokens', 'tokens'), '·',
    s[arm].passed + '/' + report.pairs.length, t('passed', '通过'), '·',
    s[arm].retries, t('retries', '重试'), '·', s[arm].elapsed_ms ?? '?', 'ms'].join(' ')
  const out = [
    'ForkGauge  /  ' + t('Matched runs', '配对对照') + '  ·  ' + report.provenance,
    report.strategies[0] + '   ' + row('baseline'), report.strategies[1] + '   ' + row('candidate'),
    t('Comparable ', '可比 ') + s.comparable + '/' + report.pairs.length +
      t('  ·  candidate token use ', '  ·  候选用量 ') + s.outcome +
      t('  ·  baseline minus candidate ', '  ·  基线减候选 ') + (s.token_difference ?? '?')
  ]
  for (const p of report.pairs.slice(0, 10))
    out.push('#' + p.position + '  ' + p.outcome + '  ' + (p.reasons.join(', ') || p.token_difference + ' tokens'))
  if (s.leave_one_out_changes?.length)
    out.push(t('Direction changes if one of these pairs is removed ', '单独移除下列任一组后结论变化 ') +
      s.leave_one_out_changes.join(', '))
  if (s.extra_tokens_to_tie != null)
    out.push(t('Additional candidate tokens that erase this difference ', '候选再增加这些 tokens 就会持平 ') +
      s.extra_tokens_to_tie)
  out.push(t('Descriptive only. The check outcomes and trial completeness come from the input.',
    '仅描述输入样本。验收结果与试验是否完整由输入提供。'))
  return out.join('\n')
}
