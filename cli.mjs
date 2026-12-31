#!/usr/bin/env node
import { diagnose, renderDoctor } from './src/doctor.mjs'
import { draftSession, renderDraft } from './src/draft.mjs'
import { demoLines } from './src/demo.mjs'
import { InputError, sessionLines, readDocument } from './src/input.mjs'
import { adviceFor, renderAdvice } from './src/advisor.mjs'
import { reconcileRanges, renderLedger } from './src/ledger.mjs'
import { replay, renderReplay } from './src/replay.mjs'
import { solve } from './src/solver.mjs'
import { renderPlan } from './src/plan-view.mjs'
import { benchmark, renderBenchmark } from './src/benchmark.mjs'
import { compareSessions } from './src/workbench.mjs'

const commands = new Map([
  ['plan', [solve, renderPlan]],
  ['ledger', [reconcileRanges, renderLedger]],
  ['replay', [replay, renderReplay]]
])

const help = (lang) => [
  'ForkGauge  /  ' + (lang === 'zh' ? '离线分析，不调用模型' : 'Offline, no model calls'),
  '',
  '  node cli.mjs demo [--zh] [--json]',
  '  node cli.mjs bench [--zh] [--json]',
  '  node cli.mjs doctor <session.jsonl> [--through N] [--zh] [--json]',
  '  node cli.mjs draft <session.jsonl> [--through N] [--zh] [--json]',
  '  node cli.mjs advise <session.jsonl> [--through N] [--zh] [--json]',
  '  node cli.mjs compare <reference.jsonl> <candidate.jsonl> --ref-accepted N --cand-accepted N [--zh] [--json]',
  '  node cli.mjs ledger <ranges.json> [--zh] [--json]',
  '  node cli.mjs replay <experiment.json> [--zh] [--json]',
  '  node cli.mjs plan <workflow.json> [--zh] [--json]',
  '',
  lang === 'zh' ? '在会话对应项目目录中运行 doctor、draft 或 advise。文件需由你明确选择。'
    : 'Run doctor, draft or advise from the project recorded in the selected session.'
].join('\n')

function parse(args) {
  const options = { lang: 'en', json: false, through: Infinity, refAccepted: null, candAccepted: null }
  const rest = []
  const seen = new Set()
  for (let i = 0; i < args.length; i++) {
    const arg = args[i]
    if (!arg.startsWith('-')) { rest.push(arg); continue }
    if (seen.has(arg)) return null
    seen.add(arg)
    if (arg === '--json') options.json = true
    else if (arg === '--zh') options.lang = 'zh'
    else if (arg === '--through' && /^[1-9]\d*$/.test(args[i + 1]) && Number.isSafeInteger(Number(args[i + 1])))
      options.through = Number(args[++i])
    else if (arg === '--ref-accepted' && /^[1-9]\d*$/.test(args[i + 1]) && Number.isSafeInteger(Number(args[i + 1])))
      options.refAccepted = Number(args[++i])
    else if (arg === '--cand-accepted' && /^[1-9]\d*$/.test(args[i + 1]) && Number.isSafeInteger(Number(args[i + 1])))
      options.candAccepted = Number(args[++i])
    else if (arg === '--help' || arg === '-h') options.help = true
    else return null
  }
  const [command, filename, ...extra] = rest
  if (command === 'compare') {
    if (filename && extra.length === 1 && options.refAccepted !== null && options.candAccepted !== null &&
        options.through === Infinity && !options.help) return { command, filename, candidate: extra[0], ...options }
    return null
  }
  if (extra.length || options.refAccepted !== null || options.candAccepted !== null ||
    (!['doctor', 'draft', 'advise'].includes(command) && options.through !== Infinity)) return null
  return { command, filename, ...options }
}

function renderCompareSessions(report, lang) {
  const zh = lang === 'zh'
  const arm = (value, name) => name + '  ' + (value.total ?? '?') + ' tokens  ·  ' +
    value.accepted + (zh ? ' 项  ·  每项 ' : ' accepted  ·  per task ') + (value.perTask ?? '?') + ' tokens'
  const guard = key => ({
    'same-file': zh ? '两份会话指向同一个文件' : 'both paths point to the same file',
    'same-identity': zh ? '两份会话身份相同' : 'both sessions share the same identity',
    'missing-identity': zh ? '缺少会话标识，无法排除重复' : 'session identity unavailable',
    'reference-unverified': zh ? '参照会话用量未双源核对一致' : 'reference usage is not cross-checked',
    'candidate-unverified': zh ? '本次会话用量未双源核对一致' : 'candidate usage is not cross-checked',
    'reference-missing-total': zh ? '参照会话缺少可用总量' : 'reference total is missing',
    'candidate-missing-total': zh ? '本次会话缺少可用总量' : 'candidate total is missing',
    'confirm-independence': zh ? '请确认两次工作难度相近、验收标准相同且记录互不重叠'
      : 'confirm comparable difficulty, identical checks and no overlapping records'
  })[key]
  const lines = [
    'ForkGauge  /  ' + (zh ? '两次会话同标准对照' : 'Two-session comparison'),
    (zh ? '参照  ' : 'Reference  ') + arm(report.reference, ''),
    (zh ? '本次  ' : 'Candidate  ') + arm(report.candidate, '')
  ]
  if (!report.comparable) {
    lines.push((zh ? '暂缓比较  ·  ' : 'Not comparable  ·  ') + report.guards.map(guard).join(' · '))
  } else {
    const check = report.check
    const verdict = check.direction === 'lower' ? (zh ? '单位用量下降' : 'lower usage per unit') :
      check.direction === 'higher' ? (zh ? '单位用量上升' : 'higher usage per unit') : (zh ? '单位用量持平' : 'equal usage per unit')
    lines.push(guard('confirm-independence'),
      (zh ? '同等条件下  ' : 'If comparable  ') + verdict,
      (zh ? '单位用量下降的总量上限  ' : 'Maximum total for lower unit usage  ') + (check.limit ?? '?') + ' Token',
      (zh ? '上限与本次用量之差  ' : 'Maximum minus observed  ') + (check.remaining ?? '?') + ' Token',
      (zh ? '说明  ' : 'Note  ') + (zh ? '仅描述这两份记录，一次对照无法证明因果。' : 'Describes these two records only; a single comparison cannot prove causation.'))
  }
  return lines.join('\n')
}

async function main(args) {
  const options = parse(args)
  const lang = options?.lang ?? (args.includes('--zh') ? 'zh' : 'en')
  if (options && (options.help || (!options.command && !options.json))) return console.log(help(lang))
  const { command, filename, json } = options ?? {}
  if (command === 'bench' && !filename) {
    const report = benchmark()
    console.log(json ? JSON.stringify(report, null, 2) : renderBenchmark(report, lang))
    if (!report.ok) process.exitCode = 1
    return
  }
  if (commands.has(command) && filename?.endsWith('.json')) {
    const [execute, render] = commands.get(command)
    const report = execute(await readDocument(filename))
    console.log(json ? JSON.stringify(report, null, 2) : render(report, lang))
    return
  }
  if (command === 'compare' && options.candidate) {
    const report = await compareSessions({ referencePath: filename, candidatePath: options.candidate,
      referenceAccepted: options.refAccepted, candidateAccepted: options.candAccepted })
    console.log(json ? JSON.stringify(report, null, 2) : renderCompareSessions(report, lang))
    return
  }
  if ((command === 'demo' && !filename) || (command === 'doctor' && filename?.endsWith('.jsonl'))) {
    const demo = command === 'demo'
    const report = await diagnose(demo ? demoLines() : sessionLines(filename), options)
    report.provenance = demo ? 'synthetic' : 'selected-session'
    const banner = demo ? (lang === 'zh' ? '合成示例 · 非真实消耗\n' : 'Synthetic example · no actual usage\n') : ''
    console.log(json ? JSON.stringify(report, null, 2) : banner + renderDoctor(report, lang))
    return
  }
  if (command === 'draft' && filename?.endsWith('.jsonl')) {
    const draft = await draftSession(sessionLines(filename), options)
    console.log(json ? JSON.stringify(draft, null, 2) : renderDraft(draft, lang))
    return
  }
  if (command === 'advise' && filename?.endsWith('.jsonl')) {
    const report = await diagnose(sessionLines(filename), options)
    const answer = adviceFor(report, 'balanced', lang)
    console.log(json ? JSON.stringify({ schema: 'forkgauge.advise/1', ...answer }, null, 2)
      : renderAdvice(answer, lang))
    return
  }
  console.error(help(lang))
  process.exitCode = 2
}

main(process.argv.slice(2)).catch(error => {
  const errors = {
    ENOENT: 'File not found.', EACCES: 'File unavailable.', EPERM: 'File unavailable.',
    EISDIR: 'Choose a file.'
  }
  const message = error instanceof InputError ? error.message : errors[error.code] ??
    'Check project directory, session header, format and line limit.'
  console.error('ForkGauge · ' + message)
  process.exitCode = 1
})
