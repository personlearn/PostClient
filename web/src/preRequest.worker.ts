import quickjsVariant from '@jitl/quickjs-singlefile-browser-release-sync'
import { sha256 } from '@noble/hashes/sha2.js'
import { bytesToHex } from '@noble/hashes/utils.js'
import { newQuickJSWASMModuleFromVariant, type QuickJSHandle, type VmFunctionImplementation } from 'quickjs-emscripten-core'
import type { PreRequestInput, PreRequestResult } from './preRequest'

const scope = self as unknown as {
  onmessage: (event: MessageEvent<PreRequestInput>) => void
  postMessage: (result: PreRequestResult) => void
}
const encoder = new TextEncoder()
const headerName = /^[!#$%&'*+.^_`|~0-9A-Za-z-]+$/

// The guest has no browser globals. All host calls cross this small string-only bridge.
const bootstrap = `((serialize, hash, getHeader, writeHeader, output) => {
  const { method, url, body, variables } = JSON.parse(serialize);
  const getOwn = Object.hasOwn;
  const freeze = Object.freeze;
  const stringify = JSON.stringify;
  const parse = JSON.parse;
  const toText = String;
  const write = (header, replace) => writeHeader(stringify(header?.key ?? header?.name), stringify(header?.value), replace);
  const log = (level, values) => output(level, stringify(values.map(value => {
    try { return typeof value === "object" && value !== null ? stringify(value) ?? toText(value) : toText(value); }
    catch { return "[无法显示]"; }
  }).join(" ")));

  globalThis.pm = freeze({
    variables: freeze({ get: name => getOwn(variables, name) ? variables[name] : undefined }),
    request: freeze({ method, url, body: freeze({ raw: body }),
      addHeader: header => write(header, false),
      headers: freeze({
        get: name => {
          const value = getHeader(stringify(toText(name)));
          return value === undefined ? undefined : parse(value);
        },
        add: header => write(header, false),
        upsert: header => write(header, true),
      }),
    }),
  });
  globalThis.request = freeze({ method, url, data: body });
  globalThis.CryptoJS = freeze({ enc: freeze({ Hex: freeze({}) }), SHA256: value => {
    const digest = hash(stringify(toText(value)));
    return freeze({ toString: () => digest });
  }});
  globalThis.console = freeze({
    log: (...values) => log("log", values),
    warn: (...values) => log("warn", values),
    error: (...values) => log("error", values),
  });
})`

async function execute(input: PreRequestInput): Promise<PreRequestResult> {
  const logs: string[] = []
  const unavailable = '无法初始化 Pre-request 脚本环境'
  const values = Object.values(input.variables).filter(Boolean).sort((a, b) => b.length - a.length)
  const mask = (text: string) => {
    for (const value of values) {
      if (text.includes(value)) text = text.replaceAll(value, '<redacted>')
    }
    return text
  }
  const fail = (error: string): PreRequestResult => ({ ok: false, error, logs })
  const headers = input.request.headers
  if ((input.request.body?.length ?? 0) > 2_000_000) return fail('使用脚本时请求体最多为 200 万字符')
  const generated = new Map<string, string>()
  let changed = 0
  let expired = false
  let running = false
  let runtime
  try {
    const module = await newQuickJSWASMModuleFromVariant(quickjsVariant)
    runtime = module.newRuntime()
    runtime.setMemoryLimit(24 * 1024 * 1024)
    runtime.setMaxStackSize(512 * 1024)
    const deadline = performance.now() + 1000
    runtime.setInterruptHandler(() => {
      expired = performance.now() > deadline
      return expired
    })
    const vm = runtime.newContext()
    try {
      const args: QuickJSHandle[] = []
      const expose = (name: string, fn: VmFunctionImplementation<QuickJSHandle>) => args.push(vm.newFunction(name, fn))
      const stringArg = (value: QuickJSHandle | undefined, error: string) => {
        if (!value || vm.typeof(value) !== 'string') throw new TypeError(error)
        return vm.getString(value)
      }
      // JSON preserves embedded NULs across the WASM bridge's C-string representation.
      const decodedString = (value: QuickJSHandle | undefined, error: string) => {
        const decoded: unknown = JSON.parse(stringArg(value, error))
        if (typeof decoded !== 'string') throw new TypeError(error)
        return decoded
      }
      try {
        args.push(vm.newString(JSON.stringify({ method: input.request.method, url: input.request.url,
          body: input.request.body ?? '', variables: input.variables })))
        expose('sha256', value => vm.newString(bytesToHex(sha256(encoder.encode(decodedString(value, 'SHA256 需要字符串'))))))
        expose('getHeader', name => {
          const key = decodedString(name, '请求头名称应为字符串').toLowerCase()
          const value = headers.find(h => h.name.toLowerCase() === key)?.value
          return value === undefined ? vm.undefined : vm.newString(JSON.stringify(value))
        })
        expose('writeHeader', (name, value, replace) => {
          if (++changed > 100) throw new Error('脚本最多可写入 100 次请求头')
          const key = decodedString(name, '请求头名称应为字符串')
          const text = decodedString(value, '请求头值应为字符串')
          if (key.length > 128 || !headerName.test(key)) throw new Error('脚本中的请求头名称格式不正确')
          if (text.length > 8192 || /[^\t\x20-\x7E\x80-\xFF]/.test(text)) throw new Error('脚本中的请求头值格式不正确或过长')
          const canonical = key.toLowerCase()
          if (vm.eq(replace, vm.true)) {
            for (let i = headers.length - 1; i >= 0; i--) {
              if (headers[i].name.toLowerCase() === canonical) headers.splice(i, 1)
            }
          }
          headers.push({ name: key, value: text })
          generated.set(canonical, key)
        })
        expose('output', (level, message) => {
          if (logs.length >= 50) return
          const line = mask(decodedString(message, '日志应为字符串')).slice(0, 2000)
          logs.push(`${stringArg(level, '日志级别应为字符串')} ${line}`)
        })
        const compiled = vm.evalCode(bootstrap, 'pre-request-api.js')
        if (compiled.error) { compiled.error.dispose(); return fail(unavailable) }
        try {
          const setup = vm.callFunction(compiled.value, vm.undefined, ...args)
          if (setup.error) { setup.error.dispose(); return fail(unavailable) }
          setup.value.dispose()
        } finally { compiled.value.dispose() }
      } finally {
        for (const arg of args) arg.dispose()
      }

      running = true
      const result = vm.evalCode(`"use strict";\n${input.source}`, 'pre-request.js', { type: 'global' })
      if (result.error) {
        try {
          if (expired) return fail('Pre-request 脚本执行超时')
          if (vm.typeof(result.error) === 'string') return fail(mask(vm.getString(result.error)).slice(0, 500) || '脚本执行失败')
          const message = vm.getProp(result.error, 'message')
          try {
            const text = vm.typeof(message) === 'string' ? vm.getString(message) : ''
            return fail(expired ? 'Pre-request 脚本执行超时' : mask(text).slice(0, 500) || '脚本执行失败')
          } finally { message.dispose() }
        } finally { result.error.dispose() }
      }
      result.value.dispose()
      if (runtime.hasPendingJob()) return fail('Pre-request 脚本仅支持同步执行')
      return { ok: true, headers, generatedHeaders: [...generated.values()], logs }
    } finally { vm.dispose() }
  } catch {
    return fail(expired ? 'Pre-request 脚本执行超时' : running ? '脚本执行失败' : unavailable)
  } finally { runtime?.dispose() }
}

scope.onmessage = event => { void execute(event.data).then(result => scope.postMessage(result)) }
