<script setup lang="ts">
import { computed, nextTick, onActivated, onDeactivated, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import axios from 'axios'
import { createEndpointWithConfirmation } from '../createEndpointWithConfirmation'
import { ElMessage, ElMessageBox } from 'element-plus'
import { ArrowLeft, Check, Delete, Loading } from '@element-plus/icons-vue'
import {
  deleteEndpoint,
  errMsg,
  getEndpoint,
  getProject,
  listEndpoints,
  updateEndpoint,
} from '../api'
import type { EndpointDetail, Project } from '../types'
import { canEditEndpoints } from '../session'
import EndpointForm from '../components/EndpointForm.vue'
import TryItPanel from '../components/TryItPanel.vue'
import ProjectEnvironmentSelect from '../components/ProjectEnvironmentSelect.vue'
import { useProjectEnvironment } from '../projectEnvironment'
import { useVariableNames } from '../projectVariables'
import { useWorkspacePage } from '../workspace'

const route = useRoute()
const router = useRouter()

const loading = ref(true)
const saving = ref(false)
const project = ref<Project | null>(null)
const { environment, baseUrl } = useProjectEnvironment(project)
const variableNames = useVariableNames(() => project.value?.id ?? '', () => environment.value)
const endpoint = ref<EndpointDetail | null>(null)
const groupSuggestions = ref<string[]>([])
const tagSuggestions = ref<string[]>([])
const activeTab = ref('edit')
const editable = computed(() => !!project.value && canEditEndpoints(project.value.id))
const original = ref('')
const { isActive, closeTo, invalidate } = useWorkspacePage({
  label: () => endpoint.value?.id ? `编辑 · ${endpoint.value.name}` : undefined,
  dirty: () => !!endpoint.value && !!original.value && JSON.stringify(endpoint.value) !== original.value,
  busy: () => saving.value,
})

function blank(projectId: string): EndpointDetail {
  return {
    id: '',
    projectId,
    name: '',
    method: 'GET',
    path: '/',
    tag: undefined,
    tags: [],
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

watch([() => route.name, () => route.params.id, () => route.params.projectId], async (_, __, onCleanup) => {
  if (route.name !== 'endpoint-edit' && route.name !== 'endpoint-new') return
  const id = route.params.id
  let current = true
  onCleanup(() => { current = false })
  loading.value = true
  endpoint.value = null
  project.value = null
  activeTab.value = 'edit'
  try {
    const item = typeof id === 'string' ? await getEndpoint(id) : blank(String(route.params.projectId))
    const parent = await getProject(item.projectId)
    if (!current) return
    if (!canEditEndpoints(parent.id)) {
      ElMessage.warning('没有此项目的接口编辑权限')
      await closeTo(item.id
        ? { name: 'endpoint-detail', params: { id: item.id } }
        : { name: 'project', params: { id: parent.id } }, true)
      return
    }
    const { items } = await listEndpoints(parent.id)
    if (!current) return
    project.value = parent
    endpoint.value = item
    groupSuggestions.value = Array.from(new Set(items.map(e => e.tag || '').filter(Boolean)))
    tagSuggestions.value = Array.from(new Set(items.flatMap(e => e.tags ?? []))).sort()
    original.value = JSON.stringify(item)
  } catch (error) {
    if (!current) return
    ElMessage.error(errMsg(error))
    void closeTo({ name: 'projects' }, true)
  } finally {
    if (current) {
      loading.value = false
      await nextTick()
      if (current && endpoint.value) original.value = JSON.stringify(endpoint.value)
    }
  }
}, { immediate: true })

onActivated(() => window.addEventListener('keydown', onKeydown))
onDeactivated(() => window.removeEventListener('keydown', onKeydown))

function cancelEdit() {
  const item = endpoint.value
  if (!item) return
  void closeTo(item.id
    ? { name: 'endpoint-detail', params: { id: item.id } }
    : { name: 'project', params: { id: item.projectId } })
}

function onKeydown(e: KeyboardEvent) {
  if (isActive.value && (e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') {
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
  if (!ep || !editable.value || saving.value) return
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
    const saved = payload.id
      ? await updateEndpoint(payload.id, payload)
      : await createEndpointWithConfirmation(payload.projectId, payload)
    if (!saved) return
    ElMessage.success(payload.id ? `已保存（v${saved.version}）` : '接口已创建')
    const destination = { name: 'endpoint-detail', params: { id: saved.id } }
    invalidate(destination)
    await closeTo(destination, true)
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
        activeTab.value = 'edit'
        await nextTick()
        original.value = JSON.stringify(endpoint.value)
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
  if (!ep?.id || !editable.value) return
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
    void closeTo({ name: 'project', params: { id: ep.projectId } }, true)
  } catch (e) {
    ElMessage.error(errMsg(e))
  }
}

</script>

<template>
  <div v-if="loading" class="loading-box">
    <el-icon class="is-loading"><Loading /></el-icon>&nbsp;加载中…
  </div>

  <div v-else-if="endpoint && project && editable" class="editor-view">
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
        <ProjectEnvironmentSelect v-model="environment" :project="project" />
        <el-button @click="cancelEdit">取消</el-button>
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
        <EndpointForm :model="endpoint" :group-suggestions="groupSuggestions" :tag-suggestions="tagSuggestions" :variable-names="variableNames" />
      </el-tab-pane>

      <el-tab-pane label="在线调试" name="debug" lazy>
        <el-alert
          v-if="!endpoint.id"
          type="info"
          :closable="false"
          title="当前接口尚未保存，调试使用你当前编辑的内容；建议先保存，方便复用并沉淀文档。"
          style="margin-bottom: 12px"
        />
        <TryItPanel :endpoint="endpoint" :project-id="project.id" :default-base-url="baseUrl" :environment="environment" />
      </el-tab-pane>

    </el-tabs>
  </div>
</template>
