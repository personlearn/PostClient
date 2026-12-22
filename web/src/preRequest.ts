import type { SendRequestPayload } from './api'

export interface PreRequestConfig {
  enabled: boolean
  source: string
  variables: string[]
  outputHeaders?: string[]
}

export type PreparedHeader = SendRequestPayload['headers'][number]
export interface PreRequestInput {
  source: string
  request: Pick<SendRequestPayload, 'url' | 'method' | 'body' | 'headers'>
  variables: Record<string, string>
}

export type PreRequestResult =
  | { ok: true; headers: PreparedHeader[]; generatedHeaders: string[]; logs: string[] }
  | { ok: false; error: string; logs: string[] }

export const emptyPreRequest = (): PreRequestConfig => ({ enabled: false, source: '', variables: [] })
export const scriptLimit = 32_000
export const signatureTemplate = `const body = pm.request.body.raw ?? "";
const sla = pm.variables.get("sla");

if (!sla) throw new Error("当前环境未配置 sla");

const signature = CryptoJS.SHA256(body + sla).toString(CryptoJS.enc.Hex);
pm.request.headers.upsert({ key: "x-signature", value: signature });`

export async function prepareScriptedRequest(
  config: PreRequestConfig, payload: SendRequestPayload, values: Record<string, string> | undefined,
): Promise<PreRequestResult> {
  const variables = Object.fromEntries(config.variables.map(name => [name, values?.[name] ?? '']))
  const result = await runPreRequest({ source: config.source, request: payload, variables })
  if (!result.ok) return result
  const generated = new Set(result.generatedHeaders.map(name => name.toLowerCase()))
  const missing = config.outputHeaders?.filter(name => !generated.has(name.toLowerCase())) ?? []
  if (missing.length) return { ok: false, error: `脚本未生成请求头：${missing.join('、')}`, logs: result.logs }
  return result
}

function runPreRequest(input: PreRequestInput): Promise<PreRequestResult> {
  return new Promise(resolve => {
    const unavailable = '无法启动 Pre-request 脚本环境'
    let worker: Worker
    try { worker = new Worker(new URL('./preRequest.worker.ts', import.meta.url), { type: 'module' }) }
    catch { resolve({ ok: false, error: unavailable, logs: [] }); return }

    const finish = (result: PreRequestResult) => {
      window.clearTimeout(timer)
      worker.terminate()
      resolve(result)
    }
    const timer = window.setTimeout(() => finish({ ok: false, error: 'Pre-request 脚本执行超时', logs: [] }), 5000)
    worker.onmessage = (event: MessageEvent<PreRequestResult>) => finish(event.data)
    worker.onerror = event => {
      event.preventDefault()
      finish({ ok: false, error: unavailable, logs: [] })
    }
    worker.onmessageerror = () => finish({ ok: false, error: unavailable, logs: [] })
    try { worker.postMessage(input) }
    catch { finish({ ok: false, error: unavailable, logs: [] }) }
  })
}
