<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import axios from 'axios'
import { ElMessage, ElMessageBox } from 'element-plus'
import { ArrowLeft, Check, CopyDocument, Delete, Refresh, Loading } from '@element-plus/icons-vue'
import {
  createEndpoint,
  deleteEndpoint,
  errMsg,
  getEndpoint,
  getEndpointDoc,
  getProject,
  getRevision,
  listEndpoints,
  listRevisions,
  restoreRevision,
  updateEndpoint,
} from '../api'
import { copyText, formatTime } from '../markdown'
import type { EndpointDetail, Project, RevisionInfo } from '../types'
import EndpointForm from '../components/EndpointForm.vue'
import MarkdownView from '../components/MarkdownView.vue'
import TryItPanel from '../components/TryItPanel.vue'

const route = useRoute()
const router = useRouter()

const loading = ref(true)
const saving = ref(false)
const project = ref<Project | null>(null)
const endpoint = ref<EndpointDetail | null>(null)
const tagSuggestions = ref<string[]>([])
const activeTab = ref<'edit' | 'doc' | 'debug' | 'history'>('edit')

const maskSecrets = ref(false)
const docContent = ref('')
const docLoading = ref(false)

const revisions = ref<RevisionInfo[]>([])
const revisionsLoading = ref(false)
const revisionPreview = ref({ visible: false, title: '', content: '' })

const isNew = computed(() => !endpoint.value?.id)

function blank(projectId: string): EndpointDetail {
  return {
    id: '',
    projectId,
    name: '',
    method: 'GET',
    path: '/',
    tag: undefined,
    summary: '',
    description: '',
    status: 'active',
    sortOrder: 0,
    version: 0,
    createdAt: '',
    updatedAt: '',
    request: { headers: [], pathParams: [], queryParams: [], body: { type: 'none' }, auth: { type: 'none' } },
    responses: [{ status: 200, description: '成功', headers: [] }],
  }
}

async function load() {
  loading.value = true
  docContent.value = ''
  revisions.value = []
  try {
    if (!route.params.id) {
      const pid = String(route.params.projectId)
      project.value = await getProject(pid)
      endpoint.value = blank(pid)
      tagSuggestions.value = Array.from(new Set((await listEndpoints(pid)).items.map((e) => e.tag || '').filter(Boolean)))
    } else {
      const ep = await getEndpoint(String(route.params.id))
      endpoint.value = ep
      project.value = await getProject(ep.projectId)
      tagSuggestions.value = Array.from(new Set((await listEndpoints(ep.projectId)).items.map((e) => e.tag || '').filter(Boolean)))
    }
    const qTab = String(route.query.tab || 'edit')
    activeTab.value = (['edit', 'doc', 'debug', 'history'].includes(qTab) ? qTab : 'edit') as any
    if (activeTab.value === 'doc') loadDoc()
    if (activeTab.value === 'history') loadRevisions()
  } catch (e) {
    ElMessage.error(errMsg(e))
    router.replace('/')
  } finally {
    loading.value = false
  }
}

onMounted(() => {
  load()
  window.addEventListener('keydown', onKeydown)
})
onUnmounted(() => window.removeEventListener('keydown', onKeydown))

watch(
  () => route.params.id,
  (id, old) => {
    if (id !== old && route.name === 'endpoint-edit') load()
  },
)

function onKeydown(e: KeyboardEvent) {
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') {
    e.preventDefault()
    save()
  }
}

function buildPayload(): EndpointDetail {
  const ep = JSON.parse(JSON.stringify(endpoint.value)) as EndpointDetail
  ep.responses = (ep.responses || []).map((r) => ({ ...r, status: Number(r.status) || 200 }))
  return ep
}

async function save() {
  const ep = endpoint.value
  if (!ep || saving.value) return
  if (!ep.name || !ep.name.trim()) {
    ElMessage.warning('请填写接口名称')
    activeTab.value = 'edit'
    return
  }
  if (!ep.path || !ep.path.trim()) {
    ElMessage.warning('请填写接口路径')
    activeTab.value = 'edit'
    return
  }
  saving.value = true
  try {
    const payload = buildPayload()
    if (!payload.id) {
      const created = await createEndpoint(payload.projectId || String(route.params.projectId), payload)
      ElMessage.success('接口已创建')
      endpoint.value = created
      if (route.name !== 'endpoint-edit') await router.replace(`/endpoints/${created.id}`)
      loadDoc()
      loadRevisions()
    } else {
      const updated = await updateEndpoint(payload.id, payload)
      endpoint.value = updated
      ElMessage.success(`已保存（v${updated.version}）`)
      loadDoc()
      loadRevisions()
    }
  } catch (e) {
    if (axios.isAxiosError(e) && e.response?.status === 409 && (e.response.data as any)?.current) {
      const data: any = e.response.data
      try {
        await ElMessageBox.confirm(data.error || '接口已被其他人修改', '保存冲突', {
          confirmButtonText: '加载最新版本（放弃我的修改）',
          cancelButtonText: '保留我的编辑',
          type: 'warning',
        })
        endpoint.value = data.current
        loadDoc()
        loadRevisions()
      } catch {
        /* 保留本地编辑 */
      }
    } else {
      ElMessage.error(errMsg(e))
    }
  } finally {
    saving.value = false
  }
}

async function removeEndpoint() {
  const ep = endpoint.value
  if (!ep?.id) return
  try {
    await ElMessageBox.confirm(`确定删除接口「${ep.name}」（${ep.method} ${ep.path}）吗？历史版本会一并删除，且不可恢复。`, '删除接口', {
      type: 'warning',
      confirmButtonText: '删除',
      cancelButtonText: '取消',
    })
  } catch {
    return
  }
  try {
    await deleteEndpoint(ep.id)
    ElMessage.success('接口已删除')
    router.replace(`/projects/${ep.projectId}`)
  } catch (e) {
    ElMessage.error(errMsg(e))
  }
}

async function loadDoc() {
  const ep = endpoint.value
  if (!ep?.id) {
    docContent.value = ''
    return
  }
  docLoading.value = true
  try {
    docContent.value = await getEndpointDoc(ep.id, maskSecrets.value)
  } catch (e) {
    ElMessage.error(errMsg(e))
  } finally {
    docLoading.value = false
  }
}

async function copyDoc() {
  if (await copyText(docContent.value)) ElMessage.success('已复制 Markdown 文档')
}

async function loadRevisions() {
  const ep = endpoint.value
  if (!ep?.id) {
    revisions.value = []
    return
  }
  revisionsLoading.value = true
  try {
    revisions.value = await listRevisions(ep.id)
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
    revisionPreview.value = { visible: true, title: `v${r.version} · ${formatTime(r.createdAt)}`, content: JSON.stringify(snap, null, 2) }
  } catch (e) {
    ElMessage.error(errMsg(e))
  }
}

async function restore(r: RevisionInfo) {
  const ep = endpoint.value
  if (!ep?.id) return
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
    endpoint.value = updated
    ElMessage.success(`已恢复为 v${r.version} 的内容（生成新版本 v${updated.version}）`)
    loadRevisions()
    loadDoc()
  } catch (e) {
    ElMessage.error(errMsg(e))
  }
}

watch(maskSecrets, () => {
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
        <span class="editor-title">{{ endpoint.id ? endpoint.name : '新建接口' }}</span>
        <el-tag v-if="endpoint.id" size="small" effect="plain">v{{ endpoint.version }}</el-tag>
        <el-tag v-else size="small" type="info" effect="plain">未保存</el-tag>
      </div>
      <div class="editor-top-actions">
        <el-button v-if="endpoint.id" text type="danger" @click="removeEndpoint">
          <el-icon><Delete /></el-icon>删除
        </el-button>
        <el-button type="primary" :loading="saving" @click="save">
          <el-icon><Check /></el-icon>保存（Ctrl+S）
        </el-button>
      </div>
    </div>

    <el-tabs v-model="activeTab" class="editor-tabs">
      <el-tab-pane label="接口定义" name="edit">
        <EndpointForm :model="endpoint" :tag-suggestions="tagSuggestions" />
      </el-tab-pane>

      <el-tab-pane label="接口文档" name="doc" lazy>
        <div class="doc-toolbar">
          <el-checkbox v-model="maskSecrets">脱敏敏感请求头</el-checkbox>
          <span class="toolbar-spacer"></span>
          <el-button size="small" :disabled="!endpoint.id" :loading="docLoading" @click="loadDoc">
            <el-icon><Refresh /></el-icon>刷新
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
        <el-alert
          v-if="!endpoint.id"
          type="info"
          :closable="false"
          title="当前接口尚未保存，调试使用你当前编辑的内容；建议先保存，方便复用并沉淀文档。"
          style="margin-bottom: 12px"
        />
        <TryItPanel :endpoint="endpoint" :project="project" />
      </el-tab-pane>

      <el-tab-pane label="变更历史" name="history" lazy>
        <div v-if="!endpoint.id" class="empty-hero small">
          <div class="empty-title">暂无历史版本</div>
          <div class="empty-desc">保存接口后会自动记录每一次变更，可随时查看或恢复。</div>
        </div>
        <div v-else class="history-panel">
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
            <el-table-column label="操作" width="170" align="right">
              <template #default="{ row }">
                <el-button size="small" text @click="viewRevision(row)">查看</el-button>
                <el-button size="small" text type="primary" @click="restore(row)">恢复此版本</el-button>
              </template>
            </el-table-column>
          </el-table>
        </div>
      </el-tab-pane>
    </el-tabs>

    <el-dialog v-model="revisionPreview.visible" :title="'历史版本快照 · ' + revisionPreview.title" width="740px">
      <pre class="resp-body mono" style="max-height: 62vh">{{ revisionPreview.content }}</pre>
    </el-dialog>
  </div>
</template>