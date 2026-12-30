<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { Delete, Plus, Promotion, RefreshLeft, CopyDocument } from '@element-plus/icons-vue'
import { errMsg, resolveProjectVariables, sendHttpRequest } from '../api'
import { isBrowserAutoRemovedHeader, sendBrowserHttpRequest } from '../browserHttp'
import { copyText, formatBytes } from '../markdown'
import { emptyPreRequest, prepareScriptedRequest } from '../preRequest'
import type { AuthDef, EndpointDetail, HttpSendResult } from '../types'
import { replaceVariables, useVariableNames, type Interpolate } from '../projectVariables'
import { buildDebugRequest, requestVariables, type DebugDraft } from '../debugRequest'
import { addHistory, historyKey, newHistoryId } from '../debugHistory'
import { currentUser } from '../session'
import VariableInput from './VariableInput.vue'

interface KVRow {
  enabled: boolean
  name: string
  value: string
}

const props = defineProps<{ endpoint: EndpointDetail; projectId: string; defaultBaseUrl: string; environment: string }>()

const names = useVariableNames(() => props.projectId, () => props.environment)
const baseUrl = ref(props.defaultBaseUrl)
const auth = ref<AuthDef>({ type: 'none' })
const pathParams = ref<{ name: string; value: string }[]>([])
const queryRows = ref<KVRow[]>([])
const headerRows = ref<KVRow[]>([])
const bodyText = ref('')
const bodyFormRows = ref<KVRow[]>([])
const sending = ref(false)
const sendMode = ref<'browser' | 'server'>('browser')
const includeCookies = ref(false)
const result = ref<HttpSendResult | null>(null)
const resultMode = ref<'browser' | 'server'>('browser')
const resultTab = ref<'body' | 'headers'>('body')
const scriptConfig = computed(() => props.endpoint.request?.preRequest)
const scriptLogs = ref<string[]>([])
const scriptError = ref('')

function init() {
  const ep = props.endpoint
  const req: any = ep.request || {}
  auth.value = { ...(req.auth ?? { type: 'none' }) }
  pathParams.value = (req.pathParams || []).map((p: any) => ({ name: p.name, value: p.example || '' }))
  queryRows.value = (req.queryParams || []).filter((q: any) => q.name).map((q: any) => ({ enabled: true, name: q.name, value: q.example || '' }))
  headerRows.value = (req.headers || []).filter((h: any) => h.name).map((h: any) => ({ enabled: true, name: h.name, value: h.example || '' }))
  const body = req.body || { type: 'none' }
  bodyText.value = ''
  bodyFormRows.value = []
  if (body.type === 'json') {
    bodyText.value = body.example !== undefined && body.example !== null ? JSON.stringify(body.example, null, 2) : ''
  } else if (body.type === 'raw') {
    bodyText.value = body.rawText || ''
  } else if (body.type === 'urlencoded') {
    bodyFormRows.value = (body.fields || []).filter((f: any) => f.name).map((f: any) => ({ enabled: true, name: f.name, value: f.example || '' }))
  }
  result.value = null
  scriptLogs.value = []
  scriptError.value = ''
  resultTab.value = 'body'
}

watch([() => props.endpoint.id, () => props.endpoint.version], init, { immediate: true })
watch([() => props.defaultBaseUrl, () => props.environment], () => { baseUrl.value = props.defaultBaseUrl })

const autoDisabledBrowserHeaders = new WeakSet<object>()

function disableBrowserOnlyHeaders() {
  if (sendMode.value === 'browser') {
    for (const row of headerRows.value) {
      if (isBrowserAutoRemovedHeader(row.name)) {
        autoDisabledBrowserHeaders.add(row)
        row.enabled = false
      }
    }
    return
  }
  for (const row of headerRows.value) {
    if (autoDisabledBrowserHeaders.has(row)) {
      row.enabled = true
      autoDisabledBrowserHeaders.delete(row)
    }
  }
}
watch(() => headerRows.value, disableBrowserOnlyHeaders, { deep: true, immediate: true })
watch(sendMode, disableBrowserOnlyHeaders, { immediate: true })

const bodyType = computed(() => props.endpoint.request?.body?.type || 'none')
const method = computed(() => (props.endpoint.method || 'GET').toUpperCase())

const unchanged: Interpolate = value => value
const finalUrl = computed(() => buildUrl(baseUrl.value, props.endpoint.path, pathParams.value, queryRows.value, unchanged))

function buildUrl(base: string, template: string, params: { name: string; value: string }[], query: KVRow[], interpolate: Interpolate) {
  let path = template || '/'
  for (const p of params) {
    if (!p.name || !p.value) continue
    path = path.split(`{${p.name}}`).join(encodeURIComponent(interpolate(p.value)))
  }
  const origin = base.trim().replace(/\/+$/, '')
  const qs = encodeRows(query, interpolate)
  return origin + (path.startsWith('/') ? path : '/' + path) + (qs ? '?' + qs : '')
}

function encodeRows(rows: KVRow[], interpolate: Interpolate) {
  return rows.filter(row => row.enabled && row.name.trim())
    .map(row => `${encodeURIComponent(row.name.trim())}=${encodeURIComponent(interpolate(row.value ?? ''))}`)
    .join('&')
}

function addRow(list: KVRow[]) {
  list.push({ enabled: true, name: '', value: '' })
}
function removeRow(list: KVRow[], i: number) {
  list.splice(i, 1)
}

async function send() {
  if (sending.value) return
  const preview = finalUrl.value.trim()
  if (!/^https?:\/\//i.test(preview)) {
    ElMessage.warning('请填写以 http:// 或 https:// 开头的 Base URL（可在项目设置中配置）')
    return
  }
  if (/\{[^}]+\}/.test(preview)) {
    ElMessage.warning('URL 中还有未填写的 Path 参数（{...}）')
    return
  }
  const requestMethod = method.value
  const requestBodyType = requestMethod === 'GET' || requestMethod === 'HEAD' ? 'none' : bodyType.value
  if (requestBodyType === 'multipart') {
    ElMessage.warning('multipart 文件表单暂不支持页面在线发送，请复制 cURL 示例在终端执行')
    return
  }

  const base = baseUrl.value
  const path = props.endpoint.path
  const params = pathParams.value.map(row => ({ ...row }))
  const query = queryRows.value.map(row => ({ ...row }))
  const headers = headerRows.value.map(row => ({ ...row }))
  const form = bodyFormRows.value.map(row => ({ ...row }))
  const text = bodyText.value
  const credentials = { ...auth.value }
  const contentType = bodyType.value === 'none' ? undefined : props.endpoint.request?.body?.contentType
  const { projectId, environment } = props
  const mode = sendMode.value
  const cookies = includeCookies.value
  const config = scriptConfig.value
  const script = config?.enabled ? { ...config, variables: [...config.variables], outputHeaders: [...(config.outputHeaders ?? [])] } : undefined
  const scriptOutputs = new Set(script?.outputHeaders.map(name => name.toLowerCase()))
  const sentHeaders = headers.filter(h => !scriptOutputs.has(h.name.trim().toLowerCase()))
  const hasHeader = (name: string) => scriptOutputs.has(name.toLowerCase()) || sentHeaders.some(h => h.enabled && h.name.trim().toLowerCase() === name.toLowerCase())
  if (contentType && !hasHeader('Content-Type')) sentHeaders.push({ enabled: true, name: 'Content-Type', value: contentType })
  const useAuth = !hasHeader('Authorization')
  if (useAuth && credentials.type === 'bearer') sentHeaders.push({ enabled: true, name: 'Authorization', value: `Bearer ${credentials.token ?? ''}` })
  const snapshot: DebugDraft = {
    method: requestMethod, url: buildUrl(base, path, params, [], unchanged), query, headers: sentHeaders,
    bodyMode: requestBodyType, body: requestBodyType === 'urlencoded' ? encodeRows(form, unchanged) : text,
    sendMode: mode, includeCookies: cookies, projectId, environment, preRequest: script ?? emptyPreRequest(),
    basicAuth: useAuth && credentials.type === 'basic' ? { username: credentials.username ?? '', password: credentials.password ?? '' } : undefined,
    encodeComponents: true,
  }
  const accountId = currentUser.value?.id
  const source = { name: props.endpoint.name || `${requestMethod} ${path}` }
  const started = Date.now()
  let generatedHeaders: string[] | undefined
  let sent = false

  sending.value = true
  result.value = null
  resultMode.value = mode
  scriptLogs.value = []
  scriptError.value = ''
  try {
    const references = [...new Set([...requestVariables(snapshot), ...(script?.variables ?? [])])]
    const values = references.length ? await resolveProjectVariables(projectId, environment, references) : undefined
    const payload = buildDebugRequest(snapshot, values ? replaceVariables(values) : undefined)
    if (script) {
      const prepared = await prepareScriptedRequest(script, payload, values)
      scriptLogs.value = prepared.logs
      if (!prepared.ok) throw new Error(prepared.error)
      payload.headers = prepared.headers
      generatedHeaders = prepared.generatedHeaders
    }
    sent = true
    result.value = mode === 'browser'
      ? await sendBrowserHttpRequest(payload, cookies)
      : await sendHttpRequest(payload)
    resultTab.value = 'body'
  } catch (e) {
    if (script) scriptError.value = errMsg(e)
    else ElMessage.error(errMsg(e))
  } finally {
    sending.value = false
    if (sent && accountId && accountId === currentUser.value?.id) {
      try {
        addHistory(historyKey(accountId), { id: newHistoryId(started), createdAt: started, draft: snapshot,
          status: result.value?.status || undefined, durationMs: result.value?.durationMs ?? Date.now() - started,
          generatedHeaders, source })
      } catch (e) { ElMessage.warning(`调试历史未保存：${errMsg(e)}`) }
    }
  }
}

function resetBody() {
  const b = props.endpoint.request?.body
  if (!b) return
  if (b.type === 'json') bodyText.value = b.example !== undefined && b.example !== null ? JSON.stringify(b.example, null, 2) : ''
  if (b.type === 'raw') bodyText.value = b.rawText || ''
}

const prettyBody = computed(() => {
  const r = result.value
  if (!r || !r.ok) return ''
  const t = r.body || ''
  try {
    return JSON.stringify(JSON.parse(t), null, 2)
  } catch {
    return t
  }
})

const statusClass = computed(() => {
  const s = result.value?.status || 0
  if (s >= 200 && s < 300) return 'st-ok'
  if (s >= 300 && s < 400) return 'st-redirect'
  if (s >= 400 && s < 500) return 'st-warn'
  return 'st-err'
})

async function copyBody() {
  if (await copyText(prettyBody.value)) ElMessage.success('已复制响应体')
}
</script>

<template>
  <div class="tryit">
    <div class="form-card">
      <h3 class="section-title">请求配置</h3>

      <div class="send-mode">
        <el-radio-group v-model="sendMode" :disabled="sending" aria-label="发送方式">
          <el-radio-button value="browser">浏览器发送（本机 / VPN）</el-radio-button>
          <el-radio-button value="server">服务器发送</el-radio-button>
        </el-radio-group>
        <div class="field-hint" v-if="sendMode === 'browser'">
          直接使用本机网络和 VPN 访问接口，目标接口需要允许本站跨域访问。浏览器模式会自动取消 Cookie、Referer 和 sec-* 请求头。
        </div>
        <div class="field-hint" v-else>由服务器代发请求，使用服务器的网络环境。</div>
        <template v-if="sendMode === 'browser'">
          <el-checkbox v-model="includeCookies" :disabled="sending">携带目标站点 Cookie</el-checkbox>
          <div class="field-hint" v-if="includeCookies">
            由浏览器管理 Cookie，仍受 SameSite 和第三方 Cookie 策略限制；目标接口须允许携带凭据并明确允许本站来源。
          </div>
        </template>
      </div>

      <div class="inline-fields">
        <div class="inline-field">
          <label>请求方法</label>
          <span :class="['method', 'method-' + method]" style="height: 30px">{{ method }}</span>
        </div>
        <div class="inline-field grow">
          <label>Base URL</label>
          <el-input v-model="baseUrl" placeholder="https://api.example.com（可在项目设置中配置默认值）" class="mono" />
        </div>
      </div>

      <template v-if="auth.type === 'bearer' || auth.type === 'basic'">
        <div class="inline-fields" style="margin-top: 10px">
          <div v-if="auth.type === 'basic'" class="inline-field grow">
            <label>认证用户名</label>
            <VariableInput v-model="auth.username" :names="names" placeholder="HTTP Basic 用户名" />
          </div>
          <div class="inline-field grow">
            <label>{{ auth.type === 'bearer' ? 'Bearer Token' : '认证密码' }}</label>
            <VariableInput v-if="auth.type === 'bearer'" v-model="auth.token" :names="names" password placeholder="填写 Token 或选择变量" />
            <VariableInput v-else v-model="auth.password" :names="names" password placeholder="填写密码或选择变量" />
          </div>
        </div>
      </template>

      <template v-if="pathParams.length">
        <div class="sub-head" style="margin-top: 14px"><span class="sub-title">Path 参数</span></div>
        <div class="tryit-kv">
          <div v-for="p in pathParams" :key="p.name" class="tryit-kv-row">
            <code class="kv-name">{{ p.name }}</code>
            <VariableInput v-model="p.value" :names="names" size="small" placeholder="路径参数值" />
          </div>
        </div>
      </template>

      <div class="sub-head" style="margin-top: 14px">
        <span class="sub-title">Query 参数</span>
        <el-button size="small" text type="primary" @click="addRow(queryRows)"><el-icon><Plus /></el-icon>添加</el-button>
      </div>
      <table class="edit-table" v-if="queryRows.length">
        <thead>
          <tr>
            <th style="width: 44px">启用</th>
            <th style="width: 28%">名称</th>
            <th>值</th>
            <th style="width: 44px"></th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="(q, i) in queryRows" :key="i">
            <td class="center"><el-checkbox v-model="q.enabled" /></td>
            <td><el-input v-model="q.name" size="small" placeholder="参数名" /></td>
            <td><VariableInput v-model="q.value" :names="names" size="small" placeholder="参数值" /></td>
            <td class="center"><el-button text type="danger" size="small" @click="removeRow(queryRows, i)"><el-icon><Delete /></el-icon></el-button></td>
          </tr>
        </tbody>
      </table>

      <div class="sub-head" style="margin-top: 14px">
        <span class="sub-title">请求头</span>
        <el-button size="small" text type="primary" @click="addRow(headerRows)"><el-icon><Plus /></el-icon>添加</el-button>
      </div>
      <table class="edit-table" v-if="headerRows.length">
        <thead>
          <tr>
            <th style="width: 44px">启用</th>
            <th style="width: 28%">名称</th>
            <th>值</th>
            <th style="width: 44px"></th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="(h, i) in headerRows" :key="i">
            <td class="center"><el-checkbox v-model="h.enabled" /></td>
            <td><el-input v-model="h.name" size="small" placeholder="Header 名称" /></td>
            <td><VariableInput v-model="h.value" :names="names" size="small" placeholder="Header 值" /></td>
            <td class="center"><el-button text type="danger" size="small" @click="removeRow(headerRows, i)"><el-icon><Delete /></el-icon></el-button></td>
          </tr>
        </tbody>
      </table>
      <div class="field-hint" v-if="auth.type === 'bearer' || auth.type === 'basic'">
        已配置 {{ auth.type === 'bearer' ? 'Bearer Token' : 'HTTP Basic' }} 认证：若请求头中没有 Authorization，发送时会自动补充。
      </div>

      <template v-if="bodyType !== 'none'">
        <div class="sub-head" style="margin-top: 14px">
          <span class="sub-title">请求体（{{ endpoint.request.body.contentType || bodyType }}）</span>
          <el-button v-if="bodyType === 'json' || bodyType === 'raw'" size="small" text @click="resetBody"><el-icon><RefreshLeft /></el-icon>重置为示例</el-button>
        </div>
        <template v-if="bodyType === 'json' || bodyType === 'raw'">
          <el-input v-model="bodyText" type="textarea" :rows="9" class="mono" placeholder="请求体内容" spellcheck="false" />
        </template>
        <template v-else-if="bodyType === 'urlencoded'">
          <div class="tryit-kv">
            <div v-for="(f, i) in bodyFormRows" :key="i" class="tryit-kv-row">
              <el-checkbox v-model="f.enabled" />
              <el-input v-model="f.name" size="small" placeholder="字段名" style="width: 200px" />
              <VariableInput v-model="f.value" :names="names" size="small" placeholder="字段值" />
            </div>
            <div class="field-hint" v-if="!bodyFormRows.length">该接口没有定义表单字段，保存接口后会自动带出。</div>
          </div>
        </template>
        <el-alert v-else-if="bodyType === 'multipart'" type="info" :closable="false" title="multipart 文件表单暂不支持页面在线发送，可复制接口的 cURL 示例在终端执行。" />
      </template>

      <div v-if="scriptConfig?.enabled" class="field-hint">发送前会运行接口定义中的 Pre-request 脚本。</div>
      <el-alert v-if="scriptError" :title="scriptError" type="error" :closable="false" show-icon />
      <details v-if="scriptLogs.length">
        <summary>本次脚本日志（{{ scriptLogs.length }}）</summary>
        <pre class="resp-body mono">{{ scriptLogs.join('\n') }}</pre>
      </details>
      <div class="send-bar">
        <code class="send-url mono">{{ finalUrl || '请填写 Base URL' }}</code>
        <el-button type="primary" :loading="sending" @click="send">
          <el-icon><Promotion /></el-icon>{{ sendMode === 'browser' ? '浏览器发送' : '服务器发送' }}
        </el-button>
      </div>
    </div>

    <div class="form-card" v-if="result">
      <div class="result-head">
        <el-tag :type="resultMode === 'browser' ? 'primary' : 'info'" size="small">{{ resultMode === 'browser' ? '浏览器发送' : '服务器发送' }}</el-tag>
        <template v-if="result.ok">
          <span :class="['status-badge', statusClass]">{{ result.status }} {{ result.statusText }}</span>
          <span class="result-meta">耗时 {{ result.durationMs }} ms</span>
          <span class="result-meta">大小 {{ formatBytes(result.sizeBytes) }}</span>
          <span class="result-meta warn" v-if="result.truncated">响应体超过 2MB，已截断</span>
        </template>
        <template v-else>
          <span class="status-badge st-err">请求失败</span>
          <span class="result-meta">{{ result.error }}</span>
        </template>
      </div>

      <template v-if="result.ok">
        <el-tabs v-model="resultTab">
          <el-tab-pane label="响应体" name="body">
            <div class="resp-body-toolbar">
              <el-button size="small" text @click="copyBody"><el-icon><CopyDocument /></el-icon>复制</el-button>
            </div>
            <pre class="resp-body mono">{{ prettyBody || '（空响应体）' }}</pre>
          </el-tab-pane>
          <el-tab-pane :label="`响应头（${result.headers.length}）`" name="headers">
            <div class="field-hint" v-if="resultMode === 'browser'">仅显示浏览器允许读取的响应头；其他响应头需由目标接口通过 Access-Control-Expose-Headers 开放。</div>
            <table class="edit-table">
              <tbody>
                <tr v-for="(h, i) in result.headers" :key="i">
                  <td style="width: 34%; color: #6b7280">{{ h.name }}</td>
                  <td class="mono" style="word-break: break-all">{{ h.value }}</td>
                </tr>
              </tbody>
            </table>
          </el-tab-pane>
        </el-tabs>
      </template>
    </div>
  </div>
</template>
