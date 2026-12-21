<script setup lang="ts">
import type { Project } from '../types'

defineProps<{ project: Project }>()
const selected = defineModel<string>({ required: true })
</script>

<template>
  <el-select v-if="project.environments?.length" v-model="selected" :empty-values="[null, undefined]"
    aria-label="选择环境" placeholder="选择环境" style="width: 155px">
    <el-option label="默认环境" value="" />
    <el-option v-for="item in project.environments" :key="item.name" :label="item.name" :value="item.name" />
  </el-select>
</template>
