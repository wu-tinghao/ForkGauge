import { createInterface } from 'node:readline'
import path from 'node:path'
import { randomUUID } from 'node:crypto'
import { pathToFileURL } from 'node:url'
import { demoLines } from './demo.mjs'
import { solve } from './solver.mjs'
import { replay } from './replay.mjs'
import { readDocument, requireValue, sessionLines } from './input.mjs'
import { natural, positive } from './validate.mjs'
import { inventory, importReports, projectReport, query } from './connectors.mjs'
import { createLiveMonitor, inspectSession, liveSnapshot, recentSessions, inspectRecent } from './live.mjs'
import { createProjectMonitor, discoverProjects, inspectProjectFile, projectRecent } from './project.mjs'

export { inspectSession }

const labels = {
  continue: '继续当前会话', compact: '压缩后继续', handoff: '新会话交接',
  parallel: '分组并行', local: '本地脚本', mixed: '分段执行'
}

export function productivity(tokens, accepted, minutes) {
  requireValue((tokens === null || natural(tokens)) && natural(accepted) && accepted <= 1_000_000 &&
    (minutes === null || positive(minutes)), 'Invalid work totals')
  return {
    accepted,
    perMillion: tokens ? accepted * 1_000_000 / tokens : null,
    perTask: tokens && accepted ? tokens / accepted : null,
    hourly: minutes ? accepted * 60 / minutes : null
  }
}

export function compareAccepted(reference, tokens, accepted) {
  if (!reference || ![reference.tokens, reference.accepted, tokens, accepted].every(positive)) return null
  const baseline = BigInt(reference.tokens) * BigInt(accepted)
  const quantity = BigInt(reference.accepted)
  const candidate = BigInt(tokens) * quantity
  const threshold = (baseline - 1n) / quantity
  const limit = threshold <= BigInt(Number.MAX_SAFE_INTEGER) ? Number(threshold) : null
  return {
    direction: candidate < baseline ? 'lower' : candidate > baseline ? 'higher' : 'equal',
    limit, remaining: limit === null ? null : limit - tokens
  }
}

function acceptanceArm(session, accepted) {
  const units = productivity(session.total, accepted, null)
  return {
    status: session.status, total: session.total, accepted,
    perMillion: units.perMillion, perTask: units.perTask
  }
}

export function acceptanceComparison(reference, referenceAccepted, candidate, candidateAccepted) {
  requireValue(positive(referenceAccepted) && positive(candidateAccepted), 'Accepted counts required')
  const guards = []
  if (reference.status !== 'verified') guards.push('reference-unverified')
  if (candidate.status !== 'verified') guards.push('candidate-unverified')
  if (!positive(reference.total)) guards.push('reference-missing-total')
  if (!positive(candidate.total)) guards.push('candidate-missing-total')
  if (!reference.matchKey || !candidate.matchKey) guards.push('missing-identity')
  else if (reference.matchKey === candidate.matchKey) guards.push('same-identity')
  const check = guards.length ? null : compareAccepted({ tokens: reference.total, accepted: referenceAccepted },
    candidate.total, candidateAccepted)
  return {
    kind: 'compare-sessions', schema: 'forkgauge.compare/1',
    reference: acceptanceArm(reference, referenceAccepted),
    candidate: acceptanceArm(candidate, candidateAccepted),
    comparable: guards.length === 0 && check !== null,
    guards, check
  }
}

export async function compareSessions({ referencePath, candidatePath, referenceAccepted, candidateAccepted }) {
  requireValue(typeof referencePath === 'string' && typeof candidatePath === 'string' &&
    positive(referenceAccepted) && positive(candidateAccepted), 'Invalid comparison request')
  const samePath = path.resolve(referencePath) === path.resolve(candidatePath)
  const scope = randomUUID()
  const reference = await inspectSession(sessionLines(referencePath), false, { scope })
  const candidate = samePath ? reference : await inspectSession(sessionLines(candidatePath), false, { scope })
  const result = acceptanceComparison(reference, referenceAccepted, candidate, candidateAccepted)
  if (samePath) {
    result.comparable = false
    result.guards.unshift('same-file')
  } else if (result.comparable) {
    result.guards.push('confirm-independence')
  }
  return result
}

export function cooperate({ relation, mode, first, second, overhead, delta }) {
  requireValue(['independent', 'depends', 'shared', 'unknown'].includes(relation) &&
    ['save', 'balanced', 'fast'].includes(mode), 'Invalid preference')
  if (relation !== 'independent') {
    const messages = {
      depends: '后一步依赖前一步的结果。先完成并验收第一项，再交接给下一项。',
      shared: '两项都会修改同一份内容。先分清各自可写的范围，否则合并时容易返工。',
      unknown: '先确认两项能否各自完成和验收，以及是否会改动同一处。'
    }
    return { choice: relation === 'unknown' ? 'unknown' : 'serial', reason: messages[relation] }
  }
  if ([first, second, overhead, delta].every(value => value == null)) {
    const priority = mode === 'save' ? '先按顺序处理，确认能省去重复输入后再增加智能体。'
      : mode === 'fast' ? '可先拆出一项能独立验收的小任务，保留统一复核。'
        : '先划分各自的材料和验收标准，再决定是否同时开始。'
    return { choice: 'conditional', reason: priority + '只有交接与复核比短任务更快，并行才有时间优势。额外用量未知。' }
  }
  requireValue([first, second].every(value => positive(value) && value <= 1_000_000) &&
    natural(overhead) && overhead <= 1_000_000 && (delta === null || Number.isSafeInteger(delta)), 'Invalid estimates')
  const serial = first + second
  const parallel = Math.max(first, second) + overhead
  const difference = serial - parallel
  const result = { serial, parallel, difference, breakEven: Math.min(first, second), delta }
  function choose(choice, reason) { return { ...result, choice, reason } }
  if (difference <= 0 && (delta === null || delta >= 0))
    return choose('serial', '交接与复核已经抵消时间优势，也没有更少用量的依据。')
  if (delta === null) {
    if (mode === 'fast') return choose('parallel', '按估时可提前完成。用量差尚未提供，先确认预算和验收方式。')
    return choose('unknown', '并行可能更快。还不清楚会多用多少资源，暂不推荐增加智能体。')
  }
  if (difference >= 0 && delta <= 0 && (difference > 0 || delta < 0))
    return choose('parallel', '按填写的估值，并行在时间和用量上都不吃亏。先划清任务边界，再由同一人验收。')
  if (mode === 'balanced') return choose('tradeoff', '时间和用量各有得失。可切换优先项，或先缩小交接材料的范围。')
  const faster = mode === 'fast'
  return choose((faster ? difference > 0 : delta < 0) ? 'parallel' : 'serial',
    faster ? '按预计完成时间选择，需单独确认用量。' : '按预计 Token 数选择，需单独确认能否按时完成。')
}

export function compare(document) {
  const { summary, strategies, pairs, provenance } = replay(document)
  const arms = [summary.baseline, summary.candidate].map((run, index) => ({
    name: labels[strategies[index]], ...run,
    perMillion: productivity(run.tokens, run.passed, null).perMillion
  }))
  return { kind: 'compare', synthetic: provenance === 'synthetic', arms, pairs: pairs.length,
    comparable: summary.comparable, tokenDifference: summary.token_difference,
    timeDifference: summary.elapsed_difference_ms, fragile: summary.leave_one_out_changes?.length ?? 0,
    worse: summary.counts.higher, reasons: [...new Set(pairs.flatMap(pair => pair.reasons))] }
}

export function schedule(document) {
  const result = solve(document)
  return { kind: 'schedule', status: result.status, objective: result.inputs.objective,
    waves: result.waves.map(group => group.join(' + ')).join('   →   '),
    alternatives: result.alternatives.map(option => ({
      name: labels[option.strategy], time: option.plan?.time ?? null,
      tokens: option.plan?.projected_tokens ?? null, reason: option.reason ?? null
    })),
    intervals: result.intervals.map(item => ({
      from: item.from, to: item.to, name: labels[item.plan?.strategy] ?? '没有可行安排',
      steps: item.plan?.segments.map(segment => labels[segment.mode] + ' · ' + segment.tasks.join(' + ')).join('  →  ')
    })) }
}

export async function run(input) {
  switch (input.action) {
    case 'boot': return {
      tools: await inventory(), session: await inspectSession(demoLines(), true),
      choices: Object.fromEntries(['save', 'balanced', 'fast'].map(mode => [mode,
        Object.fromEntries(['independent', 'depends', 'shared', 'unknown'].map(relation =>
          [relation, cooperate({ relation, mode })]))]))
    }
    case 'projects': return discoverProjects({launch:input.launch,multi:input.multi === true})
    case 'session': return input.project ? inspectProjectFile(input) :
      inspectSession(sessionLines(input.path), false, { handoff: input.handoff === true })
    case 'recent': return input.project ? projectRecent(input) : recentSessions()
    case 'inspect-recent': return input.project ? projectRecent(input) : inspectRecent(input.key, input.handoff === true)
    case 'productivity': {
      const result = productivity(input.tokens, input.accepted, input.minutes)
      if (input.reference) result.check = compareAccepted(input.reference, input.tokens, input.accepted)
      return result
    }
    case 'cooperate': return cooperate(input)
    case 'draft-plan': {
      requireValue(input.reviewed === true && typeof input.text === 'string' && input.text.length <= 30000,
        'Review the workflow assumptions first.')
      return schedule(JSON.parse(input.text))
    }
    case 'compare-sessions': return compareSessions(input)
    case 'tool': return query(input.name)
    case 'live': return liveSnapshot()
    case 'reports': return importReports(input.paths)
    case 'document': {
      const data = await readDocument(input.path)
      if (data?.schema === 'forkgauge.flow/1') return schedule(data)
      if (data?.schema === 'forkgauge.experiment/1') return compare(data)
      return projectReport(data)
    }
    default: throw Error('Unknown action')
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try {
    process.stdin.setEncoding('utf8')
    if (process.argv[2] === '--watch' || process.argv[2] === '--project-watch') {
      let monitor = process.argv[2] === '--watch' ? createLiveMonitor() : null
      const input = createInterface({ input: process.stdin, crlfDelay: Infinity })
      for await (const line of input) {
        if (!monitor) {
            requireValue(line.length <= 1024 * 1024, 'Invalid grant')
          const grant = JSON.parse(line)
          requireValue(typeof grant?.key === 'string' && typeof grant.directory === 'string', 'Grant required')
          monitor = createProjectMonitor(grant)
          continue
        }
          const command = /^(next|hold):([a-f0-9]{64})$/.exec(line)
          requireValue(line === 'next' || process.argv[2] === '--project-watch' && command, 'Unknown watch request')
          process.stdout.write(JSON.stringify(await monitor.poll(command ?
            {display:command[2],hold:command[1] === 'hold'} : undefined)) + '\n')
      }
    } else {
      let message = ''
      for await (const chunk of process.stdin) {
        message += chunk
        requireValue(message.length < 65536, 'Request too large')
      }
      process.stdout.write(JSON.stringify(await run(JSON.parse(message.replace(/^\uFEFF/, '')))))
    }
  } catch {
    process.exitCode = 1
  }
}
