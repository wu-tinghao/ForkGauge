import path from 'node:path'
import { createAnalysis } from '../usage.mjs'
import { createInspector } from './inspector.mjs'

const copy = {
  'same-read': {
    en: ['The same read returned identical nonempty output twice or more.',
      'Output bytes do not measure model input, cache billing, or savings.',
      'An independent review may need a fresh read.',
      'Keep one line reference. On the next pass read only the changed range.'],
    zh: ['同范围读取多次成功，返回的非空正文相同。',
      '可见输出字节不能换算为模型输入、缓存费用或节省量。',
      '独立验收有时需要重新读取。',
      '保留第一次的行号，下次先看差异，只读改动段。']
  },
  'same-failure': {
    en: ['At least three consecutive shell calls returned the same nonzero exit and output.',
      'Changes outside the recorded tools are invisible.',
      'A transient dependency may justify a bounded retry.',
      'Pause identical retries. Check one prerequisite, then retry with a specific change.'],
    zh: ['连续至少三次相同调用，退出码非零且输出相同。',
      '无法看到日志之外的环境变化。',
      '短暂的外部故障可能需要有限重试。',
      '暂停原样重试，先验证一个前置条件，再针对性修正。']
  },
  'large-output': {
    en: ['A shell result contains at least 8 KiB of visible output.',
      'The threshold is a review cue. Truncation may hide additional output.',
      'A full review can require a long result.',
      'Start with a count, matching lines or the last error. Expand only where needed.'],
    zh: ['一次命令返回至少 8 KiB 可见正文。',
      '阈值只用于提示复核，截断记录可能缺少其余输出。',
      '完整审查有时确实需要长输出。',
      '先取数量、匹配行或末尾错误，必要时再展开。']
  }
}

function finding(rule_id, evidence, language) {
  const [observation, limitations, alternative, action] = copy[rule_id][language]
  return { rule_id, rule_version: 1, evidence, observation, limitations, alternative, action }
}

function contextSummary({ window, points, compaction_markers }) {
  const visible = points.filter(p => p.input != null)
  const first = visible.at(0), last = visible.at(-1)
  const peak = visible.reduce((max, p) => !max || p.input > max.input ? p : max, null)
  const point = p => p ? { line: p.line, input: p.input } : null
  return { window, first: point(first), last: point(last), peak: point(peak),
    known_inputs: visible.length, points: points.length, compaction_markers }
}

// Raw event values stay inside the two projections. No session, command or file identifier is serialized.
export function createDoctor({ cwd = process.cwd(), paths = path, lang = 'en', onRound } = {}) {
  const inspector = createInspector()
  const analysis = createAnalysis({ paths, cwd, inspector, onRound })
  return { push: analysis.push,
    snapshot: (through = Infinity, pending = false) => reportFor(analysis.snapshot(through, pending), inspector.finish(), lang) }
}

export async function diagnose(lines, { through = Infinity, ...options } = {}) {
  const doctor = createDoctor(options)
  for await (const text of lines) if (doctor.push(text) === through) break
  return doctor.snapshot(through)
}

function reportFor(report, { coverage, repeats, failures, outputs }, lang) {
  const findings = [
    ...failures.sort((a, b) => b.attempts.length - a.attempts.length).map(e => finding('same-failure', e, lang)),
    ...repeats.sort((a, b) => b.bytes - a.bytes).map(e => finding('same-read', e, lang)),
    ...outputs.sort((a, b) => b.bytes - a.bytes).map(e => finding('large-output', e, lang))
  ]
  return {
    schema: 'forkgauge.doctor/1', lines: report.lines, malformed: report.malformed,
    measurement: report.measurement, tokens: report.tokens, uncached_input: report.uncached_input,
    cache_fraction: report.cache_fraction, estimated_cost: null, subscription_debit: null,
    issues: [...report.issues, ...report.sources.other_issues].sort((a, b) => a[0] - b[0]),
    context: contextSummary(report.context), coverage, findings, estimated_savings: null,
    open_task: report.open_task, tasks: report.tasks, provisional_total: report.provisional_total,
    round: report.round, peak_round: report.peak_round, divergence: report.divergence,
    observed_sources: { records: report.sources.record_total, counts: report.sources.count_total }
  }
}

export function renderDoctor(report, lang = 'en') {
  const t = (en, zh) => lang === 'zh' ? zh : en
  const n = v => v == null ? '?' : v.toLocaleString('en-US')
  const loc = list => list.slice(0, 4).map(pair => pair.map(x => 'L' + x).join('→')).join(' / ') +
    (list.length > 4 ? ' …' : '')
  const { tokens, measurement, context, coverage: c, findings, cache_fraction } = report
  const cache = cache_fraction == null ? '?' : (cache_fraction * 100).toFixed(1) + '%'
  const point = p => p ? n(p.input) + ' @L' + p.line : '?'
  const out = [
    'ForkGauge  /  ' + t('Session check', '会话体检') + '  ·  ' + measurement.status + '  ·  L1–' + report.lines,
    t('Tokens ', '总量 ') + n(tokens?.total_tokens) + t('  ·  uncached input ', '  ·  未缓存输入 ') +
      n(report.uncached_input) + t('  ·  cached share ', '  ·  输入缓存占比 ') + cache,
    t('Input, first → last ', '单次输入，首 → 末 ') + point(context.first) + ' → ' + point(context.last) +
      t('  ·  peak ', '  ·  峰值 ') + point(context.peak) +
      t('  ·  compaction markers ', '  ·  压缩标记 ') + n(context.compaction_markers.length)
  ]
  if (!tokens) out.push(t('Incomplete evidence. Attributable usage withheld.', '计量证据不足，暂不归属用量。'))
  if (measurement.status === 'single_source') out.push(t('Only one source. No cross-check.', '仅有单一来源，缺少交叉核对。'))
  if (report.malformed.length) out.push(t('Malformed lines ', '损坏行 ') + loc(report.malformed.map(l => [l])))
  if (report.issues.length) out.push(report.issues.slice(0, 3).map(([l, code]) => 'L' + l + ' ' + code).join(' · '))
  out.push('', t('Review cues ', '待核查 ') + n(findings.length))
  for (const [index, f] of findings.slice(0, 5).entries()) {
    const e = f.evidence
    const lines = e.pairs ?? e.attempts ?? [[e.call, e.result]]
    const size = e.bytes == null ? '' : ' · ' + n(e.bytes) + ' B'
    out.push((index + 1) + '. ' + f.observation + size,
      '   ' + loc(lines) + (e.file == null ? '' : ' · #' + e.file),
      '   ' + f.action + ' ' + f.alternative, '   ' + f.limitations)
  }
  if (!findings.length) out.push(t('No supported pattern was confirmed. Check coverage before drawing conclusions.',
    '未确认符合规则的问题。请结合下方覆盖情况判断。'))
  if (findings.length > 5) out.push(t('Showing five. Use --json for the full report.', '仅展示前五项，用 --json 查看全部。'))
  out.push('', t('Paired shell results ', '已匹配命令结果 ') + c.paired + '/' + c.shell_calls +
    t('  ·  recognized reads ', '  ·  识别读取 ') + c.reads +
    t('  ·  identical repeats ', '  ·  相同重复 ') + c.confirmed_pairs + ' (' + n(c.same_output_bytes) + ' B)',
    t('Possible rechecks ', '可能复核 ') + c.possible_rechecks +
    t('  ·  unconfirmed ', '  ·  未确认 ') + c.unconfirmed_pairs +
    t('  ·  changed results ', '  ·  内容变化 ') + c.changed_results,
    t('Local only. Bytes are not tokens. Spend and subscription debits are unknown.',
      '仅本地处理。字节和 tokens 分开统计，费用与订阅扣减未知。'))
  return out.join('\n')
}
