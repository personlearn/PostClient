<script setup lang="ts">
import { computed, onActivated, ref, watch } from 'vue'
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
  getProject,
  getProjectDoc,
  importJsonl,
  listEndpoints,
} from '../api'
import type { EndpointSummary, ImportResult, Project } from '../types'
import CurlImportDialog from '../components/CurlImportDialog.vue'
import ProjectFormDialog from '../components/ProjectFormDialog.vue'
import ProjectVariablesDialog from '../components/ProjectVariablesDialog.vue'
import MarkdownView from '../components/MarkdownView.vue'
import { canEditEndpoints, canViewDocuments, isAdmin } from '../session'

import ProjectEnvironmentSelect from '../components/ProjectEnvironmentSelect.vue'
import { useProjectEnvironment } from '../projectEnvironment'
import { useWorkspacePage } from '../workspace'

const route = useRoute()
const router = useRouter()
const store = useProjectStore()

const projectId = computed(() => String(route.params.id))
const editable = computed(() => canEditEndpoints(projectId.value))
const documentsVisible = computed(() => canViewDocuments(projectId.value))
const project = ref<Project | null>(null)
const { environment } = useProjectEnvironment(project)
const endpoints = ref<EndpointSummary[]>([])
const loading = ref(false)
const projectDocPage = computed(() => route.query.tab === 'doc')
const { isActive, invalidate } = useWorkspacePage({ label: () => project.value
  ? `${projectDocPage.value ? '接口文档' : '接口列表'} · ${project.value.name}` : undefined })

function projectPage(doc: boolean) {
  return { name: 'project', params: { id: projectId.value }, query: doc ? { tab: 'doc' } : {} }
}

const keyword = ref('')
const filterGroup = ref('')
const filterTags = ref<string[]>([])
const docTags = ref<string[]>([])
const filterMethod = ref('')
const METHODS = ['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'HEAD', 'OPTIONS']

const curlDialog = ref(false)
const projectDialog = ref(false)
const variablesDialog = ref(false)

const maskSecrets = ref(false)
const projectDoc = ref('')
const docLoading = ref(false)

const importDialog = ref(false)
const importText = ref('')
const importMode = ref<'merge' | 'replace'>('merge')
const importing = ref(false)
const importFileInput = ref<HTMLInputElement | null>(null)

function pickImportFile() {
  importFileInput.value?.click()
}

const groups = computed(() => Array.from(new Set(endpoints.value.map((e) => e.tag || '').filter(Boolean))))
const tags = computed(() => Array.from(new Set(endpoints.value.flatMap(e => e.tags ?? []))).sort())

const filtered = computed(() =>
  endpoints.value.filter((e) => {
    if (filterMethod.value && e.method !== filterMethod.value) return false
    if (filterGroup.value && (e.tag || '') !== filterGroup.value) return false
    if (!filterTags.value.every(label => e.tags?.includes(label))) return false
    const kw = keyword.value.trim().toLowerCase()
    if (kw) {
      const hay = `${e.name} ${e.path} ${e.summary || ''} ${e.tag || ''} ${(e.tags ?? []).join(' ')}`.toLowerCase()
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
    if (isActive.value) router.replace('/')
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

onActivated(async () => {
  await loadProject()
  if (!project.value || !isActive.value) return
  await loadEndpoints()
  if (projectDocPage.value && isActive.value) void loadDoc(true)
})

let docRequest = 0
async function loadDoc(keepPreview = false) {
  if (!project.value) return
  const request = ++docRequest
  const id = projectId.value
  docLoading.value = true
  if (!keepPreview) projectDoc.value = ''
  try {
    const doc = await getProjectDoc(id, maskSecrets.value, docTags.value, environment.value || undefined)
    if (request === docRequest && id === projectId.value) projectDoc.value = doc
  } catch (e) {
    if (request === docRequest && id === projectId.value) ElMessage.error(errMsg(e))
  } finally {
    if (request === docRequest) docLoading.value = false
  }
}

watch([maskSecrets, docTags, environment], () => {
  if (projectDocPage.value && isActive.value) loadDoc()
})

async function copyDoc() {
  if (await copyText(projectDoc.value)) ElMessage.success('已复制 Markdown 文档')
}

async function download(format: 'md' | 'zip' | 'jsonl') {
  if (!project.value) return
  try {
    const selected = format === 'jsonl' ? undefined : environment.value || undefined
    const suffix = selected ? `-${selected.replace(/[<>:"/\\|?*]/g, '_')}` : ''
    const nameMap: Record<string, string> = {
      md: `${project.value.key}${suffix}-api.md`,
      zip: `${project.value.key}${suffix}-docs.zip`,
      jsonl: `${project.value.key}-endpoints.jsonl`,
    }
    await downloadProjectExport(projectId.value, format, maskSecrets.value, nameMap[format], docTags.value, selected)
  } catch (e) {
    ElMessage.error(errMsg(e))
  }
}

async function removeEndpoint(e: EndpointSummary) {
  if (!editable.value) return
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
    invalidate(projectPage(true))
  } catch (err) {
    ElMessage.error(errMsg(err))
  }
}

function openEndpoint(e: EndpointSummary, tab?: string) {
  router.push({ path: `/endpoints/${e.id}`, query: tab ? { tab } : undefined })
}
function newEndpoint() {
  if (!editable.value) return
  router.push(`/projects/${projectId.value}/endpoints/new`)
}
function onCurlSaved() {
  loadEndpoints()
  if (project.value) project.value = { ...project.value, endpointCount: (project.value.endpointCount ?? 0) + 1 }
}
function onProjectSaved(p: Project) {
  project.value = p
  if (projectDocPage.value && isActive.value) void loadDoc()
  else projectDoc.value = ''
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
  if (!editable.value) return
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
        <el-button v-if="isAdmin" @click="variablesDialog = true">环境变量</el-button>
        <el-button v-if="isAdmin" @click="projectDialog = true"><el-icon><Edit /></el-icon>编辑项目</el-button>
        <el-button v-if="editable" @click="curlDialog = true"><el-icon><Upload /></el-icon>从 cURL 导入</el-button>
        <el-button v-if="editable" type="primary" @click="newEndpoint"><el-icon><Plus /></el-icon>新建接口</el-button>
        <el-button v-if="documentsVisible" @click="router.push({ name: 'documents', params: { projectId: projectId } })"><el-icon><Document /></el-icon>文档管理</el-button>
      </div>
    </div>

    <div class="project-section-nav" aria-label="项目页面">
      <router-link v-for="doc in [false, true]" :key="String(doc)" v-slot="{ href, navigate }" :to="projectPage(doc)" custom>
        <a :href="href" :aria-current="doc === projectDocPage ? 'page' : undefined" @click="navigate">{{ doc ? '接口文档与导出' : '接口列表' }}</a>
      </router-link>
    </div>
    <section v-if="!projectDocPage" aria-label="接口列表">
        <div class="toolbar">
          <el-input v-model="keyword" clearable placeholder="搜索接口名称、路径、摘要或标签" style="width: 280px">
            <template #prefix><el-icon><Document /></el-icon></template>
          </el-input>
          <el-select v-model="filterGroup" clearable placeholder="全部分组" style="width: 150px">
            <el-option v-for="group in groups" :key="group" :label="group" :value="group" />
          </el-select>
          <el-select v-model="filterTags" multiple filterable collapse-tags clearable aria-label="筛选接口标签"
            placeholder="全部标签" style="width: 180px">
            <el-option v-for="label in tags" :key="label" :label="label" :value="label" />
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
            <el-button v-if="editable" type="primary" @click="curlDialog = true"><el-icon><Upload /></el-icon>从 cURL 导入</el-button>
            <el-button v-if="editable" @click="newEndpoint"><el-icon><Plus /></el-icon>新建接口</el-button>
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
              <div v-for="e in g.items" :key="e.id" class="endpoint-row">
                <span :class="['method', 'method-' + e.method]">{{ e.method }}</span>
                <div class="ep-main">
                  <div class="ep-name">
                    <router-link class="ep-name-link" :to="{ name: 'endpoint-detail', params: { id: e.id } }">{{ e.name }}</router-link>
                    <el-tag v-if="e.status === 'deprecated'" size="small" type="info" effect="plain">已废弃</el-tag>
                    <el-tag v-else-if="e.status === 'draft'" size="small" type="warning" effect="plain">草稿</el-tag>
                  </div>
                  <div class="ep-path mono">{{ e.path }}</div>
                  <div v-if="e.tags?.length" class="endpoint-labels">
                    <el-tag v-for="label in e.tags" :key="label" size="small" type="info" effect="plain">{{ label }}</el-tag>
                  </div>
                </div>
                <div class="ep-summary">{{ e.summary || '' }}</div>
                <div class="ep-updated">{{ formatTime(e.updatedAt) }}</div>
                <div class="ep-actions">
                  <el-button size="small" text @click="openEndpoint(e)"><el-icon><Document /></el-icon>查看</el-button>
                  <el-button size="small" text @click="openEndpoint(e, 'debug')"><el-icon><Monitor /></el-icon>调试</el-button>
                  <el-button v-if="editable" size="small" text @click="router.push({ name: 'endpoint-edit', params: { id: e.id } })"><el-icon><Edit /></el-icon>编辑</el-button>
                  <el-button v-if="editable" size="small" text type="danger" @click="removeEndpoint(e)"><el-icon><Delete /></el-icon></el-button>
                </div>
              </div>
            </div>
          </div>
        </div>
    </section>

    <section v-else aria-label="接口文档与导出">
        <div class="toolbar">
          <ProjectEnvironmentSelect v-model="environment" :project="project" />
          <el-select v-model="docTags" multiple filterable collapse-tags clearable aria-label="筛选文档标签"
            placeholder="按标签筛选文档" style="width: 200px">
            <el-option v-for="label in tags" :key="label" :label="label" :value="label" />
          </el-select>
          <el-checkbox v-model="maskSecrets">脱敏敏感请求头（Authorization / Cookie 等）</el-checkbox>
          <span class="toolbar-spacer"></span>
          <el-button size="small" :loading="docLoading" @click="loadDoc()"><el-icon><Refresh /></el-icon>刷新预览</el-button>
          <el-button size="small" type="primary" plain :disabled="!projectDoc" @click="copyDoc"><el-icon><CopyDocument /></el-icon>复制 Markdown</el-button>
          <el-button size="small" @click="download('md')"><el-icon><Download /></el-icon>下载 .md</el-button>
          <el-button size="small" @click="download('zip')"><el-icon><Download /></el-icon>下载 .zip 文档包</el-button>
          <el-button size="small" @click="download('jsonl')"><el-icon><Download /></el-icon>导出 .jsonl</el-button>
          <el-button v-if="editable" size="small" @click="openImportDialog"><el-icon><UploadFilled /></el-icon>导入 .jsonl</el-button>
        </div>
        <div class="doc-panel" v-loading="docLoading">
          <MarkdownView v-if="projectDoc" :source="projectDoc" />
          <el-empty v-else-if="!docLoading" description="暂无文档内容" />
        </div>
    </section>

    <!-- cURL 导入 -->
    <CurlImportDialog v-if="isActive && editable" v-model="curlDialog" :project-id="project.id" :group-suggestions="groups" :tag-suggestions="tags" @saved="onCurlSaved" />

    <!-- 编辑项目 -->
    <ProjectVariablesDialog v-if="isActive && isAdmin && variablesDialog" v-model="variablesDialog" :project="project" />
    <ProjectFormDialog v-if="isActive && isAdmin" v-model="projectDialog" :project="project" @saved="onProjectSaved" />

    <!-- JSONL 导入 -->
    <el-dialog v-if="isActive && editable" v-model="importDialog" title="导入 JSONL" width="720px" :close-on-click-modal="false">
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

<style scoped>
.project-section-nav { display: flex; align-items: center; gap: 18px; border-bottom: 1px solid var(--pc-border); margin-bottom: 16px; }
.project-section-nav a { color: var(--pc-text-2); padding: 8px 0; text-decoration: none; border-bottom: 2px solid transparent; }
.project-section-nav a[aria-current="page"] { color: var(--el-color-primary); border-bottom-color: currentColor; font-weight: 600; }
</style>
