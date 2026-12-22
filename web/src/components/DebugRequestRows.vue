<script setup lang="ts">
import { Delete, Plus } from '@element-plus/icons-vue'
import VariableInput from './VariableInput.vue'
import type { RequestRow } from '../debugRequest'

const rows = defineModel<RequestRow[]>({ required: true })
defineProps<{ label: string; names: string[] }>()
</script>

<template>
  <div class="request-rows">
    <div v-for="(row, i) in rows" :key="i" class="request-row">
      <el-checkbox v-model="row.enabled" :aria-label="`启用${label} ${i + 1}`" />
      <el-input v-model="row.name" size="small" :placeholder="`${label}名称`" />
      <VariableInput v-model="row.value" :names="names" size="small" :placeholder="`${label}值`" />
      <el-button text type="danger" size="small" :aria-label="`删除${label} ${i + 1}`" @click="rows.splice(i, 1)">
        <el-icon><Delete /></el-icon>
      </el-button>
    </div>
    <el-button text type="primary" size="small" @click="rows.push({ enabled: true, name: '', value: '' })">
      <el-icon><Plus /></el-icon>添加{{ label }}
    </el-button>
  </div>
</template>

<style scoped>
.request-row { display: grid; grid-template-columns: auto minmax(84px, 2fr) minmax(0, 3fr) auto; gap: 8px; align-items: center; margin-bottom: 8px; }
</style>
