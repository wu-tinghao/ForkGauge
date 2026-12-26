// Deliberately synthetic events. The strings below are data. They are never executed.
export function demoLines(cwd = process.cwd()) {
  const lines = []
  const add = (type, payload) => lines.push(JSON.stringify({ type, payload }))
  add('session_meta', { cwd })
  add('event_msg', { type: 'task_started' })
  let offset = 0
  const shell = (cmd, exit_code, output) => {
    const call_id = 'fake-' + ++offset
    add('response_item', { type: 'function_call', name: 'exec_command', call_id, arguments: JSON.stringify({ cmd }) })
    add('response_item', { type: 'function_call_output', call_id, output: { exit_code, output } })
  }
  let total = { input_tokens: 0, output_tokens: 0, cached_input_tokens: 0, reasoning_output_tokens: 0 }
  function tick(response_id, input_tokens, cached_input_tokens, output_tokens) {
    const usage = { input_tokens, output_tokens, cached_input_tokens, reasoning_output_tokens: 0 }
    total = Object.fromEntries(Object.entries(usage).map(([k, v]) => [k, v + total[k]]))
    add('token_usage_record', { response_id, usage })
    add('event_msg', { type: 'token_count', info: { total_token_usage: total, last_token_usage: usage } })
  }
  tick('one', 120, 0, 30)
  shell('cat notes.md', 0, 'A single invariant.\n'.repeat(110))
  shell('cat notes.md', 0, 'A single invariant.\n'.repeat(110))
  tick('two', 1800, 120, 22)
  for (let i = 0; i < 3; i++) shell('example-test', 1, 'Fixture unavailable')
  shell('cat test-run.log', 0, 'sample test result\n'.repeat(600))
  tick('three', 3200, 1700, 48)
  add('event_msg', { type: 'task_complete' })
  return lines
}
