<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import { deleteUser, listUsers, saveUser, type SaveUserInput } from '../auth'
import { errMsg, listProjects } from '../api'
import { clearSession, currentUser, type UserAccount } from '../session'
import type { Project } from '../types'

const router = useRouter()
const users = ref<UserAccount[]>([])
const projects = ref<Project[]>([])
const loading = ref(false)
const saving = ref(false)
const visible = ref(false)
const editing = ref<UserAccount | null>(null)
const form = reactive<SaveUserInput>({ username: '', password: '', role: 'user', enabled: true, projectIds: [], editableProjectIds: [], documentProjectIds: [], editableDocumentProjectIds: [] })
const protectedAdmin = computed(() => editing.value?.username === 'superadmin')
const self = computed(() => editing.value?.id === currentUser.value?.id)
const projectNames = computed(() => new Map(projects.value.map(p => [p.id, p.name])))

async function load() {
  loading.value = true
  try { [users.value, projects.value] = await Promise.all([listUsers(), listProjects()]) }
  catch (error) { ElMessage.error(errMsg(error)) }
  finally { loading.value = false }
}
onMounted(load)
function open(user: UserAccount | null) {
  editing.value = user
  Object.assign(form, { username: user?.username ?? '', password: '', role: user?.role ?? 'user', enabled: user?.enabled ?? true, projectIds: [...(user?.projectIds ?? [])], editableProjectIds: [...(user?.editableProjectIds ?? [])], documentProjectIds: [...(user?.documentProjectIds ?? [])], editableDocumentProjectIds: [...(user?.editableDocumentProjectIds ?? [])] })
  visible.value = true
}
function setProjectAccess(projectId: string, checked: boolean) {
  if (checked) form.projectIds.push(projectId)
  else {
    form.projectIds = form.projectIds.filter(id => id !== projectId)
    form.editableProjectIds = form.editableProjectIds.filter(id => id !== projectId)
    form.documentProjectIds = form.documentProjectIds.filter(id => id !== projectId)
    form.editableDocumentProjectIds = form.editableDocumentProjectIds.filter(id => id !== projectId)
  }
}
function setDocumentAccess(projectId: string, checked: boolean) {
  if (!form.projectIds.includes(projectId)) return
  if (checked) form.documentProjectIds.push(projectId)
  else {
    form.documentProjectIds = form.documentProjectIds.filter(id => id !== projectId)
    form.editableDocumentProjectIds = form.editableDocumentProjectIds.filter(id => id !== projectId)
  }
}
function setDocumentEdit(projectId: string, checked: boolean) {
  if (!form.documentProjectIds.includes(projectId)) return
  if (checked) form.editableDocumentProjectIds.push(projectId)
  else form.editableDocumentProjectIds = form.editableDocumentProjectIds.filter(id => id !== projectId)
}
function setProjectEdit(projectId: string, checked: boolean) {
  if (!form.projectIds.includes(projectId)) return
  if (checked) form.editableProjectIds.push(projectId)
  else form.editableProjectIds = form.editableProjectIds.filter(id => id !== projectId)
}
async function submit() {
  if (saving.value) return
  if (!form.username.trim()) { ElMessage.warning('请输入用户名'); return }
  if ((!editing.value || form.password) && (form.password.length < 6 || form.password.length > 128 || !form.password.trim())) { ElMessage.warning('密码需为 6–128 个字符，且不能全为空白'); return }
  saving.value = true
  try {
    await saveUser(editing.value?.id ?? null, {
      ...form,
      username: form.username.trim(),
      projectIds: form.role === 'admin' ? [] : [...form.projectIds],
      editableProjectIds: form.role === 'admin' ? [] : [...form.editableProjectIds],
      documentProjectIds: form.role === 'admin' ? [] : [...form.documentProjectIds],
      editableDocumentProjectIds: form.role === 'admin' ? [] : [...form.editableDocumentProjectIds],
    })
    const changedSelf = self.value
    visible.value = false
    form.password = ''
    ElMessage.success(editing.value ? '账户已更新，原登录凭证已失效' : '账户已创建')
    if (changedSelf) { clearSession(); window.location.assign(router.resolve({ name: 'login' }).href); return }
    await load()
  } catch (error) { ElMessage.error(errMsg(error)) }
  finally { saving.value = false }
}
async function remove(user: UserAccount) {
  try { await ElMessageBox.confirm(`确定删除账户「${user.username}」吗？`, '删除账户', { type: 'warning' }) }
  catch { return }
  try { await deleteUser(user.id); ElMessage.success('账户已删除'); await load() }
  catch (error) { ElMessage.error(errMsg(error)) }
}
</script>

<template>
  <div>
    <div class="page-head">
      <div><h1 class="page-title">账户管理</h1><p class="page-desc">普通账户按项目分别授予接口和文档权限。管理员拥有全部权限。</p></div>
      <el-button type="primary" @click="open(null)">创建账户</el-button>
    </div>
    <el-table :data="users" v-loading="loading" empty-text="暂无账户">
      <el-table-column prop="username" label="用户名" min-width="160" />
      <el-table-column label="角色" width="110"><template #default="{ row }"><el-tag :type="row.role === 'admin' ? 'warning' : 'info'">{{ row.role === 'admin' ? '管理员' : '普通用户' }}</el-tag></template></el-table-column>
      <el-table-column label="状态" width="90"><template #default="{ row }"><el-tag :type="row.enabled ? 'success' : 'danger'">{{ row.enabled ? '启用' : '停用' }}</el-tag></template></el-table-column>
      <el-table-column label="可访问项目" min-width="260"><template #default="{ row }">
        <span v-if="row.role === 'admin'">所有项目</span>
        <template v-else-if="row.projectIds.length">
          <el-tag v-for="id in row.projectIds" :key="id" class="project-permission-tag" size="small"
            :type="row.editableProjectIds?.includes(id) ? 'primary' : 'info'">
            {{ projectNames.get(id) || id }} · {{ row.editableProjectIds?.includes(id) ? '可编辑' : '仅查看和调试' }}
          </el-tag>
        </template>
        <span v-else>未分配项目</span>
      </template></el-table-column>
      <el-table-column label="操作" width="150"><template #default="{ row }">
        <el-button link type="primary" @click="open(row)">编辑</el-button>
        <el-button link type="danger" :disabled="row.username === 'superadmin' || row.id === currentUser?.id" @click="remove(row)">删除</el-button>
      </template></el-table-column>
    </el-table>
    <el-dialog v-model="visible" :title="editing ? '编辑账户' : '创建账户'" width="560px" destroy-on-close @closed="form.password = ''">
      <el-form label-width="100px" @submit.prevent="submit">
        <el-form-item label="用户名"><el-input v-model="form.username" :disabled="protectedAdmin" maxlength="64" autocomplete="off" /></el-form-item>
        <el-form-item :label="editing ? '重置密码' : '初始密码'"><el-input v-model="form.password" type="password" show-password autocomplete="new-password" maxlength="128" :placeholder="editing ? '留空保留原密码' : '6–128 个字符'" /></el-form-item>
        <el-form-item label="账户角色"><el-radio-group v-model="form.role" :disabled="protectedAdmin || self"><el-radio value="user">普通用户</el-radio><el-radio value="admin">管理员</el-radio></el-radio-group></el-form-item>
        <el-form-item label="启用账户"><el-switch v-model="form.enabled" :disabled="protectedAdmin || self" /></el-form-item>
        <el-form-item label="项目权限">
          <span v-if="form.role === 'admin'">管理员自动拥有全部项目权限。</span>
          <div v-else class="project-options">
            <div v-for="p in projects" :key="p.id" class="project-permission-row">
              <strong :title="p.key">{{ p.name }}</strong>
              <el-checkbox :model-value="form.projectIds.includes(p.id)" :aria-label="`${p.name} 查看和调试`"
                @change="setProjectAccess(p.id, $event === true)">查看和调试</el-checkbox>
              <el-checkbox :model-value="form.editableProjectIds.includes(p.id)" :disabled="!form.projectIds.includes(p.id)"
                :aria-label="`${p.name} 编辑接口`" @change="setProjectEdit(p.id, $event === true)">编辑接口</el-checkbox>
              <el-checkbox :model-value="form.documentProjectIds.includes(p.id)" :disabled="!form.projectIds.includes(p.id)"
                :aria-label="`${p.name} 查看文档`" @change="setDocumentAccess(p.id, $event === true)">查看文档</el-checkbox>
              <el-checkbox :model-value="form.editableDocumentProjectIds.includes(p.id)" :disabled="!form.documentProjectIds.includes(p.id)"
                :aria-label="`${p.name} 编辑文档`" @change="setDocumentEdit(p.id, $event === true)">编辑文档</el-checkbox>
            </div>
            <span v-if="!projects.length">暂无项目，请先创建项目。</span>
            <p v-else class="permission-hint">编辑接口包含新建、修改、删除、导入和恢复历史版本。</p>
          </div>
        </el-form-item>
      </el-form>
      <template #footer><el-button @click="visible = false">取消</el-button><el-button type="primary" :loading="saving" @click="submit">保存</el-button></template>
    </el-dialog>
  </div>
</template>

<style scoped>
.project-options { width:100%; max-height:280px; overflow:auto; }
.project-permission-row { display:grid; grid-template-columns:minmax(0, 1fr) repeat(4, auto); align-items:center; gap:12px; padding:4px 0; }
.project-permission-row strong { overflow-wrap:anywhere; }
.project-permission-row :deep(.el-checkbox) { margin-right:0; }
.project-permission-tag { margin:2px 6px 2px 0; }
.permission-hint { color:var(--el-text-color-secondary); font-size:12px; line-height:1.6; }
</style>
