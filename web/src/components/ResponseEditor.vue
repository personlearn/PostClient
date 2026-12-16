<script setup lang="ts">
import { Delete, Plus } from '@element-plus/icons-vue'
import type { ResponseDef } from '../types'
import JsonExampleEditor from './JsonExampleEditor.vue'

const props = defineProps<{ modelValue: ResponseDef[] }>()

function add() {
  props.modelValue.push({ status: 200, description: '', headers: [], schema: undefined, example: undefined })
}

function remove(i: number) {
  props.modelValue.splice(i, 1)
}
</script>

<template>
  <div class="response-editor">
    <div v-for="(r, idx) in modelValue" :key="idx" class="resp-card">
      <div class="resp-head">
        <el-input v-model.number="r.status" type="number" size="small" style="width: 96px" placeholder="状态码" />
        <el-input v-model="r.description" size="small" placeholder="响应说明，如：成功 / 参数错误" style="flex: 1" />
        <el-button text type="danger" size="small" @click="remove(idx)">
          <el-icon><Delete /></el-icon> 删除
        </el-button>
      </div>
      <JsonExampleEditor :model="r" :rows="6" />
    </div>
    <el-button plain size="small" class="add-row-btn" @click="add">
      <el-icon><Plus /></el-icon>添加响应
    </el-button>
  </div>
</template>