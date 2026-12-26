import { open } from 'node:fs/promises'
import { createInterface } from 'node:readline'

export class InputError extends Error {}

export function requireValue(condition, message) {
  if (!condition) throw new InputError(message)
}

async function localFile(filename, extension) {
  requireValue(typeof filename === 'string' && filename.endsWith(extension), 'Choose a ' + extension + ' file.')
  requireValue(!/^(?:[\\/]{2}|[a-z][a-z\d+.-]*:\/\/)/i.test(filename), 'Use a local file path.')
  const handle = await open(filename, 'r')
  try {
    const stat = await handle.stat()
    requireValue(stat.isFile(), 'Choose a regular file.')
    return { handle, bytes: stat.size }
  } catch (error) {
    await handle.close()
    throw error
  }
}

export async function* sessionLines(filename) {
  const { handle, bytes } = await localFile(filename, '.jsonl')
  try {
    if (!bytes) throw new InputError('Empty session.')
    // Bound a live log to its initial byte length. A partial line fails closed in the meter.
    const stream = handle.createReadStream({ autoClose: false, end: bytes - 1, encoding: 'utf8' })
    const lines = createInterface({ input: stream, crlfDelay: Infinity })
    try { yield* lines } finally { lines.close(); stream.destroy() }
  } finally {
    await handle.close()
  }
}

export async function readDocument(filename) {
  const { handle, bytes } = await localFile(filename, '.json')
  try {
    requireValue(bytes > 0 && bytes <= 8 * 1024 * 1024, 'Expected JSON between 1 byte and 8 MiB.')
    const buffer = Buffer.alloc(bytes)
    let offset = 0
    while (offset < bytes) {
      const { bytesRead } = await handle.read(buffer, offset, bytes - offset, offset)
      if (!bytesRead) throw new InputError('Incomplete input.')
      offset += bytesRead
    }
    try { return JSON.parse(buffer.toString('utf8').replace(/^\uFEFF/, '')) }
    catch { throw new InputError('Invalid JSON.') }
  } finally {
    await handle.close()
  }
}
