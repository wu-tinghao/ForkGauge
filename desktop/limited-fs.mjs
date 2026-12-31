import fs from 'node:fs'
import { syncBuiltinESMExports } from 'node:module'

const exists = fs.existsSync
fs.existsSync = file => {
  try { return exists(file) }
  catch (error) {
    if (error.code === 'ERR_ACCESS_DENIED') return false
    throw error
  }
}

for (const method of ['stat', 'readdir']) {
  const original = fs.promises[method]
  fs.promises[method] = async (...args) => {
    try { return await original(...args) }
    catch (error) {
      if (error.code === 'ERR_ACCESS_DENIED') throw Object.assign(new Error('Outside report scope'), { code: 'ENOENT' })
      throw error
    }
  }
}
syncBuiltinESMExports()
