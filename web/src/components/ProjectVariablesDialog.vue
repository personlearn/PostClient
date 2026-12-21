<script setup lang="ts">
import { ref, watch } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { deleteProjectVariable, errMsg, listProjectVariables, saveProjectVariable } from '../api'
import type { Project, ProjectVariableName } from '../types'

const props = defineProps<{ project: Project }>()
const open = defineModel<boolean>({ required: true })
const environment = ref('')
const items = ref<ProjectVariableName[]>([])
const name = ref('')
const value = ref('')
const loading = ref(false)
const saving = ref(false)
const error = ref('')

let generation = 0
async function load() {
  const request = ++generation
  loading.value = true
  error.value = ''
  try {
    const result = await listProjectVariables(props.project.id, environment.value)
    if (request === generation) items.value = result
  } catch (e) {
    if (request === generation) error.value = errMsg(e)
  } finally {
    if (request === generation) loading.value = false
  }
}

watch(environment, () => {
  items.value = []
  name.value = ''
  value.value = ''
  void load()
}, { immediate: true })

async function save() {
  if (saving.value || !name.value.trim() || !value.value) return
  saving.value = true
  error.value = ''
  try {
    await saveProjectVariable(props.project.id, environment.value, name.value.trim(), value.value)
    value.value = ''
    name.value = ''
    ElMessage.success('变量已保存')
    await load()
  } catch (e) {
    error.value = errMsg(e)
  } finally {
    saving.value = false
  }
}

async function remove(item: ProjectVariableName) {
  if (saving.value) return
  try {
    await ElMessageBox.confirm(`确定删除变量「${item.name}」在当前范围的值吗？`, '删除变量值', { type: 'warning' })
  } catch { return }
  saving.value = true
  try {
    await deleteProjectVariable(props.project.id, environment.value, item.name)
    await load()
  } catch (e) {
    error.value = errMsg(e)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <el-dialog v-model="open" title="项目环境变量" width="min(640px, 92vw)" :close-on-click-modal="false">
    <div class="dialog-form">
      <div class="form-item">
        <label class="form-label">变量范围</label>
        <el-select v-model="environment" :empty-values="[null, undefined]" :disabled="saving" aria-label="变量范围">
          <el-option label="所有环境通用" value="" />
          <el-option v-for="item in project.environments" :key="item.id" :label="item.name" :value="item.name" />
        </el-select>
        <div class="field-hint">同名变量优先使用所选环境的值。拥有项目调试权限的成员可在发送请求时使用变量值。</div>
      </div>
      <el-table :data="items" v-loading="loading" empty-text="还没有变量" max-height="280">
        <el-table-column label="引用" min-width="120">
          <template #default="{ row }"><code>{{ '{' + row.name + '}' }}</code></template>
        </el-table-column>
        <el-table-column label="来源" width="100">
          <template #default="{ row }">{{ row.inherited ? '通用' : (environment || '通用') }}</template>
        </el-table-column>
        <el-table-column label="操作" width="158" align="right">
          <template #default="{ row }">
            <el-button text size="small" :disabled="saving" @click="name = row.name; value = ''">{{ row.inherited ? '设置覆盖' : '更新值' }}</el-button>
            <el-button v-if="!row.inherited" text type="danger" size="small" :disabled="saving" @click="remove(row)">删除</el-button>
          </template>
        </el-table-column>
      </el-table>
      <form class="variable-entry" autocomplete="off" @submit.prevent="save">
        <el-input v-model="name" placeholder="变量名，如 token" aria-label="变量名" maxlength="64" :disabled="saving" />
        <el-input v-model="value" type="password" show-password placeholder="输入变量值" aria-label="变量值" autocomplete="new-password" :disabled="saving" />
        <el-button type="primary" native-type="submit" :disabled="!name.trim() || !value" :loading="saving">保存变量</el-button>
      </form>
      <el-alert v-if="error" :title="error" type="error" :closable="false" show-icon />
    </div>
  </el-dialog>
</template>

<style scoped>
.variable-entry {
  display: grid;
  grid-template-columns: minmax(95px, 1fr) minmax(0, 2fr) auto;
  gap: 8px;
}
</style>
