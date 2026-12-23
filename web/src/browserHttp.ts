import type { SendRequestPayload } from './api'
import type { HttpSendResult } from './types'

const maxResponseBytes = 2 * 1024 * 1024

const forbiddenHeaders = new Set([
  'accept-charset', 'accept-encoding', 'access-control-request-headers', 'access-control-request-method',
  'connection', 'content-length', 'cookie', 'cookie2', 'date', 'dnt', 'expect', 'host',
  'keep-alive', 'origin', 'permissions-policy', 'referer', 'set-cookie', 'te', 'trailer',
  'transfer-encoding', 'upgrade', 'via',
])

export const browserAutoRemovedHeaders = new Set([
  ...forbiddenHeaders, 'sec-fetch-site', 'sec-fetch-mode', 'sec-fetch-dest',
])

export function isBrowserAutoRemovedHeader(name: string) {
  const key = name.trim().toLowerCase()
  return browserAutoRemovedHeaders.has(key) || key.startsWith('sec-')
}

function buildHeaders(input: SendRequestPayload['headers']): Headers {
  const headers = new Headers()
  const blocked: string[] = []
  for (const { name, value } of input) {
    const key = name.trim().toLowerCase()
    if (!key) continue
    if (isBrowserAutoRemovedHeader(key)) continue
    if (key.startsWith('proxy-') ||
        (['x-http-method', 'x-http-method-override', 'x-method-override'].includes(key) &&
         value.split(',').some(method => ['CONNECT', 'TRACE', 'TRACK'].includes(method.trim().toUpperCase())))) {
      blocked.push(name.trim())
      continue
    }
    try { headers.append(name.trim(), value) } catch {
      throw new Error(`请求头格式不正确：${name.trim()}`)
    }
  }
  if (blocked.length) {
    throw new Error(`浏览器无法手动设置请求头：${blocked.join('、')}。请取消勾选这些请求头；Cookie 可通过“携带目标站点 Cookie”选项发送，也可切换服务器发送。`)
  }
  return headers
}

async function readBody(response: Response): Promise<Pick<HttpSendResult, 'body' | 'sizeBytes' | 'truncated'>> {
  const chunks: Uint8Array[] = []
  let sizeBytes = 0
  let truncated = false
  const reader = response.body?.getReader()
  if (reader) {
    try {
      while (true) {
        const { done, value } = await reader.read()
        if (done) break
        const remaining = maxResponseBytes - sizeBytes
        chunks.push(value.subarray(0, remaining))
        sizeBytes += Math.min(value.byteLength, remaining)
        if (value.byteLength > remaining) {
          truncated = true
          void reader.cancel().catch(() => {})
          break
        }
      }
    } finally { reader.releaseLock() }
  }
  const bytes = new Uint8Array(sizeBytes)
  let offset = 0
  for (const chunk of chunks) {
    bytes.set(chunk, offset)
    offset += chunk.byteLength
  }
  const charset = /charset\s*=\s*["']?([^\s;"']+)/i.exec(response.headers.get('content-type') || '')?.[1]
  let decoder: TextDecoder
  try { decoder = new TextDecoder(charset || 'utf-8') } catch { decoder = new TextDecoder('utf-8') }
  return { body: decoder.decode(bytes), sizeBytes, truncated }
}

// Deliberately use fetch rather than the application's Axios instance: its JWT belongs to PostClient only.
export async function sendBrowserHttpRequest(payload: SendRequestPayload, includeCookies = false): Promise<HttpSendResult> {
  const started = performance.now()
  const controller = new AbortController()
  const timeoutMs = Number.isFinite(payload.timeoutMs) ? Math.min(120000, Math.max(1000, payload.timeoutMs!)) : 30000
  const timer = window.setTimeout(() => controller.abort(), timeoutMs)
  const failure = (error: string): HttpSendResult => ({
    ok: false, status: 0, statusText: '', headers: [], body: '',
    durationMs: Math.round(performance.now() - started), sizeBytes: 0, truncated: false, error,
  })
  try {
    const url = new URL(payload.url)
    if (!['http:', 'https:'].includes(url.protocol)) return failure('请求地址需为 http:// 或 https:// 开头的完整 URL')
    if (url.username || url.password) return failure('浏览器不支持 URL 中的账户密码，请在接口认证中配置 Basic 认证')
    const headers = buildHeaders(payload.headers)
    const method = payload.method.trim().toUpperCase()
    const response = await fetch(url.href, {
      method, headers, mode: 'cors', credentials: includeCookies ? 'include' : 'omit',
      // An untyped Blob avoids adding a text/plain header when the interface defines none.
      body: method === 'GET' || method === 'HEAD' || payload.body == null ? undefined : new Blob([payload.body]),
      signal: controller.signal,
    })
    const content = await readBody(response)
    return {
      ok: true, status: response.status, statusText: response.statusText,
      headers: Array.from(response.headers, ([name, value]) => ({ name, value })),
      ...content, durationMs: Math.round(performance.now() - started),
    }
  } catch (error) {
    if (controller.signal.aborted) return failure(`请求超时（${timeoutMs / 1000} 秒）`)
    if (error instanceof TypeError) {
      return failure('浏览器请求失败：请检查本机网络 / VPN、目标地址、证书及目标接口的跨域（CORS）配置。HTTPS 页面访问 HTTP 接口也可能被浏览器拦截；可在开发者工具中查看具体原因。')
    }
    return failure(error instanceof Error ? error.message : '浏览器请求失败')
  } finally { window.clearTimeout(timer) }
}
