import { requireValue } from './input.mjs'
import { natural } from './validate.mjs'

export const modes = ['save', 'balanced', 'fast']
// UI heuristics, not fees, billing rules or empirically calibrated weights.
// The boundaries and their ordering are documented in docs/protocol.md.
export const thresholds = Object.freeze({ notice: 0.5, review: 0.8, fastReview: 0.9, cachedShare: 0.5 })
const states = ['verified', 'single_source', 'incomplete', 'unknown', 'conflict', 'discontinuous', 'inherited']

export function localScriptOption({ repeatedReads = 0, repeatedBytes = 0, status = 'unknown', lang = 'zh' } = {}) {
  requireValue(natural(repeatedReads) && natural(repeatedBytes) && states.includes(status),
    'Invalid script evidence')
  if (repeatedReads === 0) return null
  const say = (zh, en) => lang === 'zh' ? zh : en
  return {
    kind: 'local-script',
    decision: 'local',
    reason: say(
      '检测到 ' + repeatedReads + ' 次同范围且内容相同的成功读取。若这些读取只是计数、筛选或比对，可先用本地脚本或固定规则处理，再抽查原文。',
      'Detected ' + repeatedReads + ' repeated successful reads of the same range. If these steps only count, filter or diff, a local script may replace them before spot-checking the source.'),
    breakEven: say(
      '写脚本、维护和抽查的总开销必须小于省下的重复读取与人工核对；独立验收仍可能要求重新读取。',
      'Scripting, maintenance and spot-checking must cost less than the avoided repeated reads and manual review; independent acceptance may still require a fresh read.'),
    evidence: { repeatedReads, repeatedBytes }
  }
}

export function advise({ status, total = null, window = null, lastInput = null, mode = 'balanced',
  cacheFraction = null, compactions = 0, openTask = false, lang = 'zh' } = {}) {
  requireValue(states.includes(status) && modes.includes(mode) && natural(compactions) &&
    [total, lastInput, window].every(value => value === null || natural(value)) &&
    (cacheFraction === null || (Number.isFinite(cacheFraction) && cacheFraction >= 0 && cacheFraction <= 1)) &&
    typeof openTask === 'boolean', 'Invalid strategy evidence')
  const say = (zh, en) => lang === 'zh' ? zh : en
  const evidence = { status, total, window, lastInput, cacheFraction, compactions, openTask }
  const result = (decision, reason, breakEven = null) => ({ decision, mode, reason, breakEven, evidence })
  if (!['verified', 'single_source'].includes(status) || total === null) {
    const waiting = openTask && ['unknown', 'incomplete'].includes(status)
    return result('insufficient', waiting
      ? say('本轮仍在进行，等结束后核对用量。可先查看已确认的重复操作。', 'Work is in progress. Check the totals after the turn ends.')
      : say('用量暂时无法归属。请先核对两路记录和会话边界。', 'Check the two counters and the session boundaries before comparing strategies.'))
  }
  if (!window || lastInput === null) return result('continue',
    say('缺少窗口或请求输入记录。先保留当前会话，下一轮再评估。', 'Window or recent input missing. Keep this thread and check again later.'))
  const ratio = lastInput / window
  evidence.fillRatio = Number(ratio.toFixed(3))
  if (ratio > 1) return result('insufficient',
    say('最近输入超过报告窗口，先确认窗口和请求是否对应。', 'Recent input exceeds the recorded window. Check the measurement scope.'))
  if (ratio < thresholds.review) {
    if (mode === 'save') return result('continue',
      say('复用已有内容，下轮先取变更段和必要的验收结果。', 'Reuse existing material and request only changes and required checks.'))
    if (mode === 'fast') return result('continue',
      say('保留已知背景，先完成最近一项可验收的工作。', 'Keep the current context and finish the next checkable result.'))
    return result('continue', ratio >= thresholds.notice
      ? say('最近输入已达到窗口的一半。到自然停顿处记下进度，再核对下一次输入。', 'Recent input exceeds half the window. Save progress at the next boundary.')
      : say('暂未看到窗口压力，按原验收标准继续。', 'Little context pressure is visible. Keep the original acceptance checks.'))
  }
  if (cacheFraction === null) return result('insufficient',
    say('最近输入已接近窗口上限，缺少缓存数据。先保留关键决定，暂不选压缩或交接。', 'High recent input, missing cache data. Save decisions before choosing a transition.'))
  const suffix = openTask ? say('本轮仍在进行，先等本轮结束。', 'Wait for the current turn to end. ') : ''
  if (mode === 'fast' && ratio < thresholds.fastReview) return result('continue', suffix +
    say('优先完成临近的验收点。若下一步需大量输入，先保存进度。', 'Finish the imminent check first. Save progress before adding large inputs.'))
  if (cacheFraction >= thresholds.cachedShare) return result('compact', suffix +
    say('最近输入接近窗口上限。若后续仍需共享背景，先记录关键决定，再考虑压缩。压缩后缓存命中可能变化。',
      'Recent input is high. For shared context, save key decisions and consider compaction. Cache reuse may change.'),
    say('后续少读的输入须超过压缩、重读和复核的新增用量。历史缓存比例不能预测净收益。',
      'Avoided future input must exceed compaction, re-reading and review. A historical cache share cannot predict net savings.'))
  return result('handoff', suffix +
    say('最近输入接近窗口上限，历史缓存占比较低。仅在下一项相对独立、关键决定已有记录时考虑新会话。',
      'Recent input is high with limited past reuse. Consider a new thread only for separable work with recorded decisions.'),
    say('后续少带的上下文须超过交接、重读与返工用量。仍需大部分背景时继续原会话。',
      'Avoided context must exceed handoff, re-reading and rework. Continue if most context is still needed.'))
}

export function adviceFor(report, mode = 'balanced', lang = 'zh') {
  const sameReads = (report.findings ?? []).filter(item => item.rule_id === 'same-read')
  const repeatedReads = sameReads.reduce((sum, item) => sum + (item.evidence?.pairs?.length ?? 0), 0)
  const repeatedBytes = sameReads.reduce((sum, item) => sum + (item.evidence?.bytes ?? 0), 0)
  const answer = advise({ status: report.measurement.status, total: report.tokens?.total_tokens ?? null,
    window: report.context.window, lastInput: report.context.last?.input ?? null, cacheFraction: report.cache_fraction,
    compactions: report.context.compaction_markers.length, openTask: report.open_task, mode, lang })
  const script = localScriptOption({ repeatedReads, repeatedBytes, status: report.measurement.status, lang })
  if (script) answer.alternatives = { local: script }
  return answer
}

const decisionText = {
  continue: ['Continue current conversation', '继续当前会话'],
  compact: ['Consider compaction and continue', '考虑压缩后继续'],
  handoff: ['Consider a fresh handoff', '考虑新会话交接'],
  parallel: ['Consider parallel work', '考虑并行'],
  local: ['Consider a local script', '考虑本地脚本'],
  insufficient: ['Insufficient evidence', '证据不足']
}

export function renderAdvice(answer, lang = 'en') {
  const zh = lang === 'zh'
  const evidence = answer.evidence
  const percent = value => value == null ? '?' : (value * 100).toFixed(1) + '%'
  const lines = [
    'ForkGauge  /  ' + (zh ? '工作方式建议' : 'Work strategy') + '  ·  ' + evidence.status,
    (zh ? '决策  ' : 'Decision  ') + decisionText[answer.decision][zh ? 1 : 0],
    (zh ? '依据  ' : 'Reason  ') + answer.reason,
    (zh ? '回本条件  ' : 'Break-even  ') + (answer.breakEven ?? (zh ? '暂无可比较的方案' : 'not evaluated')),
    (zh ? '可见证据  ' : 'Evidence  ') +
      (zh ? '窗口 ' : 'Window ') + (evidence.window ?? '?') +
      (zh ? ' · 最近输入 ' : ' · recent input ') + (evidence.lastInput ?? '?') +
      (zh ? ' · 输入与窗口比 ' : ' · input vs window ') + percent(evidence.fillRatio) +
      (zh ? ' · 缓存占比 ' : ' · cache share ') + percent(evidence.cacheFraction) +
      (zh ? ' · 压缩标记 ' : ' · compaction markers ') + evidence.compactions +
      (evidence.openTask ? (zh ? ' · 任务进行中' : ' · task in progress') : '')
  ]
  const local = answer.alternatives?.local
  if (local) {
    lines.push('',
      (zh ? '备选  ' : 'Alternative  ') + decisionText.local[zh ? 1 : 0],
      (zh ? '依据  ' : 'Reason  ') + local.reason,
      (zh ? '回本条件  ' : 'Break-even  ') + local.breakEven)
  }
  return lines.join('\n')
}

