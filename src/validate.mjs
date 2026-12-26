import { requireValue } from './input.mjs'

export const record = value => value !== null && typeof value === 'object' && !Array.isArray(value)
export const natural = value => Number.isSafeInteger(value) && value >= 0
export const positive = value => natural(value) && value > 0
export const label = value => typeof value === 'string' && /^[a-z0-9][a-z0-9_.-]{0,95}$/i.test(value)
export const list = (value, size = 1024) => Array.isArray(value) && value.length <= size
export const labels = (value, size) => list(value, size) && value.every(label) && new Set(value).size === value.length
export function exactKeys(value, keys) {
  return record(value) && Object.keys(value).length === keys.length && keys.every(k => Object.hasOwn(value, k))
}
export function sum(values) {
  return values.reduce((total, value) => {
    requireValue(natural(value) && natural(total + value), 'Non-integral amount or counter overflow.')
    return total + value
  }, 0)
}
