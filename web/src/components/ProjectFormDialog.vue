<script setup lang="ts">
import { reactive, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { createProject, errMsg, updateProject } from '../api'
import type { Project, ProjectEnvironment } from '../types'

const props = defineProps<{ modelValue: boolean; project?: Project | null }>()
const emit = defineEmits<{ (e: 'update:modelValue', v: boolean): void; (e: 'saved', p: Project): void }>()

const form = reactive({ key: '', name: '', description: '', baseUrl: '', environments: [] as ProjectEnvironment[] })
const saving = ref(false)
const error = ref('')

watch(
  () => props.modelValue,
  (open) => {
    if (!open) return
    error.value = ''
    form.key = props.project?.key || ''
    form.name = props.project?.name || ''
    form.description = props.project?.description || ''
    form.baseUrl = props.project?.baseUrl || ''
    form.environments = (props.project?.environments ?? []).map(item => ({ ...item }))
  },
)

async function submit() {
  error.value = ''
  if (!form.name.trim()) {
    error.value = '请填写项目名称'
    return
  }
  if (!/^[a-z0-9][a-z0-9_-]{0,31}$/.test(form.key.trim())) {
    error.value = '项目标识需为 1-32 位小写字母、数字、中划线或下划线，且以字母或数字开头'
    return
  }
  const baseUrl = form.baseUrl.trim()
  if (baseUrl && !/^https?:\/\/.+/i.test(baseUrl)) {
    error.value = 'Base URL 需为 http:// 或 https:// 开头的完整地址'
    return
  }
  saving.value = true
  try {
    const payload = {
      key: form.key.trim(), name: form.name.trim(), description: form.description.trim(), baseUrl,
      environments: form.environments,
    }
    const saved = props.project ? await updateProject(props.project.id, payload) : await createProject(payload)
    ElMessage.success(props.project ? '项目已更新' : '项目已创建')
    emit('saved', saved)
    emit('update:modelValue', false)
  } catch (e) {
    error.value = errMsg(e)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <el-dialog
    :model-value="modelValue"
    :title="project ? '编辑项目' : '新建项目'"
    width="min(680px, 92vw)"
    :close-on-click-modal="false"
    @update:model-value="(v: boolean) => emit('update:modelValue', v)"
  >
    <div class="dialog-form">
      <div class="form-item">
        <label class="form-label required">项目名称</label>
        <el-input v-model="form.name" placeholder="例如：短信平台" maxlength="100" />
      </div>
      <div class="form-item">
        <label class="form-label required">项目标识（key）</label>
        <el-input v-model="form.key" class="mono" placeholder="例如：sms-api" maxlength="32" />
        <div class="field-hint">1-32 位小写字母、数字、中划线或下划线。MCP 工具用它定位项目，也用于导出文件名。</div>
      </div>
      <div class="form-item">
        <label class="form-label">默认 Base URL</label>
        <el-input v-model="form.baseUrl" class="mono" placeholder="https://api.example.com（可选，用于文档中的 cURL 示例与在线调试）" />
      </div>
      <div class="form-item">
        <label class="form-label">其他环境</label>
        <div v-for="(environment, index) in form.environments" :key="index" class="environment-row">
          <el-input v-model="environment.name" placeholder="环境名称，如测试" aria-label="环境名称" maxlength="50" />
          <el-input v-model="environment.baseUrl" placeholder="https://test.example.com" aria-label="环境 Base URL" class="mono" />
          <el-button text type="danger" @click="form.environments.splice(index, 1)">移除</el-button>
        </div>
        <el-button size="small" @click="form.environments.push({ id: '', name: '', baseUrl: '' })">添加环境</el-button>
      </div>
      <div class="form-item">
        <label class="form-label">项目描述</label>
        <el-input v-model="form.description" type="textarea" :rows="3" placeholder="可选" />
      </div>
      <el-alert v-if="error" :title="error" type="error" show-icon :closable="false" />
    </div>
    <template #footer>
      <el-button @click="emit('update:modelValue', false)">取消</el-button>
      <el-button type="primary" :loading="saving" @click="submit">{{ project ? '保存' : '创建' }}</el-button>
    </template>
  </el-dialog>
</template>
<style scoped>
.environment-row {
  display: grid;
  grid-template-columns: minmax(95px, 1fr) minmax(0, 2fr) auto;
  gap: 8px;
  margin-bottom: 8px;
}
</style>
