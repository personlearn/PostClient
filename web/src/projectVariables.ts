import { ref, watch } from 'vue'
import { listProjectVariables } from './api'

export function useVariableNames(projectId: () => string, environment: () => string) {
  const names = ref<string[]>([])
  watch([projectId, environment], async ([id, scope], _, onCleanup) => {
    let active = true
    onCleanup(() => { active = false })
    names.value = []
    if (!id) return
    try {
      const result = await listProjectVariables(id, scope)
      if (active) names.value = result.map(item => item.name)
    } catch {
      // Manual references still work. Sending reports any lookup or access error.
    }
  }, { immediate: true })
  return names
}

const referencePattern = /\{([A-Za-z_][A-Za-z0-9_.-]{0,63})\}/g
const jsonStringPattern = /"(?:[^"\\]|\\[\s\S])*"/g
export type Interpolate = (value: string) => string

export function collectVariables(names: Set<string>): Interpolate {
  return value => {
    for (const match of value.matchAll(referencePattern)) names.add(match[1])
    return value
  }
}

export function replaceVariables(values: Record<string, string>): Interpolate {
  return value => value.replace(referencePattern, (_, name: string) => {
    if (!Object.hasOwn(values, name)) throw new Error(`当前环境缺少变量：${name}`)
    return values[name]
  })
}

// Only interpolate JSON string values. Preserve numeric precision and escape substituted strings.
export function interpolateJson(text: string, interpolate: Interpolate): string {
  return text.replace(jsonStringPattern, (literal, offset: number) => {
    if (/^\s*:/.test(text.slice(offset + literal.length))) return literal
    if (!literal.includes('{')) return literal
    const value: string = JSON.parse(literal)
    const updated = interpolate(value)
    return updated === value ? literal : JSON.stringify(updated)
  })
}
