<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { CopyDocument, Delete, Promotion, Upload } from '@element-plus/icons-vue'
import { errMsg, listProjects, parseCurl, resolveProjectVariables, sendHttpRequest } from '../api'
import { isBrowserAutoRemovedHeader, sendBrowserHttpRequest } from '../browserHttp'
import { addHistory, historyChangedEvent, historyKey, loadHistory, newHistoryId, writeHistory, type DebugHistoryEntry } from '../debugHistory'
import { buildDebugRequest, debugRequestUrl, emptyDraft, fromCurl, hasRedactedValues, methods, requestPayloadToCurl, requestVariables, type DebugDraft, type SendMode } from '../debugRequest'
import { copyText, formatBytes } from '../markdown'
import { emptyPreRequest, prepareScriptedRequest, scriptLimit } from '../preRequest'
import { replaceVariables, useVariableNames } from '../projectVariables'
import { currentUser } from '../session'
import type { HttpSendResult, Project } from '../types'
import VariableInput from '../components/VariableInput.vue'
import DebugRequestRows from '../components/DebugRequestRows.vue'
import ProjectEnvironmentSelect from '../components/ProjectEnvironmentSelect.vue'
import PreRequestEditor from '../components/PreRequestEditor.vue'
import SaveDebugRequestDialog from '../components/SaveDebugRequestDialog.vue'
import { useWorkspaceActivity } from '../workspace'

const isActive = useWorkspaceActivity()
const key = computed(() => currentUser.value ? historyKey(currentUser.value.id) : '')
const history = ref<DebugHistoryEntry[]>([])
const selectedId = ref('')
const historyCollapsed = ref(true)
const draft = ref(emptyDraft())
const sending = ref(false)
const requestTab = ref('query')
const responseTab = ref('body')
const result = ref<HttpSendResult>()
const resultMode = ref<SendMode>('browser')
const historyError = ref('')
const curlOpen = ref(false)
const curlExportOpen = ref(false)
const curlText = ref('')
const curlExportText = ref('')
const curlError = ref('')
const curlWarnings = ref<string[]>([])
const parsing = ref(false)
const saveOpen = ref(false)
const toSave = ref<DebugHistoryEntry>()
const scriptLogs = ref<string[]>([])
const projects = ref<Project[]>([])
const variableProject = computed(() => projects.value.find(p => p.id === draft.value.projectId))
const variableNames = useVariableNames(() => draft.value.projectId, () => draft.value.environment)
const withBody = computed(() => !['GET', 'HEAD'].includes(draft.value.method))
const hasReferences = computed(() => {
  try { return requestVariables(draft.value).length > 0 } catch { return false }
})
const prettyBody = computed(() => {
  const body = result.value?.body || ''
  try { return JSON.stringify(JSON.parse(body), null, 2) } catch { return body }
})
const selected = computed(() => history.value.find(entry => entry.id === selectedId.value))

function refreshHistory() {
  history.value = key.value ? loadHistory(key.value) : []
}
watch(key, refreshHistory, { immediate: true })

const autoDisabledBrowserHeaders = new WeakSet<object>()

function disableBrowserOnlyHeaders() {
  if (draft.value.sendMode === 'browser') {
    for (const row of draft.value.headers) {
      if (isBrowserAutoRemovedHeader(row.name)) {
        autoDisabledBrowserHeaders.add(row)
        row.enabled = false
      }
    }
    return
  }
  for (const row of draft.value.headers) {
    if (autoDisabledBrowserHeaders.has(row)) {
      row.enabled = true
      autoDisabledBrowserHeaders.delete(row)
    }
  }
}
watch(() => draft.value.headers, disableBrowserOnlyHeaders, { deep: true, immediate: true })
watch(() => draft.value.sendMode, disableBrowserOnlyHeaders, { immediate: true })
function syncHistory(event: StorageEvent) {
  if (event.storageArea === localStorage && (event.key === key.value || event.key === null)) refreshHistory()
}
function syncLocalHistory(event: Event) {
  if ((event as CustomEvent<string>).detail === key.value) refreshHistory()
}
function historyUrl(entry: DebugHistoryEntry) {
  try { return debugRequestUrl(entry.draft) } catch { return entry.draft.url }
}
let expirationTimer: ReturnType<typeof setInterval>
onMounted(() => {
  window.addEventListener('storage', syncHistory)
  window.addEventListener(historyChangedEvent, syncLocalHistory)
  expirationTimer = window.setInterval(refreshHistory, 60_000)
  void listProjects().then(value => { projects.value = value }).catch(() => {})
})
onUnmounted(() => {
  window.removeEventListener('storage', syncHistory)
  window.removeEventListener(historyChangedEvent, syncLocalHistory)
  window.clearInterval(expirationTimer)
})

function newRequest() {
  selectedId.value = ''
  draft.value = emptyDraft()
  result.value = undefined
  curlWarnings.value = []
  scriptLogs.value = []
  requestTab.value = 'query'
}

function restore(entry: DebugHistoryEntry) {
  if (sending.value) return
  selectedId.value = entry.id
  const preRequest = entry.draft.preRequest ?? emptyPreRequest()
  draft.value = { ...entry.draft, query: entry.draft.query.map(q => ({ ...q })), headers: entry.draft.headers.map(h => ({ ...h })),
    basicAuth: entry.draft.basicAuth ? { ...entry.draft.basicAuth } : undefined,
    preRequest: { ...preRequest, variables: [...preRequest.variables] } }
  result.value = undefined
  curlWarnings.value = []
  scriptLogs.value = []
  try {
    if (hasRedactedValues(buildDebugRequest(draft.value))) ElMessage.info('历史记录已脱敏，重新发送前请补填凭据')
  } catch { /* Invalid requests can be corrected in the editor. */ }
}

function removeHistory(id?: string) {
  if (!key.value) return
  try {
    history.value = writeHistory(key.value, id ? loadHistory(key.value).filter(entry => entry.id !== id) : [])
    if (!id || selectedId.value === id) selectedId.value = ''
    historyError.value = ''
  } catch (e) { historyError.value = errMsg(e) }
}

async function clearHistory() {
  try {
    await ElMessageBox.confirm('清空当前账号在此浏览器的调试历史？', '清空历史', { type: 'warning', confirmButtonText: '清空', cancelButtonText: '取消' })
  } catch { return }
  removeHistory()
}

async function openCurlExport() {
  try {
    const config = draft.value.preRequest
    const script = config.enabled ? config : undefined
    const names = [...new Set([...requestVariables(draft.value), ...(script?.variables ?? [])])]
    if (names.length && !draft.value.projectId) throw new Error('请先选择这些变量所属的项目')
    const values = names.length ? await resolveProjectVariables(draft.value.projectId, draft.value.environment, names) : undefined
    const payload = buildDebugRequest(draft.value, values ? replaceVariables(values) : undefined)
    if (script) {
      const prepared = await prepareScriptedRequest(script, payload, values)
      if (!prepared.ok) throw new Error(`Pre-request 脚本：${prepared.error}`)
      payload.headers = prepared.headers
    }
    curlExportText.value = requestPayloadToCurl(payload)
    curlExportOpen.value = true
  } catch (e) {
    ElMessage.warning(errMsg(e))
  }
}

async function copyCurl() {
  if (await copyText(curlExportText.value)) ElMessage.success('cURL 已复制')
  else ElMessage.warning('复制失败')
}

function openCurl() {
  curlText.value = ''
  curlError.value = ''
  curlOpen.value = true
}

async function importCurl() {
  if (!curlText.value.trim() || parsing.value) return
  parsing.value = true
  curlError.value = ''
  try {
    const parsed = await parseCurl(curlText.value, true)
    const next = fromCurl(parsed)
    const mode = draft.value.sendMode
    newRequest()
    draft.value = { ...next, sendMode: mode }
    curlWarnings.value = parsed.warnings ?? []
    requestTab.value = next.bodyMode === 'none' ? (next.headers.length ? 'headers' : 'query') : 'body'
    curlOpen.value = false
    curlText.value = ''
  } catch (e) { curlError.value = errMsg(e) }
  finally { parsing.value = false }
}

async function send() {
  if (sending.value) return
  const config = draft.value.preRequest
  const snapshot = { ...draft.value, query: draft.value.query.map(q => ({ ...q })), headers: draft.value.headers.map(h => ({ ...h })),
    basicAuth: draft.value.basicAuth ? { ...draft.value.basicAuth } : undefined,
    preRequest: { ...config, variables: [...config.variables] } }
  const accountKey = key.value
  const script = snapshot.preRequest.enabled ? snapshot.preRequest : undefined
  let names: string[]
  let historyDraft: DebugDraft
  try {
    if (script && (!script.source.trim() || script.source.length > scriptLimit)) throw new Error('请填写 Pre-request 脚本，最多 32000 个字符')
    names = [...new Set([...requestVariables(snapshot), ...(script?.variables ?? [])])]
    if (names.length && !snapshot.projectId) throw new Error('请选择这些变量所属的项目')
    historyDraft = snapshot
  } catch (e) { ElMessage.warning(errMsg(e)); return }

  sending.value = true
  result.value = undefined
  historyError.value = ''
  resultMode.value = snapshot.sendMode
  responseTab.value = 'body'
  scriptLogs.value = []
  let generatedHeaders: string[] | undefined
  const started = Date.now()
  try {
    const values = names.length ? await resolveProjectVariables(snapshot.projectId, snapshot.environment, names) : undefined
    const payload = buildDebugRequest(snapshot, values ? replaceVariables(values) : undefined)
    if (script) {
      const prepared = await prepareScriptedRequest(script, payload, values)
      scriptLogs.value = prepared.logs
      if (!prepared.ok) throw new Error(`Pre-request 脚本：${prepared.error}`)
      payload.headers = prepared.headers
      generatedHeaders = prepared.generatedHeaders
    }
    if (hasRedactedValues(payload)) throw new Error('请补填脱敏字段，或关闭对应请求头及参数后再发送')
    result.value = snapshot.sendMode === 'browser'
      ? await sendBrowserHttpRequest(payload, snapshot.includeCookies)
      : await sendHttpRequest(payload)
  } catch (e) {
    result.value = { ok: false, status: 0, statusText: '', headers: [], body: '', durationMs: Date.now() - started,
      sizeBytes: 0, truncated: false, error: errMsg(e) }
  } finally { sending.value = false }

  if (!accountKey || accountKey !== key.value) return
  try {
    const id = newHistoryId(started)
    history.value = addHistory(accountKey, { id, createdAt: started, draft: historyDraft,
      status: result.value.status || undefined, durationMs: result.value.durationMs, generatedHeaders })
    selectedId.value = id
  } catch (e) { historyError.value = errMsg(e) }
}

function saveSelected() {
  if (!selected.value) return
  toSave.value = selected.value
  saveOpen.value = true
}

async function copyResponse() {
  if (await copyText(prettyBody.value)) ElMessage.success('已复制响应体')
  else ElMessage.warning('复制失败')
}
</script>

<template>
  <div class="workbench">
    <div class="page-head">
      <h1 class="page-title">调试台</h1>
      <div class="workbench-actions">
        <el-button text @click="historyCollapsed = !historyCollapsed" :aria-expanded="!historyCollapsed">
          {{ historyCollapsed ? `请求历史${history.length ? `（${history.length}）` : ''}` : '收起历史' }}
        </el-button>
        <el-button :disabled="sending" @click="newRequest">新建请求</el-button>
        <el-button :disabled="sending" @click="openCurlExport">复制 cURL</el-button>
        <el-button :disabled="sending" @click="openCurl"><el-icon><Upload /></el-icon>导入 cURL</el-button>
      </div>
    </div>

    <div class="workbench-grid" :class="{ 'history-collapsed': historyCollapsed }">
      <aside v-if="!historyCollapsed" class="form-card history-card" aria-label="请求历史">
        <div class="history-heading">
          <h2 class="section-title">请求历史</h2>
          <el-button text type="danger" size="small" :disabled="!history.length || sending" @click="clearHistory">清空历史</el-button>
        </div>
        <div class="field-hint">此浏览器 · 保留 7 天</div>
        <p v-if="!history.length" class="history-empty">暂无请求记录</p>
        <ul v-else class="history-list">
          <li v-for="entry in history" :key="entry.id" :class="{ selected: entry.id === selectedId }" :title="historyUrl(entry)">
            <button type="button" class="history-item" :disabled="sending" :aria-pressed="entry.id === selectedId" @click="restore(entry)">
              <span><strong>{{ entry.draft.method }}</strong> <span class="muted">{{ entry.status ?? '失败' }}</span></span>
              <code>{{ historyUrl(entry) }}</code>
              <code v-if="entry.source" class="history-source">接口 · {{ entry.source.name }}</code>
              <small class="muted">{{ new Date(entry.createdAt).toLocaleString() }} · {{ entry.durationMs }} ms</small>
            </button>
            <el-button text size="small" :aria-label="`删除历史记录 ${entry.draft.method} ${entry.draft.url}`" :disabled="sending" @click="removeHistory(entry.id)">
              <el-icon><Delete /></el-icon>
            </el-button>
          </li>
        </ul>
        <el-button v-if="selected" text type="primary" :disabled="sending" @click="saveSelected">保存为接口</el-button>
        <el-alert v-if="historyError" :title="historyError" type="warning" :closable="false" show-icon />
      </aside>

      <div class="workbench-main">
        <section class="form-card request-card" v-loading="sending">
          <form class="request-address" @submit.prevent="send">
            <el-select v-model="draft.method" aria-label="HTTP 方法">
              <el-option v-for="method in methods" :key="method" :label="method" :value="method" />
            </el-select>
            <el-input v-model="draft.url" class="mono" aria-label="请求 URL" placeholder="https://api.example.com/orders" />
            <el-button type="primary" native-type="submit" :loading="sending" :disabled="!draft.url.trim()">
              <el-icon><Promotion /></el-icon>发送请求
            </el-button>
          </form>
          <div class="workbench-actions send-options">
            <el-radio-group v-model="draft.sendMode" aria-label="发送方式">
              <el-radio-button value="browser">浏览器发送（本机 / VPN）</el-radio-button>
              <el-radio-button value="server">服务器发送</el-radio-button>
            </el-radio-group>
            <el-checkbox v-if="draft.sendMode === 'browser'" v-model="draft.includeCookies">携带目标站点 Cookie</el-checkbox>
          </div>
          <p v-if="draft.sendMode === 'browser'" class="field-hint">目标接口需允许本站跨域访问（CORS）。浏览器模式会自动取消 Cookie、Referer 和 sec-* 请求头，Cookie 请使用上方选项携带。</p>
          <div v-if="hasReferences || draft.projectId || draft.preRequest.enabled" class="workbench-actions variable-scope">
            <el-select v-model="draft.projectId" aria-label="变量来源项目" placeholder="选择变量来源项目" clearable :value-on-clear="''" @change="draft.environment = ''">
              <el-option v-for="item in projects" :key="item.id" :label="item.name" :value="item.id" />
            </el-select>
            <ProjectEnvironmentSelect v-if="variableProject" v-model="draft.environment" :project="variableProject" />
          </div>
          <el-alert v-for="(warning, i) in curlWarnings" :key="i" :title="warning" type="warning" show-icon @close="curlWarnings.splice(i, 1)" />
          <el-tabs v-model="requestTab">
            <el-tab-pane label="Query 参数" name="query">
              <div class="field-hint query-hint">这里填写的参数会附加到上方 URL。</div>
              <DebugRequestRows v-model="draft.query" label="参数" :names="variableNames" />
            </el-tab-pane>
            <el-tab-pane label="请求头" name="headers">
              <div v-if="draft.basicAuth" class="inline-fields">
                <div class="inline-field"><label>Basic 用户名</label><VariableInput v-model="draft.basicAuth.username" :names="variableNames" /></div>
                <div class="inline-field"><label>Basic 密码</label><VariableInput v-model="draft.basicAuth.password" :names="variableNames" password /></div>
                <el-button text @click="draft.basicAuth = undefined">移除 Basic 认证</el-button>
              </div>
              <DebugRequestRows v-model="draft.headers" label="请求头" :names="variableNames" />
            </el-tab-pane>
            <el-tab-pane label="请求体" name="body">
              <p v-if="!withBody" class="field-hint">{{ draft.method }} 请求不发送请求体。</p>
              <template v-else>
                <el-radio-group v-model="draft.bodyMode" aria-label="请求体格式" size="small">
                  <el-radio-button value="none">无</el-radio-button>
                  <el-radio-button value="json">JSON</el-radio-button>
                  <el-radio-button value="urlencoded">表单</el-radio-button>
                  <el-radio-button value="raw">原始文本</el-radio-button>
                </el-radio-group>
                <el-input v-if="draft.bodyMode !== 'none'" v-model="draft.body" type="textarea" :rows="7" spellcheck="false"
                  class="mono body-input" aria-label="请求体内容" :placeholder="draft.bodyMode === 'urlencoded' ? 'name=value&other=value' : '填写请求体内容'" />
              </template>
            </el-tab-pane>
            <el-tab-pane label="Pre-request 脚本" name="script">
              <PreRequestEditor v-model="draft.preRequest" :names="variableNames" :ready="!!draft.projectId" />
              <p v-if="draft.preRequest.source" class="field-hint">脚本源码随请求存入本机历史。</p>
              <details v-if="scriptLogs.length" class="script-logs">
                <summary>本次脚本日志（{{ scriptLogs.length }}）</summary>
                <pre class="resp-body mono">{{ scriptLogs.join('\n') }}</pre>
              </details>
            </el-tab-pane>
          </el-tabs>
        </section>

        <section v-if="result" class="form-card" aria-label="响应">
          <div class="result-head">
            <el-tag size="small" :type="resultMode === 'browser' ? 'primary' : 'info'">{{ resultMode === 'browser' ? '浏览器发送' : '服务器发送' }}</el-tag>
            <template v-if="result.ok">
              <span :class="['status-badge', result.status < 300 ? 'st-ok' : result.status < 400 ? 'st-redirect' : result.status < 500 ? 'st-warn' : 'st-err']">{{ result.status }} {{ result.statusText }}</span>
              <span class="result-meta">{{ result.durationMs }} ms</span>
              <span class="result-meta">{{ formatBytes(result.sizeBytes) }}</span>
              <span v-if="result.truncated" class="result-meta warn">响应体超过 2 MB，已截断</span>
            </template>
            <span v-else class="status-badge st-err">请求失败</span>
          </div>
          <el-alert v-if="!result.ok" :title="result.error || '请求失败'" type="error" :closable="false" show-icon />
          <el-tabs v-else v-model="responseTab">
            <el-tab-pane label="响应体" name="body">
              <div class="resp-body-toolbar"><el-button text size="small" @click="copyResponse"><el-icon><CopyDocument /></el-icon>复制</el-button></div>
              <pre class="resp-body mono">{{ prettyBody || '（空响应体）' }}</pre>
            </el-tab-pane>
            <el-tab-pane :label="`响应头（${result.headers.length}）`" name="headers">
              <table class="edit-table response-headers"><tbody>
                <tr v-for="(header, i) in result.headers" :key="i"><td>{{ header.name }}</td><td class="mono">{{ header.value }}</td></tr>
              </tbody></table>
            </el-tab-pane>
          </el-tabs>
        </section>
      </div>
    </div>

    <el-dialog v-if="isActive" v-model="curlExportOpen" title="当前请求的 cURL" width="min(820px, 94vw)">
      <el-input v-model="curlExportText" type="textarea" :rows="7" class="mono" readonly spellcheck="false" aria-label="生成的 cURL" />
      <template #footer>
        <el-button @click="curlExportOpen = false">关闭</el-button>
        <el-button type="primary" @click="copyCurl"><el-icon><CopyDocument /></el-icon>复制 cURL</el-button>
      </template>
    </el-dialog>
    <el-dialog v-if="isActive" v-model="curlOpen" title="导入 cURL" width="min(680px, 94vw)" :close-on-press-escape="!parsing" :close-on-click-modal="false" :show-close="!parsing">
      <el-input v-model="curlText" aria-label="cURL 命令" type="textarea" :rows="8" class="mono" spellcheck="false" placeholder="粘贴 cURL 命令" />
      <el-alert v-if="curlError" :title="curlError" type="error" :closable="false" show-icon />
      <template #footer>
        <el-button :disabled="parsing" @click="curlOpen = false">取消</el-button>
        <el-button type="primary" :loading="parsing" :disabled="!curlText.trim()" @click="importCurl">导入请求</el-button>
      </template>
    </el-dialog>
    <SaveDebugRequestDialog v-if="isActive && saveOpen && toSave" v-model="saveOpen" :draft="toSave.draft" :generated-headers="toSave.generatedHeaders" />
  </div>
</template>

<style scoped>
.workbench-grid { display: grid; grid-template-columns: 280px minmax(0, 1fr); gap: 16px; align-items: start; }
.workbench-grid.history-collapsed { grid-template-columns: minmax(0, 1fr); }
.workbench-main { min-width: 0; }
.workbench-actions { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
.workbench-actions :deep(.el-button + .el-button) { margin-left: 0; }
.history-card { padding: 14px; }
.history-heading { display: flex; align-items: center; justify-content: space-between; }
.history-heading .section-title { margin: 0; }
.history-empty { padding: 14px 0 0; color: var(--pc-text-3); }
.history-list { list-style: none; margin: 12px 0; padding: 0; max-height: 62vh; overflow-y: auto; }
.history-list li { display: flex; align-items: center; border-radius: 8px; }
.history-list li:hover, .history-list li.selected { background: var(--pc-bg); }
.history-item { display: grid; gap: 3px; min-width: 0; flex: 1; padding: 8px; border: 0; text-align: left; color: var(--pc-text); background: none; cursor: pointer; }
.history-item code { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.request-address { display: grid; grid-template-columns: 105px minmax(0, 1fr) auto; gap: 8px; }
.send-options, .variable-scope, .body-input { margin-top: 12px; }
.variable-scope > :deep(.el-select:first-child) { width: 190px; }
.query-hint { margin-bottom: 8px; }
.script-logs { margin-top: 12px; }
.response-headers td { overflow-wrap: anywhere; }
.response-headers td:first-child { width: 34%; }
@media (max-width: 860px) {
  .workbench-grid { grid-template-columns: minmax(0, 1fr); }
  .history-card { order: 1; }
  .history-list { max-height: 240px; }
}
</style>
