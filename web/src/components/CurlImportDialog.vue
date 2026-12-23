<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { errMsg, parseCurl } from '../api'
import { createEndpointWithConfirmation } from '../createEndpointWithConfirmation'
import type { CurlParseResult, EndpointDetail } from '../types'

const props = defineProps<{ modelValue: boolean; projectId: string; groupSuggestions?: string[]; tagSuggestions?: string[] }>()
const emit = defineEmits<{ (e: 'update:modelValue', v: boolean): void; (e: 'saved', ep: EndpointDetail): void }>()

const SAMPLE = `curl 'https://api.example.com/api/v1/login?debug=true' \\
  -H 'Content-Type: application/json' \\
  -H 'Authorization: Bearer <token>' \\
  --data-raw '{"username":"demo","password":"123456"}'`

const curlText = ref('')
const parsing = ref(false)
const saving = ref(false)
const error = ref('')
const result = ref<CurlParseResult | null>(null)
const name = ref('')
const tag = ref('')
const tags = ref<string[]>([])
const summary = ref('')

watch(
  () => props.modelValue,
  (open) => {
    if (open) {
      curlText.value = ''
      result.value = null
      error.value = ''
      name.value = ''
      tag.value = ''
      tags.value = []
      summary.value = ''
    }
  },
)

const BODY_LABEL: Record<string, string> = {
  none: '无请求体',
  json: 'JSON',
  urlencoded: '表单 urlencoded',
  multipart: 'multipart 表单',
  raw: '原始文本',
}

const bodyLabel = computed(() => (result.value ? BODY_LABEL[result.value.request?.body?.type || 'none'] || result.value.request?.body?.type : ''))

function guessName(r: CurlParseResult): string {
  const seg = r.path.split('/').filter((s) => s && !s.startsWith('{')).pop()
  return seg ? decodeURIComponent(seg) : `${r.method} ${r.path}`
}

async function doParse() {
  error.value = ''
  if (!curlText.value.trim()) {
    error.value = '请先粘贴 cURL 命令'
    return
  }
  parsing.value = true
  try {
    const r = await parseCurl(curlText.value)
    if (!r.ok) {
      result.value = null
      error.value = r.error || '解析失败'
      return
    }
    result.value = r
    if (!name.value.trim()) name.value = guessName(r)
  } catch (e) {
    result.value = null
    error.value = errMsg(e)
  } finally {
    parsing.value = false
  }
}

async function save() {
  const r = result.value
  if (!r || saving.value) return
  if (!name.value.trim()) {
    ElMessage.warning('请填写接口名称')
    return
  }
  saving.value = true
  try {
    const ep: EndpointDetail = {
      id: '',
      projectId: props.projectId,
      name: name.value.trim(),
      method: r.method,
      path: r.path,
      tag: tag.value?.trim() || undefined,
      tags: tags.value,
      summary: summary.value.trim() || undefined,
      status: 'active',
      sortOrder: 0,
      version: 0,
      createdAt: '',
      updatedAt: '',
      request: r.request,
      responses: r.responses,
    }
    const created = await createEndpointWithConfirmation(props.projectId, ep)
    if (!created) return
    ElMessage.success(`接口「${created.name}」已保存`)
    emit('saved', created)
    emit('update:modelValue', false)
  } catch (e) {
    ElMessage.error(errMsg(e))
  } finally {
    saving.value = false
  }
}

function close() {
  emit('update:modelValue', false)
}
</script>

<template>
  <el-dialog
    :model-value="modelValue"
    title="从 cURL 导入接口"
    width="880px"
    :close-on-click-modal="false"
    :close-on-press-escape="!saving"
    :show-close="!saving"
    top="5vh"
    @update:model-value="(v: boolean) => emit('update:modelValue', v)"
  >
    <div class="curl-import">
      <div class="curl-input-head">
        <span class="sub-title">粘贴 cURL 命令</span>
        <span class="field-hint" style="margin: 0">支持浏览器“Copy as cURL (bash / cmd)”、终端多行与 PowerShell 续行格式</span>
      </div>
      <el-input v-model="curlText" type="textarea" :rows="7" class="mono" :placeholder="SAMPLE" spellcheck="false" />

      <div class="curl-actions">
        <el-button type="primary" :loading="parsing" @click="doParse">解析 cURL</el-button>
      </div>

      <el-alert v-if="error" :title="error" type="error" show-icon :closable="false" style="margin-top: 10px" />

      <template v-if="result">
        <div class="parse-preview">
          <div class="parse-line">
            <span :class="['method', 'method-' + result.method]">{{ result.method }}</span>
            <code class="parse-path">{{ result.path }}</code>
          </div>
          <div class="parse-chips">
            <span class="chip">请求头 {{ result.request.headers?.length || 0 }}</span>
            <span class="chip">Path 参数 {{ result.request.pathParams?.length || 0 }}</span>
            <span class="chip">Query 参数 {{ result.request.queryParams?.length || 0 }}</span>
            <span class="chip">请求体：{{ bodyLabel }}</span>
            <span class="chip" v-if="result.request.auth?.type === 'basic'">Basic 认证</span>
          </div>
          <el-alert
            v-for="(w, i) in result.warnings"
            :key="i"
            :title="w"
            type="warning"
            show-icon
            :closable="false"
            style="margin-top: 8px"
          />
        </div>

        <div class="parse-meta">
          <div class="form-grid">
            <div class="form-item span-2">
              <label class="form-label required">接口名称</label>
              <el-input v-model="name" placeholder="例如：用户登录" maxlength="200" />
            </div>
            <div class="form-item span-1">
              <label class="form-label">分组</label>
              <el-select v-model="tag" filterable allow-create default-first-option clearable placeholder="选择或输入分组" style="width: 100%">
                <el-option v-for="t in groupSuggestions || []" :key="t" :label="t" :value="t" />
              </el-select>
            </div>
            <div class="form-item span-3">
              <label class="form-label">标签</label>
              <el-select v-model="tags" multiple filterable allow-create default-first-option clearable
                :multiple-limit="20" aria-label="接口标签" placeholder="选择标签，或输入新标签后按回车" style="width: 100%">
                <el-option v-for="label in tagSuggestions || []" :key="label" :label="label" :value="label" />
              </el-select>
            </div>
            <div class="form-item span-3">
              <label class="form-label">摘要</label>
              <el-input v-model="summary" placeholder="可选：一句话说明接口用途" />
            </div>
          </div>
        </div>
      </template>
    </div>

    <template #footer>
      <el-button :disabled="saving" @click="close">取消</el-button>
      <el-button type="primary" :disabled="!result" :loading="saving" @click="save">保存到项目</el-button>
    </template>
  </el-dialog>
</template>