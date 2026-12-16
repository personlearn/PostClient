<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { deleteUser, listUsers, saveUser, type SaveUserInput } from '../auth'
import { errMsg, listProjects } from '../api'
import { clearSession, currentUser, type UserAccount } from '../session'
import type { Project } from '../types'

const users = ref<UserAccount[]>([])
const projects = ref<Project[]>([])
const loading = ref(false)
const saving = ref(false)
const visible = ref(false)
const editing = ref<UserAccount | null>(null)
const form = reactive<SaveUserInput>({ username: '', password: '', role: 'user', enabled: true, projectIds: [] })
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
  Object.assign(form, { username: user?.username ?? '', password: '', role: user?.role ?? 'user', enabled: user?.enabled ?? true, projectIds: [...(user?.projectIds ?? [])] })
  visible.value = true
}
async function submit() {
  if (saving.value) return
  if (!form.username.trim()) { ElMessage.warning('请输入用户名'); return }
  if ((!editing.value || form.password) && (form.password.length < 6 || form.password.length > 128 || !form.password.trim())) { ElMessage.warning('密码需为 6–128 个字符，且不能全为空白'); return }
  saving.value = true
  try {
    await saveUser(editing.value?.id ?? null, { ...form, username: form.username.trim(), projectIds: form.role === 'admin' ? [] : [...form.projectIds] })
    const changedSelf = self.value
    visible.value = false
    form.password = ''
    ElMessage.success(editing.value ? '账户已更新，原登录凭证已失效' : '账户已创建')
    if (changedSelf) { clearSession(); window.location.assign('/login'); return }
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
      <div><h1 class="page-title">账户管理</h1><p class="page-desc">管理员可访问所有项目；普通账户只能访问勾选的项目，不能创建或管理项目。</p></div>
      <el-button type="primary" @click="open(null)">创建账户</el-button>
    </div>
    <el-table :data="users" v-loading="loading" empty-text="暂无账户">
      <el-table-column prop="username" label="用户名" min-width="160" />
      <el-table-column label="角色" width="110"><template #default="{ row }"><el-tag :type="row.role === 'admin' ? 'warning' : 'info'">{{ row.role === 'admin' ? '管理员' : '普通用户' }}</el-tag></template></el-table-column>
      <el-table-column label="状态" width="90"><template #default="{ row }"><el-tag :type="row.enabled ? 'success' : 'danger'">{{ row.enabled ? '启用' : '停用' }}</el-tag></template></el-table-column>
      <el-table-column label="可访问项目" min-width="260"><template #default="{ row }">
        <span v-if="row.role === 'admin'">所有项目</span>
        <span v-else>{{ row.projectIds.map((id: string) => projectNames.get(id) || id).join('、') || '未分配项目' }}</span>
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
        <el-form-item label="可访问项目">
          <span v-if="form.role === 'admin'">管理员自动拥有全部项目权限。</span>
          <div v-else class="project-options">
            <el-checkbox-group v-model="form.projectIds"><el-checkbox v-for="p in projects" :key="p.id" :value="p.id">{{ p.name }}（{{ p.key }}）</el-checkbox></el-checkbox-group>
            <span v-if="!projects.length">暂无项目，请先创建项目。</span>
            <p class="permission-hint">未勾选任何项目时，该账户登录后看不到项目。</p>
          </div>
        </el-form-item>
      </el-form>
      <template #footer><el-button @click="visible = false">取消</el-button><el-button type="primary" :loading="saving" @click="submit">保存</el-button></template>
    </el-dialog>
  </div>
</template>

<style scoped>
.project-options { width:100%; max-height:280px; overflow:auto; }
.project-options :deep(.el-checkbox) { display:flex; margin-right:0; }
.permission-hint { color:var(--el-text-color-secondary); font-size:12px; line-height:1.6; }
</style>
