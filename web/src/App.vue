<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Key } from '@element-plus/icons-vue'

const router = useRouter()
const hasKey = ref(!!localStorage.getItem('postclient_api_key'))

async function setApiKey() {
  try {
    const { value } = await ElMessageBox.prompt(
      '如果后端配置了 Auth:ApiKey（或环境变量 POSTCLIENT_APIKEY），请填写相同的 Key；留空表示不使用。',
      'API Key 设置',
      {
        inputValue: localStorage.getItem('postclient_api_key') || '',
        confirmButtonText: '保存',
        cancelButtonText: '取消',
        inputPlaceholder: 'API Key',
      },
    )
    const v = (value || '').trim()
    if (v) {
      localStorage.setItem('postclient_api_key', v)
      ElMessage.success('已保存 API Key')
    } else {
      localStorage.removeItem('postclient_api_key')
      ElMessage.success('已清除 API Key')
    }
    hasKey.value = !!v
  } catch {
    /* 用户取消 */
  }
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
        <div class="topbar-actions">
          <el-button text size="small" @click="setApiKey">
            <el-icon><Key /></el-icon>
            <span>API Key{{ hasKey ? '（已设置）' : '' }}</span>
          </el-button>
        </div>
      </div>
    </header>
    <main class="page">
      <router-view />
    </main>
  </div>
</template>