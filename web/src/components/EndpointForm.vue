<script setup lang="ts">
import { computed, watch } from 'vue'
import type { EndpointDetail, ParamDef } from '../types'
import ParamTable from './ParamTable.vue'
import VariableInput from './VariableInput.vue'
import BodyEditor from './BodyEditor.vue'
import PreRequestEditor from './PreRequestEditor.vue'
import ResponseEditor from './ResponseEditor.vue'

const props = defineProps<{ model: EndpointDetail; groupSuggestions?: string[]; tagSuggestions?: string[]; variableNames?: string[] }>()

const METHODS = ['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'HEAD', 'OPTIONS']
const STATUS_OPTIONS = [
  { value: 'active', label: '正常（active）' },
  { value: 'draft', label: '草稿（draft）' },
  { value: 'deprecated', label: '已废弃（deprecated）' },
]
const PARAM_TYPES = ['string', 'integer', 'number', 'boolean', 'array', 'object']
const AUTH_OPTIONS = [
  { value: 'none', label: '无认证' },
  { value: 'bearer', label: 'Bearer Token' },
  { value: 'basic', label: 'HTTP Basic' },
]

// 保证结构完整（草稿或旧数据可能缺省字段）
watch(
  () => props.model,
  (m) => {
    if (!m.request) m.request = { headers: [], pathParams: [], queryParams: [], body: { type: 'none' }, auth: { type: 'none' } } as any
    const r = m.request
    if (!Array.isArray(r.headers)) r.headers = []
    if (!Array.isArray(r.pathParams)) r.pathParams = []
    if (!Array.isArray(r.queryParams)) r.queryParams = []
    if (!r.body) r.body = { type: 'none' }
    if (!r.auth) r.auth = { type: 'none' }
    if (!Array.isArray(m.responses)) m.responses = []
    if (!Array.isArray(m.tags)) m.tags = []
  },
  { immediate: true },
)

function extractNames(path: string): string[] {
  const names: string[] = []
  const rx = /\{([^{}/]+)\}/g
  let m: RegExpExecArray | null
  while ((m = rx.exec(path || ''))) {
    const n = m[1].trim()
    if (n && !names.includes(n)) names.push(n)
  }
  return names
}

// 路径里的 {name} 自动同步到 Path 参数（保留已有示例值与说明）
function syncPathParams(path: string) {
  const req = props.model?.request
  if (!req) return
  const names = extractNames(path || '')
  const existing = Array.isArray(req.pathParams) ? req.pathParams : []
  const next: ParamDef[] = names.map((n) => {
    const found = existing.find((p) => p.name === n)
    return found
      ? { ...found, required: true }
      : { name: n, type: 'string', required: true, description: '', example: '' }
  })
  const same =
    next.length === existing.length &&
    next.every((p, i) => p.name === existing[i].name && p.example === existing[i].example && p.description === existing[i].description && p.type === existing[i].type)
  if (!same) req.pathParams = next
}

watch(() => props.model.path, (p) => syncPathParams(p || ''), { immediate: true })

const authType = computed({
  get: () => props.model.request?.auth?.type || 'none',
  set: (v: string) => {
    if (!props.model.request) return
    if (!props.model.request.auth) props.model.request.auth = { type: 'none' }
    props.model.request.auth.type = v
  },
})
</script>

<template>
  <div class="endpoint-form">
    <section class="form-card">
      <h3 class="section-title">基本信息</h3>
      <div class="form-grid">
        <div class="form-item span-2">
          <label class="form-label required">接口名称</label>
          <el-input v-model="model.name" placeholder="例如：用户登录" maxlength="200" />
        </div>
        <div class="form-item">
          <label class="form-label required">请求方法</label>
          <el-select v-model="model.method" style="width: 100%">
            <el-option v-for="m in METHODS" :key="m" :label="m" :value="m" />
          </el-select>
        </div>
        <div class="form-item span-3">
          <label class="form-label required">接口路径</label>
          <el-input v-model="model.path" class="mono" placeholder="/api/v1/users/{id}" />
          <div class="field-hint">以 / 开头；路径中写 <code>{id}</code> 会自动识别为 Path 参数</div>
        </div>
        <div class="form-item">
          <label class="form-label">分组</label>
          <el-select
            v-model="model.tag"
            filterable
            allow-create
            default-first-option
            clearable
            placeholder="选择或输入分组"
            style="width: 100%"
          >
            <el-option v-for="t in groupSuggestions || []" :key="t" :label="t" :value="t" />
          </el-select>
        </div>
        <div class="form-item">
          <label class="form-label">状态</label>
          <el-select v-model="model.status" style="width: 100%">
            <el-option v-for="s in STATUS_OPTIONS" :key="s.value" :label="s.label" :value="s.value" />
          </el-select>
        </div>
        <div class="form-item">
          <label class="form-label">排序值</label>
          <el-input-number v-model="model.sortOrder" :min="0" :max="99999" controls-position="right" style="width: 100%" />
          <div class="field-hint">越小越靠前</div>
        </div>
        <div class="form-item span-3">
          <label class="form-label">标签</label>
          <el-select v-model="model.tags" multiple filterable allow-create default-first-option clearable
            :multiple-limit="20" aria-label="接口标签" placeholder="选择标签，或输入新标签后按回车" style="width: 100%">
            <el-option v-for="label in tagSuggestions || []" :key="label" :label="label" :value="label" />
          </el-select>
        </div>
        <div class="form-item span-3">
          <label class="form-label">摘要</label>
          <el-input v-model="model.summary" placeholder="一句话说明接口用途（显示在接口列表与文档中）" />
        </div>
        <div class="form-item span-3">
          <label class="form-label">详细描述</label>
          <el-input v-model="model.description" type="textarea" :rows="2" placeholder="支持 Markdown，可填写业务规则、注意事项等" />
        </div>
      </div>
    </section>

    <section class="form-card">
      <h3 class="section-title">认证</h3>
      <div class="inline-fields">
        <div class="inline-field">
          <label>认证方式</label>
          <el-select v-model="authType" style="width: 200px">
            <el-option v-for="a in AUTH_OPTIONS" :key="a.value" :label="a.label" :value="a.value" />
          </el-select>
        </div>
        <template v-if="authType === 'bearer'">
          <div class="inline-field grow">
            <label>Token</label>
            <VariableInput v-model="model.request.auth.token" :names="variableNames" placeholder="填写 Token 或 {token}，发送时自动拼接 Bearer" />
          </div>
        </template>
        <template v-if="authType === 'basic'">
          <div class="inline-field">
            <label>用户名</label>
            <VariableInput v-model="model.request.auth.username" :names="variableNames" />
          </div>
          <div class="inline-field">
            <label>密码</label>
            <VariableInput v-model="model.request.auth.password" :names="variableNames" password />
          </div>
        </template>
      </div>
    </section>

    <section class="form-card">
      <h3 class="section-title">请求头 <span class="section-sub">Headers</span></h3>
      <ParamTable v-model="model.request.headers" :variable-names="variableNames" :show-type="false" example-label="示例值" add-label="添加请求头" name-placeholder="Header 名称，如 Authorization" />
    </section>

    <section class="form-card">
      <h3 class="section-title">Path 参数 <span class="section-sub">自动从接口路径中的 {name} 识别</span></h3>
      <ParamTable v-model="model.request.pathParams" show-type :type-options="PARAM_TYPES" :required-fixed="true" :hide-add="true" name-placeholder="参数名" />
    </section>

    <section class="form-card">
      <h3 class="section-title">Query 参数</h3>
      <ParamTable v-model="model.request.queryParams" show-type :type-options="PARAM_TYPES" add-label="添加 Query 参数" />
    </section>

    <section class="form-card">
      <h3 class="section-title">请求体 <span class="section-sub">Body</span></h3>
      <BodyEditor :model="model.request.body" />
    </section>

    <section class="form-card">
      <h3 class="section-title">Pre-request 脚本</h3>
      <PreRequestEditor v-model="model.request.preRequest" :names="variableNames" show-output-headers />
    </section>

    <section class="form-card">
      <h3 class="section-title">响应 <span class="section-sub">Responses</span></h3>
      <ResponseEditor v-model="model.responses" />
    </section>
  </div>
</template>