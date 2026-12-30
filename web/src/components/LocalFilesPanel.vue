<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue'
import { useWorkspaceActivity } from '../workspace'
import { Delete, Edit, FolderOpened, Link, Plus, Refresh, Star, View } from '@element-plus/icons-vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import DOMPurify from 'dompurify'
import mammoth from 'mammoth'
import * as XLSX from 'xlsx'
import { PptxViewer } from '@meshesha/pptxjs'
import '@meshesha/pptxjs/style.css'
import { createProjectLocalFile, deleteProjectLocalFile, listProjectLocalFiles, updateProjectLocalFile, type LocalFileWritePayload } from '../api'
import { bindLocalFile, chooseLocalFile, formatLocalFileSize, getLocalFileDirectory, readBoundLocalFile, setLocalFileDirectory } from '../localFiles'
import type { ProjectLocalFile } from '../types'

const props = defineProps<{
  projectId: string
  editable: boolean
  keyword?: string
  tags?: string[]
  availableTags?: string[]
}>()
const emit = defineEmits<{ changed: []; tagsChanged: [] }>()

const files = ref<ProjectLocalFile[]>([])
const localDirectories = ref<Record<string, string>>({})
const loading = ref(false)
const editing = ref<ProjectLocalFile | null>(null)
const isActive = useWorkspaceActivity()
const editOpen = ref(false)
const saving = ref(false)
const previewOpen = ref(false)
const previewFullscreen = ref(false)
const previewFile = ref<ProjectLocalFile | null>(null)
const previewSource = ref<File>()
const previewUrl = ref('')
const previewText = ref('')
const previewMessage = ref('')
const previewLoading = ref(false)
const previewError = ref('')
const wordHtml = ref('')
const wordWarnings = ref<string[]>([])
const spreadsheetSheets = ref<{ name: string; html: string }[]>([])
const spreadsheetActiveSheet = ref('')
const pptViewerHost = ref<HTMLElement>()
let pptViewer: PptxViewer | undefined
const pendingHandle = ref<FileSystemFileHandle>()
const pendingFile = ref<File>()
const form = ref({ name: '', localDirectory: '', tags: [] as string[], isPinned: false })

const typeLabel = (file: ProjectLocalFile) => file.extension?.toUpperCase() || file.mimeType || '文件'
const fileExtension = computed(() => {
  const file = previewFile.value
  return (file?.extension || extensionOf(file?.fileName || '')).toLowerCase()
})
const canPreview = computed(() => {
  const file = previewSource.value
  if (!file) return false
  const type = file.type.toLowerCase()
  const ext = fileExtension.value
  return type.startsWith('image/') || type === 'application/pdf' || type.startsWith('text/') || ['json', 'md', 'csv', 'xml', 'log', 'yaml', 'yml', 'svg', 'docx', 'xlsx', 'pptx'].includes(ext)
})
const previewKind = computed(() => {
  const file = previewSource.value
  if (!file) return 'none'
  if (fileExtension.value === 'docx' || file.type.toLowerCase().includes('wordprocessingml.document')) return 'docx'
  if (fileExtension.value === 'xlsx' || file.type.toLowerCase().includes('spreadsheetml.sheet')) return 'xlsx'
  if (fileExtension.value === 'pptx' || file.type.toLowerCase().includes('presentationml.presentation')) return 'pptx'
  if (file.type.toLowerCase().startsWith('image/')) return 'image'
  if (file.type.toLowerCase() === 'application/pdf') return 'pdf'
  if (canPreview.value) return 'text'
  return 'unsupported'
})

async function load() {
  loading.value = true
  try {
    const result = await listProjectLocalFiles(props.projectId, { keyword: props.keyword || undefined, tags: props.tags })
    files.value = result.items
    const entries = await Promise.all(result.items.map(async file => [file.id, await getLocalFileDirectory(file.id).catch(() => undefined)] as const))
    localDirectories.value = Object.fromEntries(entries.filter((entry): entry is [string, string] => Boolean(entry[1])))
  } catch (error) { ElMessage.error(error instanceof Error ? error.message : '本地文件记录加载失败') }
  finally { loading.value = false }
}
watch(() => [props.projectId, props.keyword, ...(props.tags || [])], () => { void load() }, { immediate: true })

function extensionOf(name: string) {
  const value = name.trim().split('.').pop() || ''
  return value === name.trim() ? '' : value.toLowerCase()
}
function payload(file: ProjectLocalFile, values = form.value): LocalFileWritePayload {
  return { name: values.name.trim(), fileName: file.fileName, mimeType: file.mimeType, extension: file.extension,
    size: file.size, modifiedAt: file.modifiedAt, tags: values.tags, isPinned: values.isPinned, version: file.version }
}
function resetPreview() {
  if (previewUrl.value) URL.revokeObjectURL(previewUrl.value)
  pptViewer?.destroy()
  pptViewer = undefined
  previewUrl.value = ''
  previewText.value = ''
  previewFullscreen.value = false
  previewSource.value = undefined
  previewMessage.value = ''
  previewLoading.value = false
  previewError.value = ''
  wordHtml.value = ''
  wordWarnings.value = []
  spreadsheetSheets.value = []
  spreadsheetActiveSheet.value = ''
}
async function openEdit(file: ProjectLocalFile) {
  editing.value = file
  form.value = { name: file.name, localDirectory: '', tags: [...file.tags], isPinned: file.isPinned }
  form.value.localDirectory = await getLocalFileDirectory(file.id).catch(() => '') || ''
  pendingHandle.value = undefined
  pendingFile.value = undefined
  editOpen.value = true
}
async function addFile() {
  if (!props.editable || saving.value) return
  try {
    const selected = await chooseLocalFile()
    const file = selected.file
    const draft: ProjectLocalFile = {
      id: '', projectId: props.projectId, name: file.name, fileName: file.name, mimeType: file.type || undefined,
      extension: extensionOf(file.name), size: file.size, modifiedAt: new Date(file.lastModified).toISOString(), tags: [],
      isPinned: false, version: 0, createdAt: '', updatedAt: '',
    }
    editing.value = draft
    form.value = { name: file.name, localDirectory: '', tags: [], isPinned: false }
    pendingHandle.value = selected.handle
    pendingFile.value = selected.file
    editOpen.value = true
  } catch (error) {
    if (!(error instanceof DOMException && error.name === 'AbortError')) ElMessage.error(error instanceof Error ? error.message : '无法选择文件')
  }
}
async function chooseReplacement() {
  try {
    const selected = await chooseLocalFile()
    if (!editing.value) return
    editing.value = { ...editing.value, fileName: selected.file.name, mimeType: selected.file.type || undefined,
      extension: extensionOf(selected.file.name), size: selected.file.size, modifiedAt: new Date(selected.file.lastModified).toISOString() }
    pendingHandle.value = selected.handle
    pendingFile.value = selected.file
  } catch (error) {
    if (!(error instanceof DOMException && error.name === 'AbortError')) ElMessage.error(error instanceof Error ? error.message : '无法选择文件')
  }
}
async function save() {
  if (!editing.value || saving.value || !form.value.name.trim()) return
  saving.value = true
  try {
    let saved: ProjectLocalFile
    if (editing.value.id) saved = await updateProjectLocalFile(editing.value.id, payload(editing.value))
    else saved = await createProjectLocalFile(props.projectId, payload(editing.value))
    if (pendingFile.value) await bindLocalFile(saved.id, pendingFile.value, pendingHandle.value, form.value.localDirectory)
    else await setLocalFileDirectory(saved.id, form.value.localDirectory)
    if (form.value.localDirectory.trim()) localDirectories.value[saved.id] = form.value.localDirectory.trim()
    else delete localDirectories.value[saved.id]
    editOpen.value = false
    emit('changed'); emit('tagsChanged')
    await load()
    ElMessage.success('本地文件记录已保存')
  } catch (error) { ElMessage.error(error instanceof Error ? error.message : '本地文件记录保存失败') }
  finally { saving.value = false }
}
async function openFile(file: ProjectLocalFile) {
  resetPreview(); previewFile.value = file; previewOpen.value = true
  try {
    const local = await readBoundLocalFile(file.id)
    if (!local) { previewMessage.value = '当前浏览器没有绑定此文件，请点击“重新选择文件”绑定本机文件。'; return }
    previewSource.value = local
    previewLoading.value = true
    if (previewKind.value === 'image' || previewKind.value === 'pdf') {
      previewUrl.value = URL.createObjectURL(local)
    } else if (previewKind.value === 'text') {
      previewText.value = await local.text()
    } else if (previewKind.value === 'docx') {
      await previewDocx(local)
    } else if (previewKind.value === 'xlsx') {
      await previewXlsx(local)
    } else if (previewKind.value === 'pptx') {
      await previewPptx(local)
    } else {
      previewMessage.value = '当前文件类型无法在浏览器中预览。浏览器出于安全限制不会提供本地完整路径，请点击“重新选择文件”确认文件位置。'
    }
  } catch (error) {
    pptViewer?.destroy()
    pptViewer = undefined
    previewError.value = error instanceof Error ? error.message : '读取本地文件失败，请重新选择文件。'
  } finally {
    previewLoading.value = false
  }
}
async function previewDocx(file: File) {
  const result = await mammoth.convertToHtml({ arrayBuffer: await file.arrayBuffer() })
  wordHtml.value = DOMPurify.sanitize(result.value)
  wordWarnings.value = result.messages.map(message => message.message)
}
async function previewXlsx(file: File) {
  const workbook = XLSX.read(await file.arrayBuffer(), { type: 'array', cellDates: true })
  spreadsheetSheets.value = workbook.SheetNames.map(name => ({
    name,
    html: DOMPurify.sanitize(XLSX.utils.sheet_to_html(workbook.Sheets[name])),
  }))
  spreadsheetActiveSheet.value = spreadsheetSheets.value[0]?.name || ''
}
async function previewPptx(file: File) {
  await nextTick()
  if (!pptViewerHost.value) throw new Error('演示文稿预览容器未准备好。')
  pptViewer?.destroy()
  pptViewer = new PptxViewer(pptViewerHost.value, { mode: 'list', scale: 'fit' })
  await pptViewer.load(file)
}
async function rebindFromPreview() {
  const file = previewFile.value
  if (!file) return
  try {
    const selected = await chooseLocalFile()
    await bindLocalFile(file.id, selected.file, selected.handle)
    const updated = await updateProjectLocalFile(file.id, {
      name: file.name, fileName: selected.file.name, mimeType: selected.file.type || undefined,
      extension: extensionOf(selected.file.name), size: selected.file.size, modifiedAt: new Date(selected.file.lastModified).toISOString(),
      tags: file.tags, isPinned: file.isPinned, version: file.version,
    })
    previewFile.value = updated
    await load()
    await openFile(updated)
  } catch (error) {
    if (!(error instanceof DOMException && error.name === 'AbortError')) ElMessage.error(error instanceof Error ? error.message : '重新绑定失败')
  }
}
async function remove(file: ProjectLocalFile) {
  try { await ElMessageBox.confirm(`确定删除“${file.name}”的记录吗？本地文件不会被删除。`, '删除本地文件记录', { type: 'warning' }) }
  catch { return }
    try { await deleteProjectLocalFile(file.id); delete localDirectories.value[file.id]; await load(); emit('changed'); ElMessage.success('记录已删除') }
  catch (error) { ElMessage.error(error instanceof Error ? error.message : '删除失败') }
}
function formatTime(value?: string) { return value ? new Date(value).toLocaleString() : '未知时间' }
function fullLocalPath(file: ProjectLocalFile) {
  const directory = localDirectories.value[file.id]?.trim()
  if (!directory) return ''
  const separator = directory.includes('\\') ? '\\' : '/'
  return `${directory.replace(/[\\/]+$/, '')}${separator}${file.fileName}`
}
onBeforeUnmount(resetPreview)
</script>

<template>
  <section class="local-files-panel" v-loading="loading">
    <div class="local-files-head">
      <div><h2 class="section-title">本地文件</h2><p class="field-hint">文件只保存在当前电脑，服务器仅保存名称、类型、大小和标签。</p></div>
      <el-button v-if="editable" type="primary" @click="addFile"><el-icon><Plus /></el-icon>添加本地文件</el-button>
    </div>
    <el-alert class="local-files-note" type="info" :closable="false" show-icon>
      浏览器会在本地预览图片、PDF、文本、DOCX、XLSX 和 PPTX 文件，文件内容不会上传服务器。
    </el-alert>
    <div v-if="!files.length && !loading" class="local-files-empty">暂无本地文件记录</div>
    <div v-for="file in files" :key="file.id" class="local-file-row" @dblclick="openFile(file)">
      <el-icon class="local-file-icon"><FolderOpened /></el-icon>
      <div class="local-file-main">
        <div class="local-file-title"><el-icon v-if="file.isPinned" class="pin"><Star /></el-icon>{{ file.name }}</div>
        <div class="local-file-meta">{{ file.fileName }} · {{ typeLabel(file) }} · {{ formatLocalFileSize(file.size) }} · {{ formatTime(file.modifiedAt) }}</div>
        <div v-if="fullLocalPath(file)" class="local-file-path mono" :title="fullLocalPath(file)">{{ fullLocalPath(file) }}</div>
        <div class="endpoint-labels"><el-tag v-for="tag in file.tags" :key="tag" size="small" type="info" effect="plain">{{ tag }}</el-tag></div>
      </div>
      <el-button text @click.stop="openFile(file)"><el-icon><View /></el-icon>预览</el-button>
      <el-button v-if="editable" text @click.stop="openEdit(file)"><el-icon><Edit /></el-icon>编辑</el-button>
      <el-button v-if="editable" text type="danger" @click.stop="remove(file)"><el-icon><Delete /></el-icon></el-button>
    </div>

    <el-dialog v-if="isActive" v-model="editOpen" :title="editing?.id ? '编辑本地文件' : '添加本地文件'" width="min(620px, 94vw)" :close-on-click-modal="false" destroy-on-close>
      <el-form v-if="editing" label-position="top">
        <el-form-item label="显示名称"><el-input v-model="form.name" maxlength="200" /></el-form-item>
        <el-form-item label="当前文件"><div class="selected-file"><span class="mono">{{ editing.fileName }}</span><el-button text type="primary" @click="chooseReplacement"><el-icon><Link /></el-icon>重新选择文件</el-button></div></el-form-item>
        <el-form-item label="本地文件所在目录">
          <el-input v-model="form.localDirectory" clearable placeholder="例如 C:\Users\yagam\Documents\项目资料" />
          <p class="field-hint">只保存在当前浏览器，不会提交到服务器。保存后页面会显示目录和文件名组成的完整路径。</p>
        </el-form-item>
        <el-form-item label="标签"><el-select v-model="form.tags" multiple filterable allow-create default-first-option clearable style="width:100%"><el-option v-for="tag in availableTags || []" :key="tag" :label="tag" :value="tag" /></el-select></el-form-item>
        <el-form-item><el-checkbox v-model="form.isPinned">置顶文件</el-checkbox></el-form-item>
        <p class="field-hint">浏览器不会自动读取目录。这里填写的目录只保存在本机浏览器中，文件绑定也只保存在本机。</p>
      </el-form>
      <template #footer><el-button :disabled="saving" @click="editOpen = false">取消</el-button><el-button type="primary" :loading="saving" @click="save">保存</el-button></template>
    </el-dialog>

    <el-dialog v-if="isActive" v-model="previewOpen" :fullscreen="previewFullscreen" :title="previewFile?.name || '本地文件预览'" width="min(980px, 94vw)" destroy-on-close @closed="resetPreview">
      <div v-loading="previewLoading" class="local-preview" :class="{ 'is-preview-fullscreen': previewFullscreen }">
        <template v-if="previewKind === 'image' && previewUrl"><img class="local-preview-image" :src="previewUrl" :alt="previewFile?.name" /></template>
        <template v-else-if="previewKind === 'pdf' && previewUrl"><iframe class="local-preview-frame" :src="previewUrl" title="PDF 预览"></iframe></template>
        <pre v-else-if="previewKind === 'text'" class="local-preview-text mono">{{ previewText }}</pre>
        <div v-else-if="previewKind === 'docx' && !previewError" class="local-preview-office">
          <el-alert v-if="wordWarnings.length" class="local-preview-warning" type="warning" :closable="false" show-icon>
            Word 文档转换完成，但有 {{ wordWarnings.length }} 条格式提示。
          </el-alert>
          <article class="local-preview-word" v-html="wordHtml"></article>
        </div>
        <div v-else-if="previewKind === 'xlsx' && !previewError" class="local-preview-office">
          <el-tabs v-if="spreadsheetSheets.length" v-model="spreadsheetActiveSheet" class="local-preview-sheets">
            <el-tab-pane v-for="sheet in spreadsheetSheets" :key="sheet.name" :label="sheet.name" :name="sheet.name">
              <div class="local-preview-sheet" v-html="sheet.html"></div>
            </el-tab-pane>
          </el-tabs>
          <div v-else class="local-preview-empty">工作簿中没有可显示的工作表。</div>
        </div>
        <div v-else-if="previewKind === 'pptx' && !previewError" ref="pptViewerHost" class="local-preview-pptx"></div>
        <div v-else class="local-preview-empty">
          <p>{{ previewError || previewMessage || '请先绑定本地文件。' }}</p>
          <el-button type="primary" @click="rebindFromPreview">重新选择文件</el-button>
        </div>
      </div>
      <template #footer><span class="field-hint">双击文件记录可再次打开此预览</span><el-button @click="previewFullscreen = !previewFullscreen">{{ previewFullscreen ? '退出全屏' : '全屏预览' }}</el-button><el-button @click="previewOpen = false">关闭</el-button></template>
    </el-dialog>
  </section>
</template>

<style scoped>
.local-files-panel { background: var(--el-bg-color); border: 1px solid var(--el-border-color-lighter); border-radius: 10px; padding: 20px; }
.local-files-head { display:flex; align-items:flex-start; justify-content:space-between; gap:16px; margin-bottom:12px; }
.local-files-head .section-title { margin:0 0 4px; }
.local-files-note { margin-bottom:14px; }
.local-files-empty { min-height:180px; display:flex; align-items:center; justify-content:center; color:var(--el-text-color-secondary); }
.local-file-row { display:flex; align-items:center; gap:10px; padding:14px 10px; border-top:1px solid var(--el-border-color-lighter); cursor:pointer; }
.local-file-row:hover { background:var(--el-fill-color-light); }
.local-file-icon { color:var(--el-color-primary); font-size:22px; }
.local-file-main { flex:1; min-width:0; }
.local-file-title { font-weight:600; overflow-wrap:anywhere; }
.local-file-title .pin { color:var(--el-color-warning); margin-right:4px; }
.local-file-meta { color:var(--el-text-color-secondary); font-size:13px; margin:4px 0 6px; overflow-wrap:anywhere; }
.local-file-path { color:var(--el-text-color-secondary); font-size:12px; margin-bottom:6px; overflow-wrap:anywhere; }
.selected-file { display:flex; align-items:center; justify-content:space-between; width:100%; gap:12px; overflow-wrap:anywhere; }
.local-preview { min-height:280px; display:flex; align-items:center; justify-content:center; background:var(--el-fill-color-light); border-radius:8px; overflow:hidden; }
.local-preview.is-preview-fullscreen { min-height:calc(100vh - 150px); height:calc(100vh - 150px); }
.local-preview-image { display:block; max-width:100%; max-height:70vh; object-fit:contain; }
.local-preview-frame { width:100%; height:70vh; border:0; background:#fff; }
.local-preview.is-preview-fullscreen .local-preview-frame { height:100%; }
.local-preview-text { width:100%; max-height:70vh; overflow:auto; padding:18px; margin:0; white-space:pre-wrap; overflow-wrap:anywhere; background:#fff; }
.local-preview-office { width:100%; max-height:70vh; overflow:auto; padding:18px; background:#fff; }
.local-preview.is-preview-fullscreen .local-preview-office { max-height:100%; }
.local-preview-warning { margin-bottom:14px; }
.local-preview-word { line-height:1.7; overflow-wrap:anywhere; }
.local-preview-word :deep(img) { max-width:100%; height:auto; }
.local-preview-word :deep(table), .local-preview-sheet :deep(table) { width:100%; border-collapse:collapse; }
.local-preview-word :deep(th), .local-preview-word :deep(td), .local-preview-sheet :deep(th), .local-preview-sheet :deep(td) { border:1px solid var(--el-border-color); padding:6px 8px; vertical-align:top; }
.local-preview-word :deep(th), .local-preview-sheet :deep(th) { background:var(--el-fill-color-light); }
.local-preview-sheets { width:100%; }
.local-preview-sheet { overflow:auto; min-width:fit-content; }
.local-preview-pptx { width:100%; min-height:70vh; max-height:70vh; overflow:auto; background:#525659; }
.local-preview.is-preview-fullscreen .local-preview-pptx { height:100%; min-height:0; max-height:none; }
.local-preview-empty { padding:48px 24px; text-align:center; color:var(--el-text-color-secondary); }
@media (max-width:700px) { .local-files-head { flex-direction:column; } .local-file-row { align-items:flex-start; flex-wrap:wrap; } .local-file-main { min-width:calc(100% - 38px); } }
</style>
