import type { SendRequestPayload } from './api'
import { emptyPreRequest, type PreRequestConfig } from './preRequest'
import { collectVariables, interpolateJson, type Interpolate } from './projectVariables'
import type { CurlParseResult, EndpointDetail, ParamDef, Project, RequestBodyDef } from './types'

export const methods = ['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'HEAD', 'OPTIONS']
export const redacted = '<redacted>'
export type SendMode = 'browser' | 'server'
export type BodyMode = 'none' | 'json' | 'urlencoded' | 'raw'
export interface RequestRow { enabled: boolean; name: string; value: string }
export interface DebugDraft {
  method: string
  url: string
  query: RequestRow[]
  headers: RequestRow[]
  bodyMode: BodyMode
  body: string
  sendMode: SendMode
  includeCookies: boolean
  projectId: string
  environment: string
  preRequest: PreRequestConfig
  basicAuth?: { username: string; password: string }
  encodeComponents?: boolean
}

export const emptyDraft = (): DebugDraft => ({
  method: 'GET', url: '', query: [], headers: [], bodyMode: 'none', body: '',
  sendMode: 'browser', includeCookies: false, projectId: '', environment: '', preRequest: emptyPreRequest(),
})

export function parseDebugUrl(value: string) {
  const text = value.trim()
  if (!/^https?:\/\//i.test(text)) throw new Error('请输入以 http:// 或 https:// 开头的完整 URL')
  let url: URL
  try { url = new URL(text) } catch { throw new Error('请求 URL 格式不正确') }
  if (url.username || url.password) throw new Error('请将 URL 中的账户密码改为 Authorization 请求头')
  url.hash = ''
  return url
}

const row = (name: string, value: string): RequestRow => ({ enabled: true, name, value })
const activeRows = (rows: RequestRow[]) => rows.filter(r => r.enabled && r.name.trim())
const bodyAllowed = (method: string) => method !== 'GET' && method !== 'HEAD'
const defaultContentType = (mode: BodyMode) => mode === 'json' ? 'application/json' : mode === 'urlencoded' ? 'application/x-www-form-urlencoded' : ''
const contentTypeOf = (draft: DebugDraft) => activeRows(draft.headers).find(h => h.name.trim().toLowerCase() === 'content-type')?.value.trim()
const unchanged: Interpolate = value => value

export function fromCurl(parsed: CurlParseResult): DebugDraft {
  if (!parsed.ok || !parsed.url) throw new Error(parsed.error || 'cURL 中没有有效的 HTTP 请求地址')
  parseDebugUrl(parsed.url)
  const { headers, auth, body } = parsed.request
  if (body.type === 'multipart') throw new Error('调试台暂不支持导入 multipart 表单')
  const rows = headers.map(h => row(h.name, h.example ?? ''))
  if (auth.type === 'basic' && !rows.some(h => h.name.toLowerCase() === 'authorization')) {
    const bytes = new TextEncoder().encode(`${auth.username ?? ''}:${auth.password ?? ''}`)
    rows.push(row('Authorization', 'Basic ' + btoa(Array.from(bytes, byte => String.fromCharCode(byte)).join(''))))
  }
  return { ...emptyDraft(), method: parsed.method, url: parsed.url, headers: rows,
    bodyMode: body.type as BodyMode, body: parsed.rawBody ?? '' }
}

function mapParams(params: URLSearchParams, map: (name: string, value: string) => string) {
  const entries: [string, string][] = []
  let changed = false
  for (const [name, value] of params) {
    const next = map(name, value)
    changed ||= next !== value
    entries.push([name, next])
  }
  return changed ? new URLSearchParams(entries) : undefined
}

const encodePairs = (pairs: Iterable<[string, string]>) =>
  Array.from(pairs, ([name, value]) => `${encodeURIComponent(name)}=${encodeURIComponent(value)}`).join('&')

function mapBody(draft: DebugDraft, interpolate: Interpolate) {
  if (draft.bodyMode === 'json') return interpolateJson(draft.body, interpolate)
  if (draft.bodyMode === 'urlencoded') {
    const params = new URLSearchParams(draft.body)
    const replaced = mapParams(params, (_, value) => interpolate(value))
    return replaced ? (draft.encodeComponents ? encodePairs(replaced) : replaced.toString()) : draft.body
  }
  return interpolate(draft.body)
}

export function debugRequestUrl(draft: DebugDraft, interpolate = unchanged) {
  const url = parseDebugUrl(draft.url)
  if (draft.encodeComponents) {
    url.pathname = url.pathname.replace(/%7B([a-z_][a-z0-9_.-]{0,63})%7D/gi,
      (_, name: string) => encodeURIComponent(interpolate(`{${name}}`)))
  }
  const replacedQuery = mapParams(url.searchParams, (_, value) => interpolate(value))
  if (replacedQuery) url.search = replacedQuery.toString()
  const pairs = activeRows(draft.query).map((r): [string, string] => [r.name.trim(), interpolate(r.value)])
  const extraQuery = draft.encodeComponents ? encodePairs(pairs) : new URLSearchParams(pairs).toString()
  if (extraQuery) url.search = url.search ? `${url.search}&${extraQuery}` : extraQuery
  return url.href
}

export function buildDebugRequest(draft: DebugDraft, interpolate = unchanged): SendRequestPayload {
  const url = debugRequestUrl(draft, interpolate)
  const headers = activeRows(draft.headers).map(r => ({ name: r.name.trim(), value: interpolate(r.value) }))
  if (draft.basicAuth && !headers.some(h => h.name.toLowerCase() === 'authorization')) {
    const { username, password } = draft.basicAuth
    const bytes = new TextEncoder().encode(`${interpolate(username)}:${interpolate(password)}`)
    headers.push({ name: 'Authorization', value: 'Basic ' + btoa(Array.from(bytes, byte => String.fromCharCode(byte)).join('')) })
  }
  const withBody = bodyAllowed(draft.method) && draft.bodyMode !== 'none'
  const body = withBody ? mapBody(draft, interpolate) : null
  const contentType = defaultContentType(draft.bodyMode)
  const scriptSetsContentType = draft.preRequest?.enabled && draft.preRequest.outputHeaders?.some(h => h.toLowerCase() === 'content-type')
  if (withBody && contentType && !contentTypeOf(draft) && !scriptSetsContentType) headers.push({ name: 'Content-Type', value: contentType })
  return { method: draft.method, url, headers, body, timeoutMs: 30000 }
}

export function requestVariables(draft: DebugDraft) {
  const names = new Set<string>()
  buildDebugRequest(draft, collectVariables(names))
  return [...names]
}

const isJson = (type?: string) => /(?:\/|\+)json(?:\s*;|$)/i.test(type ?? '')
const isForm = (type?: string) => /^application\/x-www-form-urlencoded(?:\s*;|$)/i.test(type ?? '')

function quoteShell(value: string) {
  return "'" + value.replaceAll("'", "'\\''") + "'"
}

export function requestPayloadToCurl(payload: SendRequestPayload) {
  const parts = [`curl -X ${payload.method.trim().toUpperCase()} ${quoteShell(payload.url)}`]
  for (const header of payload.headers) {
    parts.push(`-H ${quoteShell(`${header.name}: ${header.value}`)}`)
  }
  if (payload.body !== null && payload.body !== undefined) {
    parts.push(`--data-raw ${quoteShell(payload.body)}`)
  }
  return parts.join(' ')
}

export function debugDraftToCurl(draft: DebugDraft) {
  return requestPayloadToCurl(buildDebugRequest(draft))
}

export function hasRedactedValues(payload: SendRequestPayload) {
  return new URL(payload.url).search.includes(encodeURIComponent(redacted)) ||
    payload.headers.some(h => h.value.includes(redacted)) ||
    payload.body?.includes(redacted) || payload.body?.includes(encodeURIComponent(redacted)) || false
}

export function relativePath(url: URL, project?: Project) {
  const candidates = [project?.baseUrl, ...(project?.environments ?? []).map(env => env.baseUrl)]
  let prefix = ''
  let matched = false
  for (const address of candidates) {
    if (!address) continue
    try {
      const base = new URL(address)
      const path = base.pathname.replace(/\/+$/, '')
      if (base.origin === url.origin && (url.pathname === path || url.pathname.startsWith(`${path}/`))) {
        matched = true
        if (path.length > prefix.length) prefix = path
      }
    } catch { /* Ignore an invalid legacy project address. */ }
  }
  return { path: url.pathname.slice(prefix.length) || '/', matched }
}

const parameter = (name: string, example: string): ParamDef => ({ name, example, type: 'string', required: false })

export function endpointFromDraft(draft: DebugDraft, project: Project, generatedHeaders: string[] = []): EndpointDetail {
  const payload = buildDebugRequest(draft)
  const url = new URL(payload.url)
  const { path } = relativePath(url, project)
  const configured = draft.preRequest
  const outputHeaders = configured?.enabled ? [...new Map(
    [...configured.outputHeaders ?? [], ...generatedHeaders].map(name => [name.toLowerCase(), name]),
  ).values()] : []
  const generated = new Set(outputHeaders.map(name => name.toLowerCase()))
  const basicAuth = draft.basicAuth && !draft.headers.some(h => h.enabled && h.name.trim().toLowerCase() === 'authorization')
    ? draft.basicAuth : undefined
  const headers = payload.headers.filter(h => !generated.has(h.name.toLowerCase()) && !(basicAuth && h.name.toLowerCase() === 'authorization'))
    .map(h => parameter(h.name, h.value))
  for (const name of outputHeaders) {
    const key = name.toLowerCase()
    let variable = 'headerValue'
    if (/signature$/i.test(name)) variable = 'signature'
    else if (/^[a-z_][a-z0-9_.-]{0,63}$/.test(key)) variable = key
    headers.push(parameter(name, `{${variable}}`))
  }
  const query = Array.from(url.searchParams, ([name, value]) => parameter(name, value))
  const contentType = contentTypeOf(draft) || defaultContentType(draft.bodyMode) || undefined
  let body: RequestBodyDef = { type: 'none' }
  if (payload.body !== null && payload.body !== undefined) {
    if (draft.bodyMode === 'json' || isJson(contentType)) {
      try { body = { type: 'json', contentType, example: JSON.parse(payload.body) } }
      catch { body = { type: 'raw', contentType, rawText: payload.body } }
    } else if (draft.bodyMode === 'urlencoded' || isForm(contentType)) {
      body = { type: 'urlencoded', contentType, fields: Array.from(new URLSearchParams(payload.body), ([name, value]) => parameter(name, value)) }
    } else body = { type: 'raw', contentType, rawText: payload.body }
  }
  let name = path.split('/').filter(Boolean).at(-1) || path
  try { name = decodeURIComponent(name) } catch { /* Keep the original encoded name. */ }
  return {
    id: '', projectId: project.id, name: `${draft.method} ${name}`.slice(0, 200), method: draft.method, path, tags: [],
    status: 'active', sortOrder: 0, version: 0, createdAt: '', updatedAt: '', responses: [],
    request: {
      headers, queryParams: query, pathParams: [], auth: basicAuth ? { type: 'basic', ...basicAuth } : { type: 'none' }, body,
      preRequest: configured?.source.trim() ? { ...configured, variables: [...configured.variables], outputHeaders } : undefined,
    },
  }
}
