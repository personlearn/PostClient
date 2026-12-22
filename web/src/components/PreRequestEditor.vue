<script setup lang="ts">
import { computed } from 'vue'
import { emptyPreRequest, scriptLimit, signatureTemplate, type PreRequestConfig } from '../preRequest'

const props = defineProps<{ names?: string[]; ready?: boolean; showOutputHeaders?: boolean }>()
const model = defineModel<PreRequestConfig>()
const current = computed(() => model.value ?? emptyPreRequest())
const choices = computed(() => [...new Set([...(props.names ?? []), ...current.value.variables])])

function update(patch: Partial<PreRequestConfig>) {
  model.value = { ...current.value, ...patch }
}

function insertTemplate() {
  update({
    enabled: true,
    source: signatureTemplate,
    variables: [...new Set([...current.value.variables, 'sla'])],
    ...(props.showOutputHeaders && { outputHeaders: [...new Set([...(current.value.outputHeaders ?? []), 'x-signature'])] }),
  })
}
</script>

<template>
  <div class="script-editor">
    <div class="script-controls">
      <el-checkbox :model-value="current.enabled" @update:model-value="(value: unknown) => update({ enabled: value === true })">发送前运行脚本</el-checkbox>
      <el-button v-if="!current.source.trim()" size="small" @click="insertTemplate">使用 SHA-256 签名模板</el-button>
    </div>
    <template v-if="current.enabled || current.source">
      <el-select :model-value="current.variables" aria-label="脚本可用变量" :disabled="ready === false"
        multiple filterable placeholder="选择脚本可读取的项目变量" @update:model-value="(variables: string[]) => update({ variables })">
        <el-option v-for="name in choices" :key="name" :label="name" :value="name" />
      </el-select>
      <el-select v-if="showOutputHeaders" :model-value="current.outputHeaders ?? []" aria-label="脚本输出请求头"
        multiple filterable allow-create default-first-option placeholder="输入脚本生成的请求头名称，按回车添加"
        @update:model-value="(outputHeaders: string[]) => update({ outputHeaders })">
        <el-option v-for="name in current.outputHeaders ?? []" :key="name" :label="name" :value="name" />
      </el-select>
      <el-input :model-value="current.source" type="textarea" :rows="9" :maxlength="scriptLimit" class="mono" spellcheck="false"
        aria-label="Pre-request 脚本内容" placeholder="输入 JavaScript" @update:model-value="(source: string) => update({ source })" />
      <div class="field-hint">用 <code>pm.request.body.raw</code> 读取待发送的请求体。密钥放在项目变量中，通过 <code>pm.variables.get('变量名')</code> 读取。</div>
    </template>
  </div>
</template>

<style scoped>
.script-editor { display: grid; gap: 8px; }
.script-controls { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
</style>
