<script setup lang="ts">
import { computed } from 'vue'

const props = defineProps<{
  names?: string[]
  size?: 'small'
  placeholder?: string
  password?: boolean
}>()
const value = defineModel<string | undefined>()
const hideValue = computed(() => props.password && !/^\{[A-Za-z_][A-Za-z0-9_.-]{0,63}\}$/.test(value.value ?? ''))

function insert(name: string) {
  const reference = `{${name}}`
  // An auth token or a plain value can be replaced in one click. Keep a typed header prefix.
  const prefix = /^(Bearer|Basic|Token)\s+/i.exec(value.value ?? '')?.[0] ?? ''
  value.value = prefix + reference
}
</script>

<template>
  <el-input v-model="value" :size="props.size" :placeholder="props.placeholder" :show-password="hideValue">
    <template v-if="names?.length" #append>
      <el-dropdown trigger="click" @command="insert">
        <el-button title="选择变量" aria-label="选择变量">变量</el-button>
        <template #dropdown>
          <el-dropdown-menu>
            <el-dropdown-item v-for="name in names" :key="name" :command="name"><code>{{ '{' + name + '}' }}</code></el-dropdown-item>
          </el-dropdown-menu>
        </template>
      </el-dropdown>
    </template>
  </el-input>
</template>
