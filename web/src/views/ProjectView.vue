<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import {
  ArrowLeft,
  Plus,
  Upload,
  Download,
  Refresh,
  CopyDocument,
  Edit,
  Delete,
  Document,
  Monitor,
  UploadFilled,
} from '@element-plus/icons-vue'
import { useProjectStore } from '../stores/project'
import { copyText, formatTime } from '../markdown'
import {
  deleteEndpoint,
  downloadProjectExport,
  errMsg,
  getEndpointDoc,
  getProject,
  getProjectDoc,
  importJsonl,
  listEndpoints,
} from '../api'
import type { EndpointSummary, ImportResult, Project } from '../types'
import CurlImportDialog from '../components/CurlImportDialog.vue'
import ProjectFormDialog from '../components/ProjectFormDialog.vue'
import MarkdownView from '../components/MarkdownView.vue'
import { isAdmin } from '../session'

const route = useRoute()
const router = useRouter()
const store = useProjectStore()

const projectId = computed(() => String(route.params.id))
const project = ref<Project | null>(null)
const endpoints = ref<EndpointSummary[]>([])
const loading = ref(false)
const activeTab = ref('list')

const keyword = ref('')
const filterTag = ref('')
const filterMethod = ref('')
const METHODS = ['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'HEAD', 'OPTIONS']

const curlDialog = ref(false)
const projectDialog = ref(false)

const maskSecrets = ref(false)
const projectDoc = ref('')
const docLoading = ref(false)

const docDrawer = ref(false)
const docDrawerTitle = ref('')
const docDrawerContent = ref('')

const importDialog = ref(false)
const importText = ref('')
const importMode = ref<'merge' | 'replace'>('merge')
const importing = ref(false)
const importFileInput = ref<HTMLInputElement | null>(null)

function pickImportFile() {
  importFileInput.value?.click()
}

const tags = computed(() => Array.from(new Set(endpoints.value.map((e) => e.tag || '').filter(Boolean))))

const filtered = computed(() =>
  endpoints.value.filter((e) => {
    if (filterMethod.value && e.method !== filterMethod.value) return false
    if (filterTag.value && (e.tag || '') !== filterTag.value) return false
    const kw = keyword.value.trim().toLowerCase()
    if (kw) {
      const hay = `${e.name} ${e.path} ${e.summary || ''} ${e.tag || ''}`.toLowerCase()
      if (!hay.includes(kw)) return false
    }
    return true
  }),
)

const grouped = computed(() => {
  const map = new Map<string, EndpointSummary[]>()
  for (const e of filtered.value) {
    const t = e.tag || '默认分组'
    if (!map.has(t)) map.set(t, [])
    map.get(t)!.push(e)
  }
  return Array.from(map.entries()).map(([tag, items]) => ({ tag, items }))
})

async function loadProject() {
  try {
    project.value = await getProject(projectId.value)
  } catch (e) {
    ElMessage.error(errMsg(e))
    router.replace('/')
  }
}

async function loadEndpoints() {
  loading.value = true
  try {
    endpoints.value = (await listEndpoints(projectId.value)).items
  } catch (e) {
    ElMessage.error(errMsg(e))
  } finally {
    loading.value = false
  }
}

async function loadAll() {
  keyword.value = ''
  filterTag.value = ''
  filterMethod.value = ''
  projectDoc.value = ''
  await loadProject()
  await loadEndpoints()
  if (activeTab.value === 'doc') loadDoc()
}

onMounted(loadAll)
watch(
  () => route.params.id,
  (id, old) => {
    if (id && id !== old) {
      activeTab.value = 'list'
      loadAll()
    }
  },
)

async function loadDoc() {
  if (!project.value) return
  docLoading.value = true
  try {
    projectDoc.value = await getProjectDoc(projectId.value, maskSecrets.value)
  } catch (e) {
    ElMessage.error(errMsg(e))
  } finally {
    docLoading.value = false
  }
}

watch(activeTab, (t) => {
  if (t === 'doc' && !projectDoc.value) loadDoc()
})
watch(maskSecrets, () => {
  if (activeTab.value === 'doc') loadDoc()
})

async function copyDoc() {
  if (await copyText(projectDoc.value)) ElMessage.success('已复制 Markdown 文档')
}

async function download(format: 'md' | 'zip' | 'jsonl') {
  if (!project.value) return
  try {
    const nameMap: Record<string, string> = {
      md: `${project.value.key}-api.md`,
      zip: `${project.value.key}-docs.zip`,
      jsonl: `${project.value.key}-endpoints.jsonl`,
    }
    await downloadProjectExport(projectId.value, format, maskSecrets.value, nameMap[format])
  } catch (e) {
    ElMessage.error(errMsg(e))
  }
}

async function showEndpointDoc(e: EndpointSummary) {
  try {
    docDrawerTitle.value = `${e.method} ${e.name}`
    docDrawerContent.value = ''
    docDrawer.value = true
    docDrawerContent.value = await getEndpointDoc(e.id, maskSecrets.value)
  } catch (err) {
    ElMessage.error(errMsg(err))
    docDrawer.value = false
  }
}

async function removeEndpoint(e: EndpointSummary) {
  try {
    await ElMessageBox.confirm(
      `确定删除接口「${e.name}」（${e.method} ${e.path}）吗？历史版本会一并删除，且不可恢复。`,
      '删除接口',
      { type: 'warning', confirmButtonText: '删除', cancelButtonText: '取消' },
    )
  } catch {
    return
  }
  try {
    await deleteEndpoint(e.id)
    ElMessage.success('接口已删除')
    loadEndpoints()
  } catch (err) {
    ElMessage.error(errMsg(err))
  }
}

function openEndpoint(e: EndpointSummary, tab?: string) {
  router.push({ path: `/endpoints/${e.id}`, query: tab ? { tab } : undefined })
}
function newEndpoint() {
  router.push(`/projects/${projectId.value}/endpoints/new`)
}
function onCurlSaved() {
  loadEndpoints()
  if (project.value) project.value = { ...project.value, endpointCount: (project.value.endpointCount ?? 0) + 1 }
}
function onProjectSaved(p: Project) {
  project.value = p
  store.load(true)
}

function openImportDialog() {
  importText.value = ''
  importMode.value = 'merge'
  importDialog.value = true
}
function onImportFile(ev: Event) {
  const input = ev.target as HTMLInputElement
  const file = input.files?.[0]
  if (!file) return
  const reader = new FileReader()
  reader.onload = () => {
    importText.value = String(reader.result || '')
  }
  reader.readAsText(file, 'utf-8')
  input.value = ''
}
async function doImport() {
  if (!importText.value.trim()) {
    ElMessage.warning('请粘贴 JSONL 内容或选择文件')
    return
  }
  importing.value = true
  try {
    const r: ImportResult = await importJsonl(projectId.value, importMode.value, importText.value)
    ElMessage.success(`导入完成：新增 ${r.created} 个，更新 ${r.updated} 个，删除 ${r.deleted} 个`)
    importDialog.value = false
    loadEndpoints()
    projectDoc.value = ''
  } catch (e) {
    ElMessage.error(errMsg(e))
  } finally {
    importing.value = false
  }
}
</script>

<template>
  <div class="project-view" v-if="project">
    <div class="project-head">
      <div class="project-head-left">
        <el-button text size="small" @click="router.push('/')">
          <el-icon><ArrowLeft /></el-icon> 全部项目
        </el-button>
        <div class="project-title-row">
          <h1 class="page-title">{{ project.name }}</h1>
          <el-tag size="small" effect="plain" round class="mono">{{ project.key }}</el-tag>
          <el-tag v-if="project.baseUrl" size="small" effect="plain" type="info" class="mono">{{ project.baseUrl }}</el-tag>
        </div>
        <p class="page-desc" v-if="project.description">{{ project.description }}</p>
      </div>
      <div class="project-head-actions">
        <el-button v-if="isAdmin" @click="projectDialog = true"><el-icon><Edit /></el-icon>编辑项目</el-button>
        <el-button @click="curlDialog = true"><el-icon><Upload /></el-icon>从 cURL 导入</el-button>
        <el-button type="primary" @click="newEndpoint"><el-icon><Plus /></el-icon>新建接口</el-button>
      </div>
    </div>

    <el-tabs v-model="activeTab" class="project-tabs">
      <el-tab-pane label="接口列表" name="list">
        <div class="toolbar">
          <el-input v-model="keyword" clearable placeholder="搜索接口名称、路径、摘要" style="width: 280px">
            <template #prefix><el-icon><Document /></el-icon></template>
          </el-input>
          <el-select v-model="filterTag" clearable placeholder="全部分组" style="width: 150px">
            <el-option v-for="t in tags" :key="t" :label="t" :value="t" />
          </el-select>
          <el-select v-model="filterMethod" clearable placeholder="全部方法" style="width: 130px">
            <el-option v-for="m in METHODS" :key="m" :label="m" :value="m" />
          </el-select>
          <span class="toolbar-spacer"></span>
          <span class="toolbar-count" v-if="endpoints.length">共 {{ endpoints.length }} 个接口<span v-if="filtered.length !== endpoints.length">，匹配 {{ filtered.length }} 个</span></span>
          <el-button text @click="loadEndpoints"><el-icon><Refresh /></el-icon></el-button>
        </div>

        <div v-if="!endpoints.length && !loading" class="empty-hero small">
          <div class="empty-title">这个项目还没有接口</div>
          <div class="empty-desc">点击「从 cURL 导入」粘贴浏览器复制出来的 curl 命令，或手动新建接口。</div>
          <div class="empty-actions">
            <el-button type="primary" @click="curlDialog = true"><el-icon><Upload /></el-icon>从 cURL 导入</el-button>
            <el-button @click="newEndpoint"><el-icon><Plus /></el-icon>新建接口</el-button>
          </div>
        </div>

        <div v-else-if="!grouped.length && !loading" class="empty-hero small">
          <div class="empty-title">没有匹配的接口</div>
          <div class="empty-desc">换个关键字或清空筛选条件试试。</div>
        </div>

        <div v-else class="endpoint-groups" v-loading="loading">
          <div v-for="g in grouped" :key="g.tag" class="endpoint-group">
            <div class="group-title">
              <span class="group-dot"></span>{{ g.tag }}<span class="group-count">{{ g.items.length }}</span>
            </div>
            <div class="endpoint-list">
              <div v-for="e in g.items" :key="e.id" class="endpoint-row" @click="openEndpoint(e)">
                <span :class="['method', 'method-' + e.method]">{{ e.method }}</span>
                <div class="ep-main">
                  <div class="ep-name">
                    {{ e.name }}
                    <el-tag v-if="e.status === 'deprecated'" size="small" type="info" effect="plain">已废弃</el-tag>
                    <el-tag v-else-if="e.status === 'draft'" size="small" type="warning" effect="plain">草稿</el-tag>
                  </div>
                  <div class="ep-path mono">{{ e.path }}</div>
                </div>
                <div class="ep-summary">{{ e.summary || '' }}</div>
                <div class="ep-updated">{{ formatTime(e.updatedAt) }}</div>
                <div class="ep-actions" @click.stop>
                  <el-button size="small" text @click="showEndpointDoc(e)"><el-icon><Document /></el-icon>文档</el-button>
                  <el-button size="small" text @click="openEndpoint(e, 'debug')"><el-icon><Monitor /></el-icon>调试</el-button>
                  <el-button size="small" text type="danger" @click="removeEndpoint(e)"><el-icon><Delete /></el-icon></el-button>
                </div>
              </div>
            </div>
          </div>
        </div>
      </el-tab-pane>

      <el-tab-pane label="文档与导出" name="doc">
        <div class="toolbar">
          <el-checkbox v-model="maskSecrets">脱敏敏感请求头（Authorization / Cookie 等）</el-checkbox>
          <span class="toolbar-spacer"></span>
          <el-button size="small" :loading="docLoading" @click="loadDoc"><el-icon><Refresh /></el-icon>刷新预览</el-button>
          <el-button size="small" type="primary" plain :disabled="!projectDoc" @click="copyDoc"><el-icon><CopyDocument /></el-icon>复制 Markdown</el-button>
          <el-button size="small" @click="download('md')"><el-icon><Download /></el-icon>下载 .md</el-button>
          <el-button size="small" @click="download('zip')"><el-icon><Download /></el-icon>下载 .zip 文档包</el-button>
          <el-button size="small" @click="download('jsonl')"><el-icon><Download /></el-icon>导出 .jsonl</el-button>
          <el-button size="small" @click="openImportDialog"><el-icon><UploadFilled /></el-icon>导入 .jsonl</el-button>
        </div>
        <div class="doc-panel" v-loading="docLoading">
          <MarkdownView v-if="projectDoc" :source="projectDoc" />
          <el-empty v-else-if="!docLoading" description="暂无文档内容" />
        </div>
      </el-tab-pane>
    </el-tabs>

    <!-- 单接口文档预览抽屉 -->
    <el-drawer v-model="docDrawer" :title="docDrawerTitle" size="52%">
      <MarkdownView v-if="docDrawerContent" :source="docDrawerContent" />
      <div v-else class="muted">加载中…</div>
    </el-drawer>

    <!-- cURL 导入 -->
    <CurlImportDialog v-model="curlDialog" :project-id="project.id" :tag-suggestions="tags" @saved="onCurlSaved" />

    <!-- 编辑项目 -->
    <ProjectFormDialog v-if="isAdmin" v-model="projectDialog" :project="project" @saved="onProjectSaved" />

    <!-- JSONL 导入 -->
    <el-dialog v-model="importDialog" title="导入 JSONL" width="720px" :close-on-click-modal="false">
      <div class="dialog-form">
        <div class="inline-fields">
          <div class="inline-field">
            <label>导入模式</label>
            <el-radio-group v-model="importMode">
              <el-radio value="merge">合并（按 方法 + 路径 更新或新增）</el-radio>
              <el-radio value="replace">替换（先清空当前项目全部接口）</el-radio>
            </el-radio-group>
          </div>
          <div class="inline-field">
            <el-button size="small" @click="pickImportFile">选择 .jsonl 文件</el-button>
            <input ref="importFileInput" type="file" accept=".jsonl,.ndjson,.txt,.json" style="display: none" @change="onImportFile" />
          </div>
        </div>
        <el-input
          v-model="importText"
          type="textarea"
          :rows="12"
          class="mono"
          placeholder="每行一个 JSON 对象，格式为导出时的 JSONL：{&quot;projectKey&quot;:&quot;xxx&quot;,&quot;endpoint&quot;:{...}}"
          spellcheck="false"
        />
        <div class="field-hint">整批导入在一个事务内完成：任意一行校验失败则全部回滚，不会写入部分数据。</div>
      </div>
      <template #footer>
        <el-button @click="importDialog = false">取消</el-button>
        <el-button type="primary" :loading="importing" @click="doImport">开始导入</el-button>
      </template>
    </el-dialog>
  </div>
</template>
