<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import { changePassword, logout } from './auth'
import { errMsg } from './api'
import { clearSession, currentUser, getToken, isAdmin } from './session'
import { useProjectStore } from './stores/project'
import { copyText } from './markdown'
import WorkspaceView from './components/WorkspaceView.vue'

const router = useRouter()
const projects = useProjectStore()
const passwordDialog = ref(false)
const currentPassword = ref('')
const newPassword = ref('')
const confirmPassword = ref('')
const saving = ref(false)
const signingOut = ref(false)

async function signOut() {
  if (signingOut.value) return
  signingOut.value = true
  try { await logout() } catch (error) { ElMessage.warning(errMsg(error)) }
  finally { projects.reset(); signingOut.value = false; await router.replace('/login') }
}
async function updatePassword() {
  if (saving.value) return
  if (!currentPassword.value || !newPassword.value.trim() || newPassword.value.length < 6 || newPassword.value.length > 128) { ElMessage.warning('请输入当前密码，新密码需为 6–128 个字符'); return }
  if (newPassword.value !== confirmPassword.value) { ElMessage.warning('两次输入的新密码不一致'); return }
  saving.value = true
  try {
    await changePassword(currentPassword.value, newPassword.value)
    passwordDialog.value = false
    clearSession(); projects.reset()
    ElMessage.success('密码已修改，请重新登录')
    await router.replace('/login')
  } catch (error) { ElMessage.error(errMsg(error)) }
  finally { saving.value = false }
}
function clearPasswords() { currentPassword.value = ''; newPassword.value = ''; confirmPassword.value = '' }
async function copyMcpToken() {
  if (await copyText(getToken() || '')) ElMessage.success('MCP 令牌已复制')
  else ElMessage.error('复制失败，请检查浏览器剪贴板权限')
}
</script>

<template>
  <div class="app-shell">
    <header class="topbar">
      <div class="topbar-inner">
        <div class="brand" @click="router.push('/')">
          <div class="brand-logo">P</div>
          <div class="brand-text">
            <div class="brand-name">PostClient</div>
            <div class="brand-sub">接口管理平台</div>
          </div>
        </div>
        <div v-if="currentUser" class="topbar-actions">
          <el-button text @click="router.push('/')">项目</el-button>
          <el-button text :type="$route.name === 'workbench' ? 'primary' : 'default'" @click="router.push({ name: 'workbench' })">调试台</el-button>
          <el-button v-if="isAdmin" text @click="router.push('/users')">账户管理</el-button>
          <el-button text @click="copyMcpToken">复制 MCP 令牌</el-button>
          <el-dropdown trigger="click">
            <el-button text>{{ currentUser.username }} · {{ isAdmin ? '管理员' : '普通用户' }} ▾</el-button>
            <template #dropdown>
              <el-dropdown-menu>
                <el-dropdown-item @click="passwordDialog = true">修改密码</el-dropdown-item>
                <el-dropdown-item divided :disabled="signingOut" @click="signOut">退出登录</el-dropdown-item>
              </el-dropdown-menu>
            </template>
          </el-dropdown>
        </div>
      </div>
    </header>
    <main class="page">
      <WorkspaceView v-if="currentUser && $route.name !== 'login'" :key="currentUser.id" />
      <router-view v-else />
    </main>
    <el-dialog v-model="passwordDialog" title="修改密码" width="420px" destroy-on-close @closed="clearPasswords">
      <el-form label-position="top" @submit.prevent="updatePassword">
        <el-form-item label="当前密码"><el-input v-model="currentPassword" type="password" show-password autocomplete="current-password" maxlength="256" /></el-form-item>
        <el-form-item label="新密码"><el-input v-model="newPassword" type="password" show-password autocomplete="new-password" maxlength="128" /></el-form-item>
        <el-form-item label="确认新密码"><el-input v-model="confirmPassword" type="password" show-password autocomplete="new-password" maxlength="128" /></el-form-item>
      </el-form>
      <template #footer><el-button @click="passwordDialog = false">取消</el-button><el-button type="primary" :loading="saving" @click="updatePassword">保存并重新登录</el-button></template>
    </el-dialog>
  </div>
</template>
