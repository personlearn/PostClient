import { appBase } from './appBase'
import type { DebugDraft } from './debugRequest'

export interface DebugHistoryEntry {
  id: string
  createdAt: number
  draft: DebugDraft
  status?: number
  durationMs: number
  generatedHeaders?: string[]
  source?: { name: string }
}

export const historyChangedEvent = 'postclient:debug-history-changed'
export const newHistoryId = (started: number) => `${started}-${crypto.getRandomValues(new Uint32Array(1))[0]}`

const retentionMs = 7 * 24 * 60 * 60 * 1000
// Bound space below typical localStorage quotas and leave room for other site data.
const sizeLimit = 1_000_000
export const historyKey = (userId: string) => `postclient:debug-history:v1:${appBase}:${userId}`

export function loadHistory(key: string): DebugHistoryEntry[] {
  try {
    const serialized = localStorage.getItem(key)
    if (!serialized) return []
    const entries: DebugHistoryEntry[] = JSON.parse(serialized)
    if (!Array.isArray(entries)) return []
    const cutoff = Date.now() - retentionMs
    const kept = entries.filter(item => item?.createdAt > cutoff && item.draft?.url)
    if (kept.length !== entries.length) writeHistory(key, kept)
    return kept
  } catch { return [] }
}

export function writeHistory(key: string, entries: DebugHistoryEntry[]) {
  if (!entries.length) localStorage.removeItem(key)
  else localStorage.setItem(key, JSON.stringify(entries))
  return entries
}

export function addHistory(key: string, entry: DebugHistoryEntry) {
  let available = sizeLimit - JSON.stringify(entry).length - 2
  if (available < 0) throw new Error('请求内容过大，本次未写入历史')
  const kept = [entry]
  for (const previous of loadHistory(key)) {
    available -= JSON.stringify(previous).length + 1
    if (available < 0) break
    kept.push(previous)
  }
  const saved = writeHistory(key, kept)
  window.dispatchEvent(new CustomEvent(historyChangedEvent, { detail: key }))
  return saved
}
