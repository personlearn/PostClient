<script setup lang="ts">
import { computed } from 'vue'
import { Delete } from '@element-plus/icons-vue'
import type { DebugHistoryEntry } from '../debugHistory'
import { debugRequestUrl } from '../debugRequest'

const props = defineProps<{ entries: DebugHistoryEntry[]; selectedId: string; sending: boolean; error: string }>()
const emit = defineEmits<{
  restore: [entry: DebugHistoryEntry]
  remove: [id: string]
  clear: []
  save: []
}>()

const cards = computed(() => props.entries.map(entry => {
  let url = entry.draft.url
  try { url = debugRequestUrl(entry.draft) } catch { /* Show the original if URL parsing failed. */ }
  return { entry, url }
}))
</script>

<template>
  <div>
    <div class="history-heading">
      <span class="field-hint">此浏览器 · 保留 7 天</span>
      <el-button text type="danger" size="small" :disabled="!entries.length || sending" @click="emit('clear')">清空历史</el-button>
    </div>
    <p v-if="!entries.length" class="history-empty">暂无请求记录</p>
    <ul v-else class="history-list">
      <li v-for="{ entry, url } in cards" :key="entry.id" :class="{ selected: entry.id === selectedId }" :title="url">
        <button type="button" class="history-item" :disabled="sending" :aria-pressed="entry.id === selectedId" @click="emit('restore', entry)">
          <span><strong>{{ entry.draft.method }}</strong> <span class="muted">{{ entry.status ?? '失败' }}</span></span>
          <code>{{ url }}</code>
          <code v-if="entry.source" class="history-source">接口 · {{ entry.source.name }}</code>
          <small class="muted">{{ new Date(entry.createdAt).toLocaleString() }} · {{ entry.durationMs }} ms</small>
        </button>
        <el-button text size="small" :aria-label="`删除历史记录 ${entry.draft.method} ${entry.draft.url}`" :disabled="sending" @click="emit('remove', entry.id)">
          <el-icon><Delete /></el-icon>
        </el-button>
      </li>
    </ul>
    <el-button v-if="entries.some(entry => entry.id === selectedId)" text type="primary" :disabled="sending" @click="emit('save')">保存为接口</el-button>
    <el-alert v-if="error" :title="error" type="warning" :closable="false" show-icon />
  </div>
</template>

<style scoped>
.history-heading { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
.history-heading .field-hint { margin: 0; }
.history-empty { padding: 14px 0 0; color: var(--pc-text-3); }
.history-list { list-style: none; margin: 12px 0; padding: 0; max-height: 62vh; overflow-y: auto; }
.history-list li { display: flex; align-items: center; border-radius: 8px; }
.history-list li:hover, .history-list li.selected { background: var(--pc-bg); }
.history-item { display: grid; gap: 3px; min-width: 0; flex: 1; padding: 8px; border: 0; text-align: left; color: var(--pc-text); background: none; cursor: pointer; }
.history-item code { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
</style>
