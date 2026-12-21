<script setup lang="ts">
import { Delete, Plus } from '@element-plus/icons-vue'
import type { ParamDef } from '../types'
import VariableInput from './VariableInput.vue'

const props = defineProps<{
  modelValue: ParamDef[]
  showType?: boolean
  typeOptions?: string[]
  exampleLabel?: string
  addLabel?: string
  namePlaceholder?: string
  requiredFixed?: boolean
  hideAdd?: boolean
  variableNames?: string[]
}>()

function add() {
  props.modelValue.push({
    name: '',
    type: props.typeOptions && props.typeOptions.length ? props.typeOptions[0] : 'string',
    required: false,
    description: '',
    example: '',
  })
}

function remove(i: number) {
  props.modelValue.splice(i, 1)
}
</script>

<template>
  <div class="param-table-wrap">
    <table class="edit-table">
      <thead>
        <tr>
          <th style="width: 22%">名称</th>
          <th v-if="showType" style="width: 14%">类型</th>
          <th style="width: 54px">必填</th>
          <th style="width: 26%">{{ exampleLabel || '示例值' }}</th>
          <th>说明</th>
          <th style="width: 44px"></th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="(row, idx) in modelValue" :key="idx">
          <td>
            <el-input v-model="row.name" size="small" :placeholder="namePlaceholder || '参数名'" />
          </td>
          <td v-if="showType">
            <el-select v-if="typeOptions && typeOptions.length" v-model="row.type" size="small" style="width: 100%">
              <el-option v-for="t in typeOptions" :key="t" :label="t" :value="t" />
            </el-select>
            <el-input v-else v-model="row.type" size="small" />
          </td>
          <td class="center">
            <el-checkbox v-model="row.required" :disabled="requiredFixed" />
          </td>
          <td>
            <VariableInput v-model="row.example" :names="variableNames" size="small" placeholder="示例值" />
          </td>
          <td>
            <el-input v-model="row.description" size="small" placeholder="说明" />
          </td>
          <td class="center">
            <el-button text type="danger" size="small" @click="remove(idx)">
              <el-icon><Delete /></el-icon>
            </el-button>
          </td>
        </tr>
        <tr v-if="!modelValue.length">
          <td :colspan="showType ? 6 : 5" class="empty-cell">暂无内容</td>
        </tr>
      </tbody>
    </table>
    <el-button v-if="!hideAdd" size="small" plain class="add-row-btn" @click="add">
      <el-icon><Plus /></el-icon>{{ addLabel || '添加一行' }}
    </el-button>
  </div>
</template>