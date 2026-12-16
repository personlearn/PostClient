<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import { getInitialSetup, login, type WelcomeCredentials } from '../auth'
import { errMsg } from '../api'
import { useProjectStore } from '../stores/project'

const username = ref('')
const password = ref('')
const busy = ref(false)
const checking = ref(true)
const setupError = ref('')
const welcome = ref<WelcomeCredentials | null>(null)
const route = useRoute()
const router = useRouter()
const projects = useProjectStore()
async function checkSetup() {
  checking.value = true
  setupError.value = ''
  try { welcome.value = await getInitialSetup() }
  catch (error) { setupError.value = errMsg(error) }
  finally { checking.value = false }
}
onMounted(checkSetup)
function continueToLogin() {
  username.value = welcome.value?.username ?? ''
  welcome.value = null
}
async function submit() {
  if (busy.value) return
  if (!username.value.trim() || !password.value) { ElMessage.warning('请输入用户名和密码'); return }
  busy.value = true
  try {
    await login(username.value.trim(), password.value)
    projects.reset()
    password.value = ''
    const redirect = typeof route.query.redirect === 'string' ? route.query.redirect : '/'
    await router.replace(redirect.startsWith('/') && !redirect.startsWith('//') && !redirect.startsWith('/login') ? redirect : '/')
  } catch (error) { ElMessage.error(errMsg(error)) }
  finally { busy.value = false }
}
</script>

<template>
  <div class="login-wrap">
    <section class="login-card">
      <div class="brand-logo">P</div>
      <template v-if="checking">
        <h1>正在连接 PostClient</h1>
        <el-skeleton :rows="3" animated />
      </template>
      <template v-else-if="setupError">
        <h1>暂时无法连接</h1>
        <p>{{ setupError }}</p>
        <el-button type="primary" @click="checkSetup">重试</el-button>
      </template>
      <template v-else-if="welcome">
        <h1>欢迎使用 PostClient</h1>
        <p>初始化已完成，管理员账户已创建。请使用以下信息首次登录。</p>
        <dl class="welcome-credentials">
          <dt>管理员账户</dt><dd>{{ welcome.username }}</dd>
          <dt>初始密码</dt><dd>{{ welcome.password }}</dd>
        </dl>
        <p class="welcome-note">管理员首次登录后，此欢迎页将永久关闭。登录后可在右上角修改密码。</p>
        <el-button type="primary" style="width:100%" @click="continueToLogin">前往登录</el-button>
      </template>
      <template v-else>
      <h1>登录 PostClient</h1>
      <p>登录后访问分配给你的项目和接口文档。</p>
      <el-form label-position="top" @submit.prevent="submit">
        <el-form-item label="用户名"><el-input v-model="username" autocomplete="username" maxlength="64" autofocus /></el-form-item>
        <el-form-item label="密码"><el-input v-model="password" type="password" show-password autocomplete="current-password" maxlength="256" /></el-form-item>
        <el-button native-type="submit" type="primary" :loading="busy" style="width:100%">登录</el-button>
      </el-form>
      </template>
    </section>
  </div>
</template>

<style scoped>
.login-wrap { display:flex; justify-content:center; padding:8vh 16px; }
.login-card { width:380px; max-width:100%; background:var(--el-bg-color); border:1px solid var(--el-border-color-light); border-radius:16px; padding:32px; box-shadow:0 12px 40px #1720330a; }
.login-card h1 { font-size:24px; margin:20px 0 8px; }
.login-card p { color:var(--el-text-color-secondary); margin-bottom:28px; line-height:1.6; }
.welcome-credentials { margin:24px 0; padding:20px; background:var(--el-fill-color-light); border-radius:10px; }
.welcome-credentials dt { color:var(--el-text-color-secondary); font-size:13px; }
.welcome-credentials dd { margin:6px 0 20px; font-family:Consolas, monospace; font-size:17px; overflow-wrap:anywhere; white-space:pre-wrap; user-select:all; }
.welcome-credentials dd:last-child { margin-bottom:0; }
.login-card .welcome-note { font-size:13px; }
</style>
