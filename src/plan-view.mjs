function short(plan) {
  const first = plan.strategy + (plan.scripts && plan.strategy !== 'local' ? '+local' : '')
  if (plan.strategy === 'mixed') return first + ' [' + plan.segments.map(s => s.mode + '@' + s.tasks[0]).join(', ') + ']'
  return first
}

export function renderPlan(report, lang) {
  const t = (en, zh) => lang === 'zh' ? zh : en
  const fmt = v => v.toLocaleString('en-US', { maximumFractionDigits: 3 })
  const timeFirst = report.inputs.objective === 'time'
  const statuses = {
    stable: t('Same schedule throughout the interval', '整个区间内选中同一安排'),
    conditional: t('Choice changes with cache weight', '选择随缓存权重变化'),
    unknown_weight: t('No cache weight supplied. Comparison only.', '缺少缓存权重，仅展示情景。'),
    infeasible: t('No feasible schedule under these limits', '当前约束下没有可行安排')
  }
  const out = [
    'ForkGauge  /  ' + t('Scenario, no actual model usage', '情景推演，无实际模型消耗'),
    statuses[report.status],
    t('Safe waves under declared constraints  ', '按已声明约束可分组  ') +
      report.waves.map(w => w.join(' + ')).join(' → '),
    t('Fixed policies  ·  projected tokens / time units / peak', '固定策略  ·  预计 tokens / 时间单位 / 单次峰值')
  ]
  for (const a of report.alternatives) {
    const detail = a.feasible ? [a.plan.projected_tokens, a.plan.time, a.plan.peak].map(fmt).join(' / ') : a.reason
    out.push('  ' + a.strategy.padEnd(11) + detail)
  }
  out.push('', t('Winning schedule by assumed weight of reused context (‰)',
    '按重复上下文的假设权重划分最优安排（千分数）'))
  for (const row of report.intervals.slice(0, 12)) {
    const label = (row.from + '–' + row.to).padEnd(11)
    if (!row.plan) { out.push('  ' + label + '—'); continue }
    out.push('  ' + label + short(row.plan) + '  ·  ' + row.score_units.map(fmt).join(' → ') +
      t(' units', ' 单位'))
    if (row.extra_units_to_tie_continue?.some(n => n !== 0))
      out.push(t('             Continue minus selection at both ends  ', '             区间两端，继续减去选中安排  ') +
        row.extra_units_to_tie_continue.map(fmt).join(' → '))
  }
  if (report.intervals.length > 12) out.push('  …  --json')
  const boundaries = report.boundaries.filter(c => c.required.length)
  if (boundaries.length) {
    out.push('', t('Decisions that must survive a cut', '切换前需要保留的决定'))
    for (const c of boundaries.slice(0, 6))
      out.push('  ' + c.before + ' ← ' + c.required.join(', ') + '  (' + fmt(c.required_tokens) + ')')
    if (boundaries.length > 6) out.push('  …  --json')
  }
  if (report.edges.some(e => e.reason !== 'declared')) {
    const e = report.edges.find(e => e.reason !== 'declared')
    out.push(t('Order constraint  ', '顺序约束  ') + e.from + ' → ' + e.to + '  ·  ' + e.reason + '  ·  ' + e.resources.join(', '))
  }
  out.push(timeFirst ? t('Time first. Weighted units break ties. See --json for all constraints.',
    '时间优先，同用时再比较加权单位。完整约束见 --json。') :
    t('Weighted units are hypothetical. Time breaks ties. See --json for all constraints.',
      '加权单位仅供比较，同分时优先用时更短的安排。完整约束见 --json。'))
  return out.join('\n')
}
