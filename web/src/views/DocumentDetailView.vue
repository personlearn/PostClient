<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useWorkspacePage } from '../workspace'
import { ElMessage, ElMessageBox } from 'element-plus'
import { ArrowLeft, Edit, Delete, Star, Refresh } from '@element-plus/icons-vue'
import { deleteProjectDocument, errMsg, getProjectDocument, getProject, listProjectDocumentRevisions, pinProjectDocument, restoreProjectDocumentRevision } from '../api'
import type { Project, ProjectDocument, ProjectDocumentRevision } from '../types'
import MarkdownView from '../components/MarkdownView.vue'
import { canEditDocuments } from '../session'
import { formatTime } from '../markdown'

const route = useRoute(); const router = useRouter()
const id = computed(() => String(route.params.id))
const document = ref<ProjectDocument | null>(null); const project = ref<Project | null>(null)
const { isActive, revision, closeTo } = useWorkspacePage({ label: () => document.value?.title })
const revisions = ref<ProjectDocumentRevision[]>([]); const historyVisible = ref(false); const loading = ref(false)
const editable = computed(() => !!document.value && canEditDocuments(document.value.projectId))
const typeLabel = (value: string) => ({ requirement: '需求设计文档', operations: '运维文档', reference: '资料文档', other: '其他文档' } as Record<string,string>)[value] ?? value
async function load() {
  loading.value = true
  try { document.value = await getProjectDocument(id.value); project.value = await getProject(document.value.projectId) }
  catch (error) { ElMessage.error(errMsg(error)) }
  finally { loading.value = false }
}
async function edit() { if (document.value) router.push({ name: 'document-edit', params: { id: document.value.id } }) }
async function togglePin() { if (!document.value) return; try { document.value = await pinProjectDocument(document.value.id, document.value.version, !document.value.isPinned); ElMessage.success(document.value.isPinned ? '已置顶' : '已取消置顶') } catch (error) { ElMessage.error(errMsg(error)) } }
async function remove() {
  if (!document.value) return
  try { await ElMessageBox.confirm('确定删除这篇文档吗？历史版本会一并删除。', '删除文档', { type: 'warning' }) }
  catch { return }
  try { await deleteProjectDocument(document.value.id); await closeTo({ name: 'documents', params: { projectId: document.value.projectId } }, true) }
  catch (error) { ElMessage.error(errMsg(error)) }
}
async function showHistory() { if (!document.value) return; try { revisions.value = await listProjectDocumentRevisions(document.value.id); historyVisible.value = true } catch (error) { ElMessage.error(errMsg(error)) } }
async function restore(revision: ProjectDocumentRevision) { if (!document.value) return; try { document.value = await restoreProjectDocumentRevision(document.value.id, revision.id, document.value.version); historyVisible.value = false; ElMessage.success('已恢复历史版本') } catch (error) { ElMessage.error(errMsg(error)) } }
function back() { router.push({ name: 'documents', params: { projectId: document.value?.projectId || route.query.projectId } }) }
watch(revision, load, { immediate: true })
</script>

<template>
  <div v-if="document" class="document-detail" v-loading="loading">
    <div class="page-head"><div><el-button text size="small" @click="back"><el-icon><ArrowLeft /></el-icon>返回文档列表</el-button><h1 class="page-title">{{ document.title }}</h1><p class="page-desc">{{ typeLabel(document.documentType) }} · v{{ document.version }} · {{ formatTime(document.updatedAt) }}<span v-if="project"> · {{ project.name }}</span></p><div class="endpoint-labels"><el-tag v-for="tag in document.tags" :key="tag" size="small" type="info" effect="plain">{{ tag }}</el-tag></div></div><div class="page-head-actions"><el-button @click="showHistory"><el-icon><Refresh /></el-icon>版本历史</el-button><el-button v-if="editable" @click="togglePin"><el-icon><Star /></el-icon>{{ document.isPinned ? '取消置顶' : '置顶' }}</el-button><el-button v-if="editable" @click="edit"><el-icon><Edit /></el-icon>编辑</el-button><el-button v-if="editable" type="danger" plain @click="remove"><el-icon><Delete /></el-icon>删除</el-button></div></div>
    <div class="document-content"><MarkdownView :source="document.content" /></div>
    <el-dialog v-if="isActive" v-model="historyVisible" title="文档版本历史" width="720px"><el-table :data="revisions"><el-table-column prop="version" label="版本" width="80"><template #default="{row}">v{{ row.version }}</template></el-table-column><el-table-column prop="createdAt" label="时间" width="190"><template #default="{row}">{{ formatTime(row.createdAt) }}</template></el-table-column><el-table-column prop="changedBy" label="操作人" width="120" /><el-table-column prop="changeNote" label="变更备注" min-width="200" /><el-table-column label="操作" width="90"><template #default="{row}"><el-button v-if="editable" link type="primary" @click="restore(row)">恢复</el-button></template></el-table-column></el-table></el-dialog>
  </div>
</template>

<style scoped>
.document-detail { max-width:1180px; margin:0 auto; }
.page-head { display:flex; justify-content:space-between; gap:20px; align-items:flex-start; margin-bottom:18px; }
.document-content { border:1px solid var(--el-border-color-lighter); border-radius:10px; padding:28px 34px; background:var(--el-bg-color); min-height:360px; }
</style>
