<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { useRoute } from 'vue-router'
import { useWorkspacePage } from '../workspace'
import { ElMessage } from 'element-plus'
import { ArrowLeft, View } from '@element-plus/icons-vue'
import { createProjectDocument, errMsg, getProjectDocument, getProject, listProjectTags, updateProjectDocument } from '../api'
import type { Project, ProjectDocument } from '../types'
import MarkdownView from '../components/MarkdownView.vue'
import { canEditDocuments } from '../session'

const route = useRoute()
const projectId = computed(() => String(route.params.projectId || document.value?.projectId || ''))
const documentId = computed(() => String(route.params.id || ''))
const existing = computed(() => !!documentId.value)
const project = ref<Project | null>(null); const tags = ref<string[]>([]); const saving = ref(false); const loading = ref(false)
const document = ref<ProjectDocument | null>(null)
const form = reactive({ title: '', documentType: 'requirement', content: '', tags: [] as string[], isPinned: false, changeNote: '' })
const original = ref(JSON.stringify(form))
const { closeTo, invalidate } = useWorkspacePage({
  label: () => document.value ? `编辑 · ${document.value.title}` : undefined,
  dirty: () => JSON.stringify(form) !== original.value,
  busy: () => saving.value,
})
const types = [{ value: 'requirement', label: '需求设计文档' }, { value: 'operations', label: '运维文档' }, { value: 'reference', label: '资料文档' }, { value: 'other', label: '其他文档' }]
async function load() {
  loading.value = true
  try {
    if (existing.value) {
      const item = await getProjectDocument(documentId.value)
      document.value = item
      Object.assign(form, { title: item.title, documentType: item.documentType, content: item.content, tags: [...item.tags], isPinned: item.isPinned, changeNote: '' })
      original.value = JSON.stringify(form)
    }
    project.value = await getProject(projectId.value)
    if (project.value) tags.value = await listProjectTags(project.value.id)
    if (!canEditDocuments(project.value?.id || projectId.value)) { ElMessage.error('没有此项目的文档编辑权限'); void closeTo({ name: 'projects' }, true) }
  } catch (error) { ElMessage.error(errMsg(error)); void closeTo({ name: 'projects' }, true) }
  finally { loading.value = false }
}
async function save() {
  if (saving.value || !form.title.trim()) { if (!form.title.trim()) ElMessage.warning('请输入文档标题'); return }
  saving.value = true
  try {
    const payload = { title: form.title.trim(), documentType: form.documentType, content: form.content, tags: form.tags, isPinned: form.isPinned, changeNote: form.changeNote || undefined, ...(document.value ? { version: document.value.version } : {}) }
    const saved = document.value ? await updateProjectDocument(document.value.id, payload) : await createProjectDocument(projectId.value, payload)
    ElMessage.success(document.value ? '文档已保存' : '文档已创建')
    const destination = { name: 'document-detail', params: { id: saved.id } }
    invalidate(destination)
    await closeTo(destination, true)
  } catch (error) { ElMessage.error(errMsg(error)) }
  finally { saving.value = false }
}
function back() {
  void closeTo(document.value ? { name: 'document-detail', params: { id: document.value.id } }
    : { name: 'documents', params: { projectId: projectId.value } })
}
onMounted(load)
</script>

<template>
  <div class="document-editor" v-loading="loading">
    <div class="page-head"><div><el-button text size="small" @click="back"><el-icon><ArrowLeft /></el-icon>返回</el-button><h1 class="page-title">{{ existing ? '编辑文档' : '新建文档' }}</h1><p class="page-desc">{{ project?.name }}</p></div><el-button type="primary" :loading="saving" @click="save">保存文档</el-button></div>
    <div class="editor-layout">
      <el-form label-position="top" class="document-form">
        <el-form-item label="标题"><el-input v-model="form.title" maxlength="200" /></el-form-item>
        <el-form-item label="文档类型"><el-select v-model="form.documentType" style="width:100%"><el-option v-for="type in types" :key="type.value" :label="type.label" :value="type.value" /></el-select></el-form-item>
        <el-form-item label="标签"><el-select v-model="form.tags" multiple filterable allow-create default-first-option style="width:100%"><el-option v-for="tag in tags" :key="tag" :label="tag" :value="tag" /></el-select></el-form-item>
        <el-form-item><el-checkbox v-model="form.isPinned">置顶文档</el-checkbox></el-form-item>
        <el-form-item label="变更备注"><el-input v-model="form.changeNote" maxlength="500" placeholder="说明本次修改内容和对调用方的影响" /></el-form-item>
        <el-form-item label="Markdown 正文"><el-input v-model="form.content" type="textarea" :rows="24" class="markdown-input" spellcheck="false" /></el-form-item>
      </el-form>
      <div class="preview-panel"><div class="preview-title"><el-icon><View /></el-icon>预览</div><MarkdownView :source="form.content" /></div>
    </div>
  </div>
</template>

<style scoped>
.document-editor { max-width:1400px; margin:0 auto; }
.page-head { display:flex; justify-content:space-between; align-items:flex-start; margin-bottom:18px; }
.editor-layout { display:grid; grid-template-columns:minmax(380px, 1fr) minmax(380px, 1fr); gap:18px; align-items:start; }
.document-form, .preview-panel { background:var(--el-bg-color); border:1px solid var(--el-border-color-lighter); border-radius:10px; padding:20px; }
.preview-panel { min-height:680px; position:sticky; top:16px; }
.preview-title { color:var(--el-text-color-secondary); margin-bottom:14px; }
.markdown-input :deep(textarea) { font-family:var(--font-mono, monospace); line-height:1.55; }
@media (max-width:900px) { .editor-layout { grid-template-columns:1fr; } .preview-panel { position:static; } }
</style>
