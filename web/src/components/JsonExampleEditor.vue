<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { flattenSchema, inferSchema, mergeSchemaMeta, setFieldRequired, type FlatField } from '../schemaUtil'

const props = defineProps<{
  model: { schema?: any; example?: any }
  rows?: number
}>()

function stringifyExample(): string {
  const ex = props.model.example
  if (ex === undefined || ex === null) return ''
  try {
    return JSON.stringify(ex, null, 2)
  } catch {
    return ''
  }
}

const exampleText = ref(stringifyExample())
const parseError = ref('')

watch(
  () => props.model,
  () => {
    exampleText.value = stringifyExample()
    parseError.value = ''
  },
)

watch(exampleText, (t) => {
  if (!t.trim()) {
    parseError.value = ''
    return
  }
  try {
    const parsed = JSON.parse(t)
    parseError.value = ''
    props.model.example = parsed
  } catch (e: any) {
    parseError.value = 'JSON 格式错误：' + e.message
  }
})

const fields = computed<FlatField[]>(() => flattenSchema(props.model.schema))

function generate() {
  const t = exampleText.value.trim()
  if (!t) {
    ElMessage.warning('请先在左侧填写 JSON 示例')
    return
  }
  let parsed: any
  try {
    parsed = JSON.parse(t)
  } catch (e: any) {
    ElMessage.error('JSON 示例格式错误：' + e.message)
    return
  }
  props.model.example = parsed
  props.model.schema = mergeSchemaMeta(inferSchema(parsed), props.model.schema)
  ElMessage.success('已根据示例生成字段表')
}

function onRequired(f: FlatField, v: any) {
  setFieldRequired(f, !!v)
}

function onDesc(f: FlatField, v: string) {
  if (f.node) f.node.description = v
}
</script>

<template>
  <div class="json-editor">
    <div class="json-editor-col">
      <div class="sub-head">
        <span class="sub-title">JSON 示例</span>
        <el-button size="small" type="primary" plain @click="generate">从示例生成字段</el-button>
      </div>
      <el-input
        v-model="exampleText"
        type="textarea"
        :rows="rows || 9"
        class="mono"
        placeholder='{ "id": 1, "name": "demo" }'
        spellcheck="false"
      />
      <div class="field-hint error" v-if="parseError">{{ parseError }}</div>
      <div class="field-hint" v-else>填写示例 JSON 后点击“从示例生成字段”，自动推断类型与层级；修改示例后需重新生成，字段说明与必填设置会保留。</div>
    </div>
    <div class="json-editor-col">
      <div class="sub-head">
        <span class="sub-title">字段说明</span>
        <span class="sub-meta" v-if="fields.length">{{ fields.length }} 个字段</span>
      </div>
      <div v-if="fields.length" class="fields-box">
        <table class="edit-table">
          <thead>
            <tr>
              <th style="width: 30%">字段</th>
              <th style="width: 22%">类型</th>
              <th style="width: 52px">必填</th>
              <th>说明</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="f in fields" :key="f.name">
              <td>
                <code class="field-name">{{ f.name }}</code>
              </td>
              <td>
                <span class="field-type">{{ f.type }}</span>
                <div class="field-extra" v-if="f.enumText">枚举：{{ f.enumText }}</div>
                <div class="field-extra" v-if="f.format">格式：{{ f.format }}</div>
              </td>
              <td class="center">
                <el-checkbox :model-value="f.required" @update:model-value="(v: any) => onRequired(f, v)" />
              </td>
              <td>
                <el-input
                  v-if="f.node"
                  :model-value="f.description"
                  size="small"
                  placeholder="字段说明"
                  @update:model-value="(v: string) => onDesc(f, v)"
                />
                <span v-else class="muted">—</span>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
      <div v-else class="empty-box">暂无字段：填写示例 JSON 后点击“从示例生成字段”</div>
    </div>
  </div>
</template>