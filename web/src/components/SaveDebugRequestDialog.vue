<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import { errMsg, listProjects } from '../api'
import { createEndpointWithConfirmation } from '../createEndpointWithConfirmation'
import { endpointFromDraft, parseDebugUrl, relativePath, type DebugDraft } from '../debugRequest'
import { useVariableNames } from '../projectVariables'
import { canEditEndpoints } from '../session'
import type { EndpointDetail, Project } from '../types'
import EndpointForm from './EndpointForm.vue'

const props = defineProps<{ draft: DebugDraft; generatedHeaders?: string[] }>()
const open = defineModel<boolean>({ required: true })
const router = useRouter()
const projects = ref<Project[]>([])
const projectId = ref('')
const loading = ref(false)
const saving = ref(false)
const error = ref('')
const endpoint = ref<EndpointDetail>()
const project = computed(() => projects.value.find(p => p.id === projectId.value))
const variableNames = useVariableNames(() => projectId.value, () => '')
const matchedBase = computed(() => project.value && relativePath(parseDebugUrl(props.draft.url), project.value).matched)

watch(open, async (visible, _, onCleanup) => {
  if (!visible) return
  let active = true
  onCleanup(() => { active = false })
  projects.value = []
  projectId.value = ''
  error.value = ''
  loading.value = true
  try {
    const options = (await listProjects()).filter(p => canEditEndpoints(p.id))
    if (!active) return
    projects.value = options
    projectId.value = options.find(p => p.id === props.draft.projectId)?.id ||
      (options.length === 1 ? options[0].id : '')
  } catch (e) {
    if (active) error.value = errMsg(e)
  } finally {
    if (active) loading.value = false
  }
}, { immediate: true })

watch(project, value => {
  endpoint.value = value ? endpointFromDraft(props.draft, value, props.generatedHeaders) : undefined
  error.value = ''
})

function openEndpoint(id: string) {
  open.value = false
  void router.push({ name: 'endpoint-detail', params: { id } })
}

async function save() {
  if (!endpoint.value || !projectId.value || saving.value) return
  if (!endpoint.value.name.trim()) { error.value = '请填写接口名称'; return }
  const path = endpoint.value.path.trim()
  if (!path.startsWith('/') || path.startsWith('//') || /[?#]/.test(path)) {
    error.value = '接口路径应为以 / 开头的相对路径，查询参数请填在 Query 参数中'
    return
  }
  saving.value = true
  error.value = ''
  try {
    const created = await createEndpointWithConfirmation(projectId.value, endpoint.value)
    if (!created) return
    ElMessage.success('已保存为项目接口')
    openEndpoint(created.id)
  } catch (e) {
    error.value = errMsg(e)
  } finally { saving.value = false }
}
</script>

<template>
  <el-dialog v-model="open" title="保存为接口" width="min(900px, 94vw)" top="6vh"
    :close-on-click-modal="false" :close-on-press-escape="!saving" :show-close="!saving" destroy-on-close>
    <div class="save-draft" v-loading="loading">
      <div class="form-item">
        <label class="form-label required">目标项目</label>
        <el-select v-model="projectId" aria-label="目标项目" placeholder="选择可编辑的项目" :disabled="loading || saving">
          <el-option v-for="item in projects" :key="item.id" :label="item.name" :value="item.id" />
        </el-select>
      </div>
      <div v-if="!loading && !projects.length && !error" class="field-hint">你没有可编辑的项目。</div>
      <template v-if="endpoint">
        <p v-if="!matchedBase" class="field-hint">请求地址与项目的 Base URL 未匹配，请核对接口路径。</p>
        <p class="field-hint">若有 &lt;redacted&gt; 字段，可清空示例值或替换为 <code>{token}</code> 等项目变量。</p>
        <fieldset :disabled="saving">
          <EndpointForm :model="endpoint" :variable-names="variableNames" />
        </fieldset>
      </template>
      <el-alert v-if="error" :title="error" type="error" :closable="false" show-icon />
    </div>
    <template #footer>
      <el-button @click="open = false" :disabled="saving">取消</el-button>
      <el-button type="primary" :disabled="!endpoint" :loading="saving" @click="save">保存到项目</el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
.save-draft { max-height: 70vh; overflow: auto; padding: 0 3px; }
fieldset { border: 0; margin: 0; padding: 0; min-width: 0; }
</style>
