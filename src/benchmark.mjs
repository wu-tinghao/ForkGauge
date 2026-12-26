import { solve } from './solver.mjs'
import { execute, workloads } from './workloads.mjs'
import { checkOptimum } from './oracle.mjs'

export function benchmark() {
  const cases = workloads().map(fixture => {
    const result = solve(fixture.flow)
    const oracle = checkOptimum(fixture.flow, result)
    const checks = [], omissions = []
    function grade(plan, source) {
      checks.push({ source, ...execute(fixture, plan) })
      for (const [index, segment] of plan.segments.entries()) {
        for (const id of segment.packet) {
          if (fixture.flow.resources[id].kind !== 'decision') continue
          const outcome = execute(fixture, plan, { index, id })
          omissions.push({ source, segment: index + 1, id, caught: outcome.reason === 'missing_input' })
        }
      }
    }
    for (const a of result.alternatives) if (a.feasible) grade(a.plan, a.strategy)
    for (const row of result.intervals) if (row.plan) grade(row.plan, 'interval-' + row.from)
    const expected = fixture.status === result.status && fixture.expected === (result.recommendation?.strategy ?? null)
    const passed = expected && !oracle.mismatches && checks.every(c => c.passed) &&
      (checks.length > 0 || fixture.status === 'infeasible')
    return {
      id: fixture.id, passed, status: result.status, expected_status: fixture.status,
      expected_strategy: fixture.expected, oracle, checks, omissions,
      intervals: result.intervals.map(r => ({ from: r.from, to: r.to,
        strategy: r.plan?.strategy ?? null, segments: r.plan?.segments ?? [] }))
    }
  })
  const omitted = cases.flatMap(c => c.omissions)
  const summary = {
    cases: cases.length, passed: cases.filter(c => c.passed).length,
    artifact_checks: cases.reduce((n, c) => n + c.checks.length, 0),
    artifact_failures: cases.reduce((n, c) => n + c.checks.filter(v => !v.passed).length, 0),
    weights_checked: cases.reduce((n, c) => n + c.oracle.weights_checked, 0),
    mismatches: cases.reduce((n, c) => n + c.oracle.mismatches, 0),
    omissions: omitted.length, omissions_caught: omitted.filter(m => m.caught).length
  }
  // One omission can be masked by another later transfer. Report it, never award fabricated failures.
  return { schema: 'forkgauge.benchmark/1', provenance: 'synthetic', suite: 'workflow-v1',
    ok: summary.passed === summary.cases && summary.omissions_caught > 0,
    summary, cases, actual_model_calls: 0, measured_model_savings: null }
}

export function renderBenchmark(report, lang) {
  const t = (en, zh) => lang === 'zh' ? zh : en
  const s = report.summary
  const lines = [
    'ForkGauge  /  ' + t('Workflow benchmark', '工作策略基准') + '  ·  ' + report.suite,
    t('Synthetic list transformations. No model calls. Projected costs only.',
      '合成数据，在内存中执行列表变换。模型调用为零，消耗均为情景估算。'),
    '',
    ...report.cases.map(c => (c.passed ? '✓ ' : '× ') + c.id.padEnd(19) + c.status.padEnd(17) +
      c.intervals.map(r => r.strategy ? r.strategy + ' ' + r.from + '–' + r.to : '—').join('  |  ')),
    '',
    t('Cases passed ', '任务通过 ') + s.passed + '/' + s.cases +
      t('  ·  artifact checks ', '  ·  产物验收 ') + s.artifact_checks +
      t('  ·  failures ', '  ·  失败 ') + s.artifact_failures,
    t('Weights checked against enumeration ', '与穷举对照的权重点 ') + s.weights_checked +
      t('  ·  differences ', '  ·  差异 ') + s.mismatches,
    t('Dropped decisions that broke execution ', '去掉决定后执行失败 ') + s.omissions_caught + '/' + s.omissions,
    t('Intervals use thousandths. Synthetic correctness does not establish real-world savings.',
      '权重区间按千分数表示。合成任务通过，真实节省仍待验证。')
  ]
  return lines.join('\n')
}
