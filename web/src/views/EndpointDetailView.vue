<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import { ArrowLeft, CopyDocument, Edit, Loading, Refresh } from '@element-plus/icons-vue'
import { errMsg, getEndpoint, getEndpointDoc, getProject, getRevision, listRevisions, restoreRevision } from '../api'
import { copyText, formatTime } from '../markdown'
import { canEditEndpoints } from '../session'
import type { EndpointDetail, Project, RevisionInfo } from '../types'
import MarkdownView from '../components/MarkdownView.vue'
import TryItPanel from '../components/TryItPanel.vue'
import ProjectEnvironmentSelect from '../components/ProjectEnvironmentSelect.vue'
import { useProjectEnvironment } from '../projectEnvironment'
import { useWorkspacePage } from '../workspace'

const route = useRoute()
const router = useRouter()
const loading = ref(true)
const project = ref<Project | null>(null)
const { environment, baseUrl } = useProjectEnvironment(project)
const endpoint = ref<EndpointDetail | null>(null)
const { isActive, revision } = useWorkspacePage({ label: () => endpoint.value?.name })
const editable = computed(() => !!project.value && canEditEndpoints(project.value.id))
const activeTab = computed({
  get: () => route.query.tab === 'debug' || route.query.tab === 'history' ? route.query.tab : 'doc',
  set: (tab: string) => {
    const query = { ...route.query }
    if (tab === 'doc') delete query.tab
    else query.tab = tab
    void router.replace({ query })
  },
})

const maskSecrets = ref(false)
const docContent = ref('')
const docLoading = ref(false)
const revisions = ref<RevisionInfo[]>([])
const revisionsLoading = ref(false)
const revisionPreview = ref({ visible: false, title: '', content: '' })

watch([() => route.params.id, revision], async ([id], _, onCleanup) => {
  if (route.name !== 'endpoint-detail' || typeof id !== 'string') return
  let current = true
  onCleanup(() => { current = false })
  loading.value = true
  endpoint.value = null
  project.value = null
  docContent.value = ''
  revisions.value = []
  revisionPreview.value.visible = false
  try {
    const item = await getEndpoint(id)
    const parent = await getProject(item.projectId)
    if (!current) return
    endpoint.value = item
    project.value = parent
    if (activeTab.value === 'doc') void loadDoc()
    if (activeTab.value === 'history') void loadRevisions()
  } catch (error) {
    if (!current) return
    ElMessage.error(errMsg(error))
    if (isActive.value) void router.replace({ name: 'projects' })
  } finally {
    if (current) loading.value = false
  }
}, { immediate: true })

let docRequest = 0
async function loadDoc() {
  const ep = endpoint.value
  if (!ep?.id) {
    docContent.value = ''
    return
  }
  const request = ++docRequest
  docLoading.value = true
  docContent.value = ''
  try {
    const content = await getEndpointDoc(ep.id, maskSecrets.value, environment.value || undefined)
    if (request === docRequest && endpoint.value?.id === ep.id) docContent.value = content
  } catch (e) {
    if (request === docRequest && endpoint.value?.id === ep.id) ElMessage.error(errMsg(e))
  } finally {
    if (request === docRequest) docLoading.value = false
  }
}

async function copyDoc() {
  if (await copyText(docContent.value)) ElMessage.success('已复制 Markdown 文档')
}

async function copyPreRequest() {
  const source = endpoint.value?.request.preRequest?.source
  if (!source) return
  if (await copyText(source)) ElMessage.success('已复制 Pre-request 脚本')
  else ElMessage.warning('复制失败')
}

async function loadRevisions() {
  const ep = endpoint.value
  if (!ep?.id) {
    revisions.value = []
    return
  }
  revisionsLoading.value = true
  try {
    const items = await listRevisions(ep.id)
    if (endpoint.value?.id === ep.id) revisions.value = items
  } catch (e) {
    ElMessage.error(errMsg(e))
  } finally {
    revisionsLoading.value = false
  }
}

async function viewRevision(r: RevisionInfo) {
  const ep = endpoint.value
  if (!ep?.id) return
  try {
    const snap = await getRevision(ep.id, r.id)
    if (endpoint.value?.id !== ep.id) return
    revisionPreview.value = { visible: true, title: `v${r.version} · ${formatTime(r.createdAt)}`, content: JSON.stringify(snap, null, 2) }
  } catch (e) {
    ElMessage.error(errMsg(e))
  }
}

async function restore(r: RevisionInfo) {
  const ep = endpoint.value
  if (!ep || !editable.value) return
  try {
    await ElMessageBox.confirm(`确定将接口恢复到 v${r.version} 的内容吗？当前内容会先保存为历史版本，可随时再次恢复。`, '恢复历史版本', {
      type: 'warning',
      confirmButtonText: '恢复',
      cancelButtonText: '取消',
    })
  } catch {
    return
  }
  try {
    const updated = await restoreRevision(ep.id, r.id)
    if (endpoint.value?.id !== ep.id) return
    endpoint.value = updated
    ElMessage.success(`已恢复为 v${r.version} 的内容（生成新版本 v${updated.version}）`)
    loadRevisions()
    loadDoc()
  } catch (e) {
    ElMessage.error(errMsg(e))
  }
}

watch([maskSecrets, environment], () => {
  if (activeTab.value === 'doc' && endpoint.value?.id) loadDoc()
})
watch(activeTab, (t) => {
  if (t === 'doc' && endpoint.value?.id) loadDoc()
  if (t === 'history' && endpoint.value?.id) loadRevisions()
})
</script>

<template>
  <div v-if="loading" class="loading-box">
    <el-icon class="is-loading"><Loading /></el-icon>&nbsp;加载中…
  </div>

  <div v-else-if="endpoint && project" class="editor-view">
    <div class="editor-top">
      <div class="editor-top-left">
        <el-button text @click="router.push(`/projects/${project.id}`)">
          <el-icon><ArrowLeft /></el-icon>{{ project.name }}
        </el-button>
        <span class="crumb-sep">/</span>
        <span class="editor-title">{{ endpoint.name }}</span>
        <el-tag v-if="endpoint.id" size="small" effect="plain">v{{ endpoint.version }}</el-tag>
        <el-tag v-for="label in endpoint.tags" :key="label" size="small" type="info" effect="plain">{{ label }}</el-tag>
      </div>
      <div class="editor-top-actions">
        <ProjectEnvironmentSelect v-model="environment" :project="project" />
        <el-button v-if="editable" type="primary" @click="router.push({ name: 'endpoint-edit', params: { id: endpoint.id } })">
          <el-icon><Edit /></el-icon>编辑接口
        </el-button>
      </div>
    </div>

    <el-tabs v-model="activeTab" class="editor-tabs">
      <el-tab-pane label="接口文档" name="doc" lazy>
        <div class="doc-toolbar">
          <el-checkbox v-model="maskSecrets">脱敏敏感请求头</el-checkbox>
          <span class="toolbar-spacer"></span>
          <el-button size="small" :disabled="!endpoint.id" :loading="docLoading" @click="loadDoc">
            <el-icon><Refresh /></el-icon>刷新
          </el-button>
          <el-button v-if="endpoint.request.preRequest?.enabled" size="small" @click="copyPreRequest">
            复制脚本
          </el-button>
          <el-button size="small" type="primary" plain :disabled="!docContent" @click="copyDoc">
            <el-icon><CopyDocument /></el-icon>复制 Markdown
          </el-button>
        </div>
        <div class="doc-panel" v-loading="docLoading">
          <template v-if="endpoint.id">
            <MarkdownView v-if="docContent" :source="docContent" />
            <el-empty v-else-if="!docLoading" description="暂无文档内容" />
          </template>
          <el-empty v-else description="请先保存接口，保存后自动生成 Markdown 文档" />
        </div>
      </el-tab-pane>

      <el-tab-pane label="在线调试" name="debug" lazy>
        <TryItPanel :endpoint="endpoint" :project-id="project.id" :default-base-url="baseUrl" :environment="environment" />
      </el-tab-pane>

      <el-tab-pane label="变更历史" name="history" lazy>
        <div class="history-panel">
          <el-table :data="revisions" v-loading="revisionsLoading" row-key="id">
            <el-table-column label="版本" width="90">
              <template #default="{ row }"><b>v{{ row.version }}</b></template>
            </el-table-column>
            <el-table-column label="接口名称" prop="name" min-width="180" />
            <el-table-column label="方法 + 路径" min-width="280">
              <template #default="{ row }">
                <span :class="['method', 'method-' + row.method]" style="margin-right: 8px">{{ row.method }}</span>
                <code class="ep-path-inline">{{ row.path }}</code>
              </template>
            </el-table-column>
            <el-table-column label="保存时间" width="170">
              <template #default="{ row }">{{ formatTime(row.createdAt) }}</template>
            </el-table-column>
            <el-table-column label="操作人" min-width="110">
              <template #default="{ row }">{{ row.changedBy || '—' }}</template>
            </el-table-column>
            <el-table-column label="变更备注" min-width="240">
              <template #default="{ row }">{{ row.changeNote || '—' }}</template>
            </el-table-column>
            <el-table-column label="操作" width="170" align="right">
              <template #default="{ row }">
                <el-button size="small" text @click="viewRevision(row)">查看</el-button>
                <el-button v-if="editable" size="small" text type="primary" @click="restore(row)">恢复此版本</el-button>
              </template>
            </el-table-column>
          </el-table>
        </div>
      </el-tab-pane>
    </el-tabs>

    <el-dialog v-if="isActive" v-model="revisionPreview.visible" :title="'历史版本快照 · ' + revisionPreview.title" width="740px">
      <pre class="resp-body mono" style="max-height: 62vh">{{ revisionPreview.content }}</pre>
    </el-dialog>
  </div>
</template>