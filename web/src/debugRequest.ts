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

function mapBody(draft: DebugDraft, interpolate: Interpolate) {
  if (draft.bodyMode === 'json') return interpolateJson(draft.body, interpolate)
  if (draft.bodyMode === 'urlencoded') {
    return mapParams(new URLSearchParams(draft.body), (_, value) => interpolate(value))?.toString() ?? draft.body
  }
  return interpolate(draft.body)
}

export function buildDebugRequest(draft: DebugDraft, interpolate = unchanged): SendRequestPayload {
  const url = parseDebugUrl(draft.url)
  const replacedQuery = mapParams(url.searchParams, (_, value) => interpolate(value))
  if (replacedQuery) url.search = replacedQuery.toString()
  const extraQuery = new URLSearchParams(activeRows(draft.query).map(r => [r.name.trim(), interpolate(r.value)])).toString()
  if (extraQuery) url.search = url.search ? `${url.search}&${extraQuery}` : extraQuery
  const headers = activeRows(draft.headers).map(r => ({ name: r.name.trim(), value: interpolate(r.value) }))
  const withBody = bodyAllowed(draft.method) && draft.bodyMode !== 'none'
  const body = withBody ? mapBody(draft, interpolate) : null
  const contentType = defaultContentType(draft.bodyMode)
  if (withBody && contentType && !contentTypeOf(draft)) headers.push({ name: 'Content-Type', value: contentType })
  return { method: draft.method, url: url.href, headers, body, timeoutMs: 30000 }
}

export function requestVariables(draft: DebugDraft) {
  const names = new Set<string>()
  buildDebugRequest(draft, collectVariables(names))
  return [...names]
}

const headerReference = /^(?:(?:bearer|basic|token)[ \t]+)?\{[A-Za-z_][A-Za-z0-9_.-]{0,63}\}$/i
const plainReference = /^\{[A-Za-z_][A-Za-z0-9_.-]{0,63}\}$/
const secretNames = /^(authorization|proxyauthorization|cookie|setcookie|apikey|xapikey|xauthtoken|xaccesstoken|token|accesstoken|refreshtoken|idtoken|password|passwd|pass|clientsecret|secret|signature|xsignature|sig|sessionid|credential|assertion|xamzsignature|xamzsecuritytoken)$/i
const isSecret = (name: string) => secretNames.test(name.replace(/[-_.\s]/g, ''))
const maskValue = (name: string, value: string) => isSecret(name) && value && !plainReference.test(value) ? redacted : value
const isJson = (type?: string) => /(?:\/|\+)json(?:\s*;|$)/i.test(type ?? '')
const isForm = (type?: string) => /^application\/x-www-form-urlencoded(?:\s*;|$)/i.test(type ?? '')

function redactJson(body: string) {
  let changed = false
  try {
    const sanitized = JSON.parse(body, (key, value: unknown) => {
      if (!isSecret(key) || value === null || value === '' || (typeof value === 'string' && plainReference.test(value))) return value
      changed = true
      return redacted
    })
    return changed ? JSON.stringify(sanitized, null, 2) : body
  } catch {
    // A malformed structured body cannot be redacted reliably.
    return body.trim() ? redacted : body
  }
}

export function sanitizeDraft(draft: DebugDraft): DebugDraft {
  const url = parseDebugUrl(draft.url)
  const search = mapParams(url.searchParams, maskValue)
  if (search) url.search = search.toString()
  const headers = draft.headers.map(h => ({ ...h, value: isSecret(h.name) && h.value && !headerReference.test(h.value) ? redacted : h.value }))
  const query = draft.query.map(q => ({ ...q, value: maskValue(q.name, q.value) }))
  let body = bodyAllowed(draft.method) && draft.bodyMode !== 'none' ? draft.body : ''
  const contentType = contentTypeOf(draft)
  if (draft.bodyMode === 'json' || isJson(contentType) || /^\s*(?:\{\s*(?:"|\})|\[)/.test(body)) body = redactJson(body)
  else if (draft.bodyMode === 'urlencoded' || isForm(contentType)) {
    body = mapParams(new URLSearchParams(body), maskValue)?.toString() ?? body
  }
  return { ...draft, url: url.href, headers, query, body }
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
  const headers = payload.headers.filter(h => !generated.has(h.name.toLowerCase())).map(h => parameter(h.name, h.value))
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
      headers, queryParams: query, pathParams: [], auth: { type: 'none' }, body,
      preRequest: configured?.source.trim() ? { ...configured, variables: [...configured.variables], outputHeaders } : undefined,
    },
  }
}
