<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useWorkspaceActivity } from '../workspace'
import { useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Plus, Edit, Delete, ArrowRight, FolderOpened } from '@element-plus/icons-vue'
import { useProjectStore } from '../stores/project'
import { deleteProject, errMsg } from '../api'
import { formatTime } from '../markdown'
import type { Project } from '../types'
import ProjectFormDialog from '../components/ProjectFormDialog.vue'
import { isAdmin } from '../session'

const router = useRouter()
const store = useProjectStore()
const isActive = useWorkspaceActivity()
const dialogVisible = ref(false)
const editing = ref<Project | null>(null)

onMounted(() => store.load(true))

function openCreate() {
  editing.value = null
  dialogVisible.value = true
}
function openEdit(p: Project) {
  editing.value = p
  dialogVisible.value = true
}
function onSaved() {
  store.load(true)
}

async function remove(p: Project) {
  try {
    await ElMessageBox.confirm(
      `确定删除项目「${p.name}」吗？项目下的 ${p.endpointCount ?? 0} 个接口及历史版本会一并删除，且不可恢复。`,
      '删除项目',
      { type: 'warning', confirmButtonText: '删除', cancelButtonText: '取消' },
    )
  } catch {
    return
  }
  try {
    await deleteProject(p.id)
    ElMessage.success('项目已删除')
    store.load(true)
  } catch (e) {
    ElMessage.error(errMsg(e))
  }
}
</script>

<template>
  <div class="projects-view">
    <div class="page-head">
      <div>
        <h1 class="page-title">项目</h1>
        <p class="page-desc">每个项目是一组接口文档；支持粘贴 cURL 生成接口、导出 Markdown 文档，并通过 MCP 工具交给 AI 使用。</p>
      </div>
      <el-button v-if="isAdmin" type="primary" @click="openCreate">
        <el-icon><Plus /></el-icon>新建项目
      </el-button>
    </div>

    <div v-if="store.loading && !store.projects.length" class="loading-box">加载中…</div>

    <div v-else-if="!store.projects.length" class="empty-hero">
      <el-icon :size="46" class="empty-icon"><FolderOpened /></el-icon>
      <div class="empty-title">{{ isAdmin ? '还没有项目' : '暂无可访问的项目' }}</div>
      <div class="empty-desc">{{ isAdmin ? '创建第一个项目，然后粘贴一段 cURL 就能生成接口文档。' : '请联系管理员为你的账户分配项目。' }}</div>
      <el-button v-if="isAdmin" type="primary" @click="openCreate"><el-icon><Plus /></el-icon>新建项目</el-button>
    </div>

    <div v-else class="project-grid">
      <div v-for="p in store.projects" :key="p.id" class="project-card" @click="router.push(`/projects/${p.id}`)">
        <div class="pc-head">
          <div class="pc-name">{{ p.name }}</div>
          <el-tag size="small" effect="plain" round class="pc-key">{{ p.key }}</el-tag>
        </div>
        <div class="pc-desc">{{ p.description || '暂无描述' }}</div>
        <div class="pc-base mono" v-if="p.baseUrl">{{ p.baseUrl }}</div>
        <div class="pc-foot">
          <span class="pc-meta">{{ p.endpointCount ?? 0 }} 个接口 · 更新于 {{ formatTime(p.updatedAt) }}</span>
          <span class="pc-actions" @click.stop>
            <el-button v-if="isAdmin" text size="small" title="编辑项目" @click="openEdit(p)">
              <el-icon><Edit /></el-icon>
            </el-button>
            <el-button v-if="isAdmin" text size="small" type="danger" title="删除项目" @click="remove(p)">
              <el-icon><Delete /></el-icon>
            </el-button>
            <el-button size="small" type="primary" plain @click="router.push(`/projects/${p.id}`)">
              进入<el-icon class="el-icon--right"><ArrowRight /></el-icon>
            </el-button>
          </span>
        </div>
      </div>
    </div>

    <ProjectFormDialog v-if="isActive && isAdmin" v-model="dialogVisible" :project="editing" @saved="onSaved" />
  </div>
</template>
