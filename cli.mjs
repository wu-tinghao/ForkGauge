#!/usr/bin/env node
import { diagnose, renderDoctor } from './src/doctor.mjs'
import { demoLines } from './src/demo.mjs'
import { InputError, sessionLines, readDocument } from './src/input.mjs'
import { reconcileRanges, renderLedger } from './src/ledger.mjs'
import { replay, renderReplay } from './src/replay.mjs'
import { solve } from './src/solver.mjs'
import { renderPlan } from './src/plan-view.mjs'
import { benchmark, renderBenchmark } from './src/benchmark.mjs'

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
  '  node cli.mjs ledger <ranges.json> [--zh] [--json]',
  '  node cli.mjs replay <experiment.json> [--zh] [--json]',
  '  node cli.mjs plan <workflow.json> [--zh] [--json]',
  '',
  lang === 'zh' ? '在会话对应项目目录中运行 doctor。文件需由你明确选择。'
    : 'Run doctor from the project recorded in the selected session.'
].join('\n')

function parse(args) {
  const options = { lang: 'en', json: false, through: Infinity }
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
    else if (arg === '--help' || arg === '-h') options.help = true
    else return null
  }
  const [command, filename, ...extra] = rest
  if (extra.length || (command !== 'doctor' && options.through !== Infinity)) return null
  return { command, filename, ...options }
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
  if ((command === 'demo' && !filename) || (command === 'doctor' && filename?.endsWith('.jsonl'))) {
    const demo = command === 'demo'
    const report = await diagnose(demo ? demoLines() : sessionLines(filename), options)
    report.provenance = demo ? 'synthetic' : 'selected-session'
    const banner = demo ? (lang === 'zh' ? '合成示例 · 非真实消耗\n' : 'Synthetic example · no actual usage\n') : ''
    console.log(json ? JSON.stringify(report, null, 2) : banner + renderDoctor(report, lang))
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
