<script setup lang="ts">
import { computed, onActivated, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import { ArrowLeft, Plus, Refresh, Search, Star } from '@element-plus/icons-vue'
import { errMsg, getProject, listProjectDocuments, listProjectTags } from '../api'
import type { Project, ProjectDocumentSummary } from '../types'
import { canEditDocuments } from '../session'
import { formatTime } from '../markdown'
import LocalFilesPanel from '../components/LocalFilesPanel.vue'
import { useWorkspacePage } from '../workspace'

const route = useRoute()
const router = useRouter()
const projectId = computed(() => String(route.params.projectId))
const project = ref<Project | null>(null)
useWorkspacePage({ label: () => project.value && `文档管理 · ${project.value.name}` || undefined })
const documents = ref<ProjectDocumentSummary[]>([])
const tags = ref<string[]>([])
const keyword = ref('')
const documentType = ref('')
const selectedTags = ref<string[]>([])
const loading = ref(false)
const activeTab = ref<'markdown' | 'files'>('markdown')
const editable = computed(() => canEditDocuments(projectId.value))
const types = [
  { value: 'requirement', label: '需求设计文档' },
  { value: 'operations', label: '运维文档' },
  { value: 'reference', label: '资料文档' },
  { value: 'other', label: '其他文档' },
]
const typeLabel = (value: string) => types.find(t => t.value === value)?.label ?? value

async function load() {
  loading.value = true
  try {
    if (!project.value) project.value = await getProject(projectId.value)
    const [result, sharedTags] = await Promise.all([
      listProjectDocuments(projectId.value, { keyword: keyword.value || undefined, documentType: documentType.value || undefined, tags: selectedTags.value }),
      listProjectTags(projectId.value),
    ])
    documents.value = result.items
    tags.value = sharedTags
  } catch (error) { ElMessage.error(errMsg(error)) }
  finally { loading.value = false }
}
function openDocument(document: ProjectDocumentSummary) { router.push({ name: 'document-detail', params: { id: document.id } }) }
function create() { router.push({ name: 'document-new', params: { projectId: projectId.value } }) }
function goProject() { router.push({ name: 'project', params: { id: projectId.value } }) }
function onSearch() { void load() }
onActivated(load)
</script>

<template>
  <div class="document-page">
    <div class="page-head">
      <div>
        <el-button text size="small" @click="goProject"><el-icon><ArrowLeft /></el-icon>返回项目</el-button>
        <h1 class="page-title">{{ project?.name || '项目文档' }}</h1>
        <p class="page-desc">Markdown 文档 · {{ project?.key }}</p>
      </div>
      <div class="page-head-actions"><el-button v-if="editable" type="primary" @click="create"><el-icon><Plus /></el-icon>新建文档</el-button></div>
    </div>
    <div class="toolbar">
      <el-input v-model="keyword" clearable placeholder="搜索标题、正文或标签" style="width:260px" @keyup.enter="onSearch"><template #prefix><el-icon><Search /></el-icon></template></el-input>
      <el-select v-model="documentType" clearable placeholder="全部类型" style="width:160px" @change="onSearch"><el-option v-for="type in types" :key="type.value" :label="type.label" :value="type.value" /></el-select>
      <el-select v-model="selectedTags" multiple filterable collapse-tags clearable placeholder="全部标签" style="width:220px" @change="onSearch"><el-option v-for="tag in tags" :key="tag" :label="tag" :value="tag" /></el-select>
      <span class="toolbar-spacer"></span><el-button text @click="load"><el-icon><Refresh /></el-icon></el-button>
    </div>
    <el-tabs v-model="activeTab" class="document-tabs">
      <el-tab-pane label="Markdown 文档" name="markdown">
        <div v-loading="loading" class="document-list">
          <div v-for="document in documents" :key="document.id" class="document-row" @click="openDocument(document)">
            <el-icon v-if="document.isPinned" class="document-pin"><Star /></el-icon>
            <div class="document-main"><div class="document-title">{{ document.title }}</div><div class="document-meta">{{ typeLabel(document.documentType) }} · v{{ document.version }} · {{ formatTime(document.updatedAt) }}<span v-if="document.updatedBy"> · {{ document.updatedBy }}</span></div><div class="endpoint-labels"><el-tag v-for="tag in document.tags" :key="tag" size="small" type="info" effect="plain">{{ tag }}</el-tag></div></div>
            <el-button text @click.stop="openDocument(document)">查看</el-button>
          </div>
          <el-empty v-if="!loading && !documents.length" description="暂无项目文档" />
        </div>
      </el-tab-pane>
      <el-tab-pane label="本地文件" name="files">
        <LocalFilesPanel :project-id="projectId" :editable="editable" :keyword="keyword" :tags="selectedTags" :available-tags="tags" @tags-changed="load" />
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped>
.document-page { max-width: 1180px; margin: 0 auto; }
.page-head { display:flex; justify-content:space-between; align-items:flex-start; gap:20px; margin-bottom:18px; }
.document-tabs { margin-top:4px; }
.document-list { min-height:240px; }
.document-row { display:flex; align-items:center; gap:12px; padding:18px 16px; border:1px solid var(--el-border-color-lighter); border-radius:10px; margin-bottom:10px; cursor:pointer; background:var(--el-bg-color); }
.document-row:hover { border-color:var(--el-color-primary-light-5); box-shadow:0 2px 10px rgba(0,0,0,.04); }
.document-pin { color:var(--el-color-warning); }
.document-main { flex:1; min-width:0; }
.document-title { font-size:16px; font-weight:600; margin-bottom:6px; }
.document-meta { color:var(--el-text-color-secondary); font-size:13px; margin-bottom:8px; }
</style>
