// Standalone, local-only worker. Requests and answers never include a file
// name, account or model. Treat special-token-shaped input as plain text.
import { pathToFileURL } from 'node:url'
import { countTokens } from '../vendor/gpt-tokenizer/encoding/o200k_base.js'

export function measure(texts) {
  if (!Array.isArray(texts) || texts.length < 1 || texts.length > 4 ||
      texts.some(text => typeof text !== 'string' || !text.length || text.length > 48000 ||
        (typeof text.isWellFormed === 'function' && !text.isWellFormed()))) {
    throw new RangeError('Expected 1–4 bounded plain text strings')
  }
  return { counts: texts.map(text => ({ tokens: countTokens(text, { disallowedSpecial: new Set() }) })) }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try {
    let data = ''
    process.stdin.setEncoding('utf8')
    for await (const chunk of process.stdin) {
      data += chunk
      if (data.length > 1200000) throw new RangeError()
    }
    process.stdout.write(JSON.stringify(measure(JSON.parse(data))))
  } catch {
    process.exitCode = 1
  }
}
