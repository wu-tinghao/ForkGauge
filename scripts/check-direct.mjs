// Run with Node on Windows against a separate, fresh extraction of the portable ZIP.
import { createServer } from 'node:http'
import { spawn, execFileSync } from 'node:child_process'
import { once } from 'node:events'
import { existsSync, mkdtempSync } from 'node:fs'
import { join, resolve } from 'node:path'
import assert from 'node:assert/strict'

assert.equal(process.platform, 'win32')
assert.ok(process.argv[2], 'Pass the extracted test folder containing ForkGauge.exe')
const cwd = resolve(process.argv[2])
const standalone = !existsSync(join(cwd,'app'))
const exe = join(cwd, 'DirectFlowCheck.exe')
assert.ok(existsSync(join(cwd, 'ForkGauge.exe')) && (standalone || existsSync(join(cwd, 'app/runtime/node.exe'))))
assert.ok(!existsSync(exe), 'Use a fresh test extraction')
const fw = join(process.env.SystemRoot, 'Microsoft.NET/Framework64/v4.0.30319')
execFileSync(join(fw, 'csc.exe'), ['/nologo', '/codepage:65001', '/out:' + exe, '/reference:System.Xaml.dll',
  ...['WindowsBase', 'PresentationCore', 'PresentationFramework'].map(name => '/reference:' + join(fw, 'WPF', name + '.dll')),
  '/reference:System.Net.Http.dll', '/reference:System.Web.Extensions.dll', join(import.meta.dirname, 'CheckDirect.cs'),
  join(import.meta.dirname, 'CheckProject.cs'),
  join(import.meta.dirname, 'CheckEmbedded.cs')], { stdio: 'inherit' })
const home = mkdtempSync(join(cwd, 'empty-'))
const env = { SystemRoot: process.env.SystemRoot, WINDIR: process.env.WINDIR, USERPROFILE: home, APPDATA: home,
  LOCALAPPDATA: home, CODEX_HOME: home, TEMP: home, TMP: home, PATH: join(process.env.SystemRoot, 'System32') }
const calls = []
const pair = []
let gatewayCalls = 0
const server = createServer(async (req, res) => {
  const path = req.method + ' ' + req.url
  if (req.headers.authorization === 'Bearer fixture-only' && path === 'POST /v1/chat/completions') {
    gatewayCalls++
    let body = ''
    req.setEncoding('utf8')
    for await (const part of req) body += part
    const data = JSON.parse(body)
    assert.equal(data.model, 'demo')
    assert.ok(data.messages.some(m => m.content.includes('小林周五交初稿')))
    res.setHeader('Content-Type', 'application/json')
    return res.end(JSON.stringify({ model: 'demo', object: 'chat.completion', id: 'test', created: 1,
      choices: [{ index: 0, finish_reason: 'stop', message: { role: 'assistant', content: '网关转发成功' } }],
      usage: { prompt_tokens: 12, completion_tokens: 2, total_tokens: 14 } }))
  }
  calls.push(path)
  assert.equal(req.headers.authorization, undefined)
  res.setHeader('Content-Type', 'application/json; charset=utf-8')
  const reply = value => res.end(JSON.stringify(value))
  let wire = ''
  req.setEncoding('utf8')
  for await (const piece of req) wire += piece
  if (req.method === 'GET') {
    assert.equal(wire, '')
    if (req.url === '/api/hello') return reply({ name: 'magpie' })
    if (req.url === '/v1/models') return reply({ data: ['group/fixture','codex/gpt-5.6-luna','chatgpt-api/gpt-5.6-luna']
      .map(id => ({id,kind:'chat'})) })
    if (req.url === '/v1/magpie/limit') return reply({ limited: false })
  }
  assert.equal(path, 'POST /v1/chat/completions')
  const body = JSON.parse(wire)
  if (body.model.endsWith('/gpt-5.6-luna')) {
    const first = pair.length === 0
    assert.equal(body.model, (first ? 'codex/' : 'chatgpt-api/') + 'gpt-5.6-luna')
    assert.deepEqual(Object.keys(body).sort(),['messages','model','stream'])
    assert.equal(body.stream,false)
    assert.equal(body.messages.length,1)
    assert.equal(body.messages[0].role,'user')
    assert.ok(body.messages[0].content.endsWith('翻译成中文，保持编号 FG-D7。FG-D7 ships on Friday.'))
    assert.match(req.headers['x-magpie-session'],/^[0-9a-f]{32}$/)
    pair.push({ message:body.messages[0], session:req.headers['x-magpie-session'] })
    // Deliberately arbitrary synthetic counters. No claim about upstream overhead.
    const input = first ? 192 : 96
    return reply({model:'gpt-5.6-luna',choices:[{finish_reason:'stop',message:{role:'assistant',content:'FG-D7 将于周五发货。'}}],
      usage:{prompt_tokens:input,completion_tokens:12,total_tokens:input+12,prompt_tokens_details:{cached_tokens:first?64:0}}})
  }
  const first = calls.length === 6
  assert.equal(body.model, first ? 'group/fixture' : 'local:fixture')
  assert.equal(Boolean(req.headers['x-magpie-session']), first)
  assert.equal(body.stream, false)
  assert.equal(body.messages.length, 1)
  assert.equal(body.messages[0].role, 'user')
  assert.ok(body.messages[0].content.includes('小林周五交初稿'))
  assert.equal(body.messages[0].content.includes('已验收的结果'), !first)
  const content = first ? '小林 周五交初稿\n待定 周六检查格式' : '交接已核对'
  reply({ model: 'test/reported', choices: [{ finish_reason: 'stop', message: { role: 'assistant', content } }],
    usage: { prompt_tokens: 44, completion_tokens: 16, total_tokens: 60 } })
})
server.listen(0, '127.0.0.1')
await once(server, 'listening')
// Only exercise discovery if this test owns BOTH loopback ports. Never
// access a user's real local runtime or submit a task to an existing service.
const fixtures = []
let localPosts = 0, ollamaReads = 0
async function fixture(port) {
  const test = createServer(async (req, res) => {
    assert.equal(req.headers.authorization, undefined)
    assert.equal(req.headers['x-magpie-session'], undefined)
    let text = ''
    for await (const part of req) text += part
    res.setHeader('Content-Type','application/json')
    const reply = data => res.end(JSON.stringify(data))
    if (req.method === 'POST') {
      assert.equal(port, 1234)
      assert.equal(req.url, '/v1/chat/completions')
      assert.equal(++localPosts, 1)
      const body = JSON.parse(text)
      assert.equal(body.model, 'fixture-chat')
      assert.match(body.messages[0].content, /小林周五交初稿/)
      return reply({ model: 'fixture-chat', choices: [{finish_reason:'stop', message:{role:'assistant',content:'本机结果'}}],
        usage: { prompt_tokens: 20, completion_tokens: 3, total_tokens: 23 } })
    }
    assert.equal(req.method, 'GET')
    assert.equal(text, '')
    if (req.url === '/v1/models') return reply({ data: ['fixture-chat','foo:cloud','not-local','local:latest','qwen-embed','vectors'].map(id => ({id})) })
    if (port === 11434) {
      assert.equal(req.url, '/api/tags')
      if (++ollamaReads > 2) return reply({models:[]})
      const weights = {size: 3000000, details: {format:'gguf'}}
      return reply({models: [{name:'local:latest', ...weights}, {name:'foo:cloud', ...weights},
        {name:'not-local', remote_host:'https://example.invalid', ...weights}, {name:'qwen-embed', ...weights}]})
    }
    assert.equal(req.url,'/api/v1/models')
    const model = {type:'llm',key:'fixture-chat',format:'gguf',size_bytes:9000000,loaded_instances:[{id:'fixture-chat'}]}
    reply({models:[{...model, type:'embedding',key:'vectors', loaded_instances:[]},
      localPosts ? {...model,remote_model:'cloud'} : model]})
  })
  test.listen({port,host:'127.0.0.1',exclusive:true})
  await once(test,'listening')
  fixtures.push(test)
}
try {
  try {
    if (!standalone) {
      await fixture(11434)
      await fixture(1234)
      env.FORKGAUGE_LOCAL_FIXTURES = '1'
    }
  } catch (e) {
    if (!['EADDRINUSE','EACCES'].includes(e.code)) throw e
    console.log('Skipped fixed-port test. An endpoint is in use or unavailable.')
  }
  const child = spawn(exe, [standalone ? 'detached' : String(server.address().port)], { cwd, env, windowsHide: true, stdio: 'inherit', timeout: 100000 })
  const [exit] = await once(child, 'exit')
  assert.equal(exit, 0)
  assert.equal(gatewayCalls, standalone ? 0 : 1)
  assert.equal(localPosts, fixtures.length === 2 ? 1 : 0)
  const discovery = ['GET /api/hello','GET /v1/models','GET /v1/magpie/limit']
  const send = ['GET /api/hello','GET /v1/models','POST /v1/chat/completions']
  assert.deepEqual(calls, standalone ? [] : [...discovery,...send,'POST /v1/chat/completions',...discovery,...send,...send])
  if (!standalone) {
    assert.equal(pair.length,2)
    assert.deepEqual(pair[0].message,pair[1].message)
    assert.notEqual(pair[0].session,pair[1].session)
  }
  console.log(standalone ? 'No gateway or external-provider requests. Synthetic usage only.' :
    'Loopback HTTP: 12 GET, 4 POST, no redirects or duplicate sends. Synthetic usage only.')
} finally {
  for (const fixture of fixtures) fixture.close()
  server.close()
}
