<script setup lang="ts">
import { computed } from 'vue'
import type { RequestBodyDef } from '../types'
import ParamTable from './ParamTable.vue'
import JsonExampleEditor from './JsonExampleEditor.vue'

const props = defineProps<{ model: RequestBodyDef }>()

const TYPE_OPTIONS = [
  { value: 'none', label: '无请求体' },
  { value: 'json', label: 'JSON（application/json）' },
  { value: 'urlencoded', label: '表单（x-www-form-urlencoded）' },
  { value: 'multipart', label: '文件表单（multipart/form-data）' },
  { value: 'raw', label: '原始文本（raw）' },
]

const DEFAULT_CONTENT_TYPE: Record<string, string> = {
  json: 'application/json',
  urlencoded: 'application/x-www-form-urlencoded',
  multipart: 'multipart/form-data',
  raw: 'text/plain',
}

function onTypeChange(t: string) {
  const m = props.model
  if (t === 'none') {
    m.contentType = undefined
    return
  }
  const ct = m.contentType || ''
  const looksDefault = !ct || ct === 'application/json' || ct === 'text/plain' || ct === 'application/x-www-form-urlencoded' || ct === 'multipart/form-data'
  if (t === 'json') m.contentType = looksDefault || !ct.includes('json') ? 'application/json' : ct
  else if (looksDefault) m.contentType = DEFAULT_CONTENT_TYPE[t]
  if ((t === 'urlencoded' || t === 'multipart') && !Array.isArray(m.fields)) m.fields = []
  if (t === 'raw' && m.rawText === undefined) m.rawText = ''
}

const fields = computed(() => {
  if (!Array.isArray(props.model.fields)) props.model.fields = []
  return props.model.fields
})

const formTypeOptions = computed(() =>
  props.model.type === 'multipart' ? ['string', 'integer', 'number', 'boolean', 'file'] : ['string', 'integer', 'number', 'boolean'],
)
</script>

<template>
  <div class="body-editor">
    <div class="inline-fields">
      <div class="inline-field">
        <label>请求体类型</label>
        <el-select v-model="model.type" style="width: 280px" @change="onTypeChange">
          <el-option v-for="o in TYPE_OPTIONS" :key="o.value" :label="o.label" :value="o.value" />
        </el-select>
      </div>
      <div class="inline-field" v-if="model.type !== 'none'">
        <label>Content-Type</label>
        <el-input v-model="model.contentType" style="width: 320px" placeholder="Content-Type" />
      </div>
    </div>

    <template v-if="model.type === 'json'">
      <JsonExampleEditor :model="model" />
    </template>
    <template v-else-if="model.type === 'urlencoded' || model.type === 'multipart'">
      <ParamTable :model-value="fields" show-type :type-options="formTypeOptions" example-label="示例值" add-label="添加字段" />
      <div class="field-hint" v-if="model.type === 'multipart'">类型为 file 的字段示例值填文件名，例如 avatar.png</div>
    </template>
    <template v-else-if="model.type === 'raw'">
      <el-input v-model="model.rawText" type="textarea" :rows="7" class="mono" placeholder="原始请求体文本" spellcheck="false" />
    </template>
    <div v-else class="muted" style="padding: 6px 2px">该接口不携带请求体</div>
  </div>
</template>