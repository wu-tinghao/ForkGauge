import { analyze } from './usage.mjs'

const usage = { input_tokens: 100, cached_input_tokens: 60, output_tokens: 10, reasoning_output_tokens: 3 }
const request = response_id => ({ type: 'token_usage_record', payload: { response_id, usage } })
const read = cmd => ({
  type: 'response_item',
  payload: { type: 'function_call', name: 'exec_command', arguments: JSON.stringify({ cmd }) }
})
const events = [
  { type: 'session_meta', payload: { cwd: process.cwd() } },
  request('first'),
  { type: 'event_msg', payload: { type: 'token_count', info: { total_token_usage: usage } } },
  read('Get-Content example.md -First 10'),
  request('first'),
  read('Get-Content example.md -First 20'),
  read('Get-Content example.md -First 10'),
  { type: 'compacted' },
  request('second'),
  { type: 'event_msg', payload: { type: 'token_count', info: {
    total_token_usage: { input_tokens: 200, cached_input_tokens: 120, output_tokens: 20, reasoning_output_tokens: 6 }
  } } }
]
console.log(JSON.stringify(await analyze(events.map(event => JSON.stringify(event))), null, 2))
