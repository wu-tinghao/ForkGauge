// Compare trusted Windows builds using only their deterministic static text methods.
// Results store counts, timings and hashes. No prompts, account data or network.
import { execFileSync } from 'node:child_process'
import { readFileSync, writeFileSync, mkdirSync, existsSync, readdirSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { createHash } from 'node:crypto'
import assert from 'node:assert/strict'
import { measure } from '../src/text-meter.mjs'

assert.equal(process.platform,'win32')
const [beforeFile, afterFile, tapFile, outDir] = process.argv.slice(2)
assert.ok(beforeFile && afterFile && tapFile && outDir, 'Pass trusted old EXE, new EXE, TAP log and unused output directory')
const root = resolve(import.meta.dirname,'..')
const output = resolve(outDir)
assert.ok(!existsSync(output), 'Choose a new evidence directory')
mkdirSync(output)
const exe = join(output,'CheckWorkflow.exe')
const fw = join(process.env.SystemRoot,'Microsoft.NET/Framework64/v4.0.30319')
execFileSync(join(fw,'csc.exe'), ['/nologo','/codepage:65001','/out:'+exe,
  '/reference:System.Web.Extensions.dll',join(import.meta.dirname,'CheckWorkflow.cs')], {windowsHide:true,stdio:'inherit'})
const read = p => readFileSync(p,'utf8').replace(/^\uFEFF/,'').replaceAll('\r\n','\n')
const sha = s => createHash('sha256').update(s).digest('hex')
const testLog = read(tapFile).trimEnd()
const summaries = testLog.split('\n').filter(s => /^# (?:tests|pass|fail|skipped|duration_ms) /.test(s))
assert.equal(summaries.length,5)
assert.ok(summaries.includes('# fail 0'))
const files = Object.entries(JSON.parse(read(join(root,'vendor/gpt-tokenizer/files.json'))))
const csv = ['文件,摘要',...files.map(pair=>pair.join(','))].join('\n')
const tsv = csv.replaceAll(',','\t')
const imports = readdirSync(join(root,'src')).filter(n => n.endsWith('.mjs')).sort()
  .flatMap(n => [...read(join(root,'src',n)).matchAll(/^import .+ from ['"]([^'"]+)['"]/gm)].map(m=>m[1]))
const freq = new Map()
for (const item of imports) freq.set(item, (freq.get(item) ?? 0) + 1)
assert.ok(imports.length > freq.size && freq.size > 5)
const index = [...freq.keys()]
const command = '把下面的记录整理成两行待办，每行写负责人和任务，不超过60字。'
const a = '小林周五交初稿，周六检查格式，检查人待定。'
const b = '小周周二交清单，周三核对数量，核对人待定。'
const both = '分甲乙两组，分别把下面的记录整理成两行待办，每行写负责人和任务，每组不超过60字。\n甲：'+a+'\n乙：'+b
const resultA = '小林　周五交初稿\n待定　周六检查格式'
const resultB = '小周　周二交清单\n待定　周三核对数量'
const eq = expected => actual => assert.equal(actual,expected)
const tests = [
  ['待办甲',command+a,eq(resultA)],
  ['待办乙',command+b,eq(resultB)],
  ['两组待办',both,eq('甲\n'+resultA+'\n乙\n'+resultB)],
  ['导入项去重','逐行去重\n'+imports.join('\n'),eq(index.join('\n'))],
  ['清洗并编号','去除每行首尾空白，再删除空行并去重并逐行编号\n'+imports.map(s=>' '+s+' ').join('\n\n'),eq(index.map((s,i)=> (i+1)+'. '+s).join('\n'))],
  ['依赖频次','统计每行出现次数\n'+imports.join('\n'),eq(index.map(s=>freq.get(s)+'\t'+s).join('\n'))],
  ['重复依赖','提取重复行\n'+imports.join('\n'),eq(index.filter(s=>freq.get(s)>1).join('\n'))],
  ['清单转 JSON','CSV 转 JSON\n'+csv, s => assert.deepEqual(JSON.parse(s),files.map(([文件,摘要])=>({文件,摘要})))],
  ['提取摘要列','TSV 提取列：摘要\n'+tsv,eq(files.map(r=>r[1]).join('\n'))],
  ['测试日志精简','精简日志\n'+testLog, s=>{
    assert.ok(s.length < testLog.length && s.includes('已省略'))
    for(const line of summaries) assert.ok(s.split('\n').some(out=>out.endsWith('  '+line)))
  }]
]
const review = '审查是否应该把打包和验收合成一个阶段，说明风险。'
const mixed = '独立任务\n'+tests[7][1]+'\n---\n'+tests[5][1]+'\n---\n'+review
const block = mixed+'\n---\n用上一项生成总结'
const tasks = [...tests.map(t=>t[1]),mixed,block]
function collect(file) {
  const data = execFileSync(exe,[resolve(file)],{
    input:JSON.stringify(tasks),encoding:'utf8',windowsHide:true,timeout:60000,maxBuffer:4000000,
    cwd:output,env:{SystemRoot:process.env.SystemRoot,WINDIR:process.env.WINDIR,TEMP:output,TMP:output,USERPROFILE:output,LOCALAPPDATA:output}
  })
  const rows = JSON.parse(data)
  assert.equal(rows.length,tasks.length)
  return rows
}
const before = collect(beforeFile), after = collect(afterFile)
const checks = tests.map(([name,input,check],i)=>{
  if(before[i].result !== null) check(before[i].result)
  assert.ok(after[i].result !== null,'No local output: '+name)
  check(after[i].result)
  return {name,input:input.length,output:after[i].result.length,bodyHash:sha(input),resultHash:sha(after[i].result),
    baseline:before[i].result !== null,baselineP50:before[i].p50,p50:after[i].p50,p95:after[i].p95}
})
const route = after.at(-2).routing
assert.equal(route.local,2)
assert.deepEqual(route.remainder,[review])
assert.equal(route.block,'')
assert.ok(after.at(-1).routing.block)
const count = text => measure([text]).counts[0].tokens
const bodyCounts = [command+a,command+b,both].map(t=>count('仅整理文字，不调用工具，不虚构。\n\n'+t))
assert.deepEqual(bodyCounts,[49,51,82])
const known = checks.filter(c=>c.baseline).length
const result = {
  protocol:'forkgauge.local-replay/1', createdUtc:new Date().toISOString(), rounds:31, modelCalls:0,
  baselineSha256:sha(readFileSync(beforeFile)),candidateSha256:sha(readFileSync(afterFile)),
  logSha256:sha(testLog),checks,bodyCounts,
  routing:{local:route.local,kept:route.kept,pending:1,dependentBlocked:true,
    sourceEstimate:count(mixed),remainderEstimate:count(review)}
}
writeFileSync(join(output,'replay.json'),JSON.stringify(result,null,2)+'\n',{flag:'wx'})
const log = checks.at(-1)
const report = [
  '# ForkGauge 本机工作流对照',
  '',
  '在同一台电脑上，参照版有 '+known+' / '+tests.length+' 项可直接完成，候选版有 '+checks.length+' / '+tests.length+
  ' 项通过预先定义的输出检查。全部离线，模型调用 0 次。样本是有意挑选的回归案例，覆盖率不能外推。','',
  '| 工作项 | 参照版 | 候选版 | 输入与输出字符 | 本机中位数 ms | P95 ms |',
  '| --- | --- | --- | ---: | ---: | ---: |',
  ...checks.map(c=>'| '+c.name+' | '+(c.baseline?'通过':'未匹配')+' | 通过 | '+c.input+' → '+c.output+' | '+c.p50.toFixed(3)+' | '+c.p95.toFixed(3)+' |'),
  '',
  '前三项核对历史待办的分组、人员、日期、行动和待定状态。单项和合并任务有重叠。其余材料来自项目源文件的 '+imports.length+
  ' 条导入、'+files.length+' 个发行文件的摘要清单和本次测试日志。清单逐字段比对，日志由 '+(log.input-'精简日志\n'.length)+' 字符精简为 '+log.output+
  '，核对测试、通过、失败、跳过和时长五项汇总。没有评定日志中被省略内容的语义价值。','',
  '另测一份混合任务。两项在本机处理，'+route.kept+' 字符未进入剩余任务。按 o200k_base 估算，整组输入约 '+result.routing.sourceEstimate+
  ' Token，剩余任务正文约 '+result.routing.remainderEstimate+' Token。两项估算均不含应用提示和服务端附加内容。遇到依赖的反例停止，模型部分未发送、未评分。','',
  '各项预热一次后运行 31 次。表中时长仅计候选版的规则函数，不含窗口、启动、人工验收或网络。未匹配不会触发模型。没有账单、订阅扣减或新模型质量证据。完整散列和两版计时见 [回放记录](replay.json)。',''
]
writeFileSync(join(output,'工作流对照.md'),report.join('\n'),{flag:'wx'})
console.log(JSON.stringify({baseline:known,candidate:checks.length,log:[log.input,log.output],routing:result.routing,modelCalls:0}))
