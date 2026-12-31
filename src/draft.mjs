import { diagnose } from './doctor.mjs'
import { natural, positive } from './validate.mjs'

// Observed turns are not proven tasks. Only the counter projection is retained,
// never the session path, user messages, call IDs, tool arguments or tool text.
const schema = 'forkgauge.draft/1'
const unit = n => natural(n) && n <= 1_000_000 ? n : null
const reasons = {
  measurement: ['需要完整、可对齐的两路用量。', 'Both usage sources must reconcile.'],
  boundaries: ['轮次未闭合、已中断或有重叠。', 'Turn boundaries are incomplete, aborted or ambiguous.'],
  coverage: ['用量无法逐轮完整归属。', 'Not all measured usage can be attributed to turns.'],
  transition: ['含压缩或协作边界，不能假定是连续单会话。', 'Compaction or delegation breaks the serial context assumption.'],
  size: ['单份草稿最多 48 轮，不能静默裁剪。', 'The draft limit is 48 turns. No turns were silently dropped.']
}

export function createFlowDraft() {
  const rows = []
  function onRound(row) {
    if (rows.length < 49) rows.push(row)
  }
  function finish(report) {
    const { tasks, context, measurement, tokens } = report
    const reject = reason => ({ schema, status: 'blocked', reason, workflow: null, observations: [] })
    if (tasks.open || tasks.aborted || tasks.uncertain || tasks.started !== tasks.completed) return reject('boundaries')
    if (measurement.status !== 'verified' || report.malformed.length || !tokens) return reject('measurement')
    if (context.compaction_markers.length || tasks.collaborationHits) return reject('transition')
    if (tasks.completed > 48) return reject('size')
    if (!rows.length || rows.length !== tasks.completed || rows.some((row, i) =>
      row.turn !== i+1 || !positive(row.requests) || !positive(row.total) ||
      (i > 0 && row.from <= rows[i-1].to)) ||
      rows.reduce((sum, row) => sum + row.total, 0) !== tokens.total_tokens ||
      rows.reduce((sum, row) => sum + row.requests, 0) !== context.points) return reject('coverage')

    // A serial replay scenario, not a claim that all of the preceding input
    // survives. For a single request, I[i] = I[i-1] + O[i-1] + new[i].
    // If a turn aggregates multiple requests, do not sum contexts as new text.
    let continuous = true
    const observations = []
    const missing = ['packet_limit', 'fees.compact.tokens', 'fees.compact.time',
      'fees.handoff.tokens', 'fees.handoff.time', 'fees.merge.tokens', 'fees.merge.time']
    const window = positive(context.window) && context.window <= 100_000_000 ? context.window : null
    if (window === null) missing.push('window')
    const nodes = rows.map((row, i) => {
      const id = 'step-' + row.turn
      const previous = rows[i - 1]
      const known = natural(row.input) && natural(row.output) && row.input + row.output === row.total
      const retained = previous ? previous.total : 0
      continuous = continuous && known && row.requests === 1 && row.input >= retained &&
        (window === null || row.total <= window)
      const prompt = continuous ? unit(row.input - retained) : null
      const time = positive(row.duration_ms) ? unit(row.duration_ms) : null
      const output = unit(row.output)
      for (const [key, value] of Object.entries({ prompt, output, time }))
        if (value == null) missing.push('tasks[' + i + '].' + key)
      observations.push({ ...row, id, prompt_basis: prompt == null ? 'unknown' :
        (i === 0 ? 'first_input_as_fresh' : 'full_retention_scenario') })
      return { id, after: previous ? ['step-' + previous.turn] : [], read: [], write: [],
        prompt, output, time, local: null }
    })
    let serial = null
    if (nodes.length > 1 && nodes.every(t => t.prompt !== null && t.output !== null)) {
      const trial = { fresh:0, carried:0, generated:0, total:0 }
      let contextSize = 0
      for (const t of nodes) {
        trial.carried += contextSize
        trial.fresh += t.prompt
        trial.generated += t.output
        contextSize += t.prompt + t.output
        trial.total += contextSize
      }
      if (trial.total !== tokens.total_tokens) return reject('coverage')
      serial = trial
    }
    return {
      schema, status: 'review_required', reason: null, observations, missing, serial,
      assumptions: ['one_turn_per_task', 'serial_order_only', 'no_resource_inference',
        'first_input_as_fresh', 'full_retention_until_gap', 'time_in_ms', 'cache_weight_unknown'],
      workflow: { schema: 'forkgauge.flow/1', resources: {}, initial: [], history: 0, window,
        packet_limit: null, cache_weight: null, slots: 1,
        fees: Object.fromEntries(['compact','handoff','merge'].map(mode => [mode, {tokens: null, time: null}])),
        tasks: nodes }
    }
  }
  return { onRound, finish }
}

export async function draftSession(lines, options = {}) {
  const collector = createFlowDraft()
  return collector.finish(await diagnose(lines, { ...options, onRound: collector.onRound }))
}

export function renderDraft(draft, lang = 'en') {
  const zh = lang === 'zh'
  if (!draft.workflow) return (zh ? '暂不生成工作流草稿。' : 'Draft withheld. ') + reasons[draft.reason][zh ? 0 : 1]
  return [
    zh ? '已核对的轮次，待确认的工作流草稿' : 'Reconciled turns, workflow draft for review',
    ...draft.observations.map(r => r.id + '  L' + r.from + '–' + r.to +
      (zh ? '  请求 ' : '  requests ') + r.requests + (zh ? '  总量 ' : '  total ') + r.total),
    zh ? '每轮暂作一项，按原序串行。未识别资源与真实依赖。用时为毫秒。' :
      'One task per turn in serial order. No inferred resources or dependencies. Time in ms.',
    zh ? '假设第一轮输入全新，后续完整保留上轮输入与输出。无法拆分时 prompt 留空。' :
      'Assume first input is new and each prior input and output survives. Unresolved prompts stay null.',
    ...(draft.serial ? [zh ?
      '该假设下新增输入 ' + draft.serial.fresh + '，沿用上下文 ' + draft.serial.carried + '，输出 ' +
        draft.serial.generated + '，回放合计 ' + draft.serial.total + '。沿用量不能直接算作节省。' :
      'Under full retention, new input ' + draft.serial.fresh + ', carried ' + draft.serial.carried + ', output ' +
        draft.serial.generated + ', replay total ' + draft.serial.total + '. Carried input may be necessary.'] : []),
    (zh ? '待补齐  ' : 'Missing  ') + draft.missing.join(', '),
    zh ? '用 --json 查看 workflow。请先核实依赖、上下文和费用，再用 plan 推演。缓存占比不等于权重。' :
      'Inspect workflow with --json. Review dependencies, context and fees before plan. Cache share is not a weight.'
  ].join('\n')
}
