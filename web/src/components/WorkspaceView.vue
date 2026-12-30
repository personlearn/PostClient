<script setup lang="ts">
import { computed, nextTick, provide, ref, shallowReactive, watch } from 'vue'
import { useRouter, type RouteLocationRaw } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Close } from '@element-plus/icons-vue'
import { workspaceActionsKey, workspaceActiveKey, workspaceKey, workspaceLabel, type WorkspaceTab } from '../workspace'
import WorkspacePage from './WorkspacePage.vue'

const router = useRouter()
const tabs = shallowReactive<WorkspaceTab[]>([])
const tabStrip = ref<HTMLElement>()
const activeKey = computed(() => workspaceKey(router.currentRoute.value))
let sequence = 0

watch(router.currentRoute, (route, previous) => {
  const key = workspaceKey(route)
  const previousKey = previous ? workspaceKey(previous) : ''
  if (key !== previousKey) {
    const leaving = tabs.find(tab => tab.key === previousKey)
    if (leaving) leaving.scrollY = window.scrollY
  }
  let tab = tabs.find(item => item.key === key)
  if (key) {
    if (tab) {
      if (tab.route.fullPath !== route.fullPath) tab.route = route
      tab.visited = ++sequence
    } else {
      tab = shallowReactive({ key, route, label: workspaceLabel(route), visited: ++sequence, scrollY: 0, revision: 0 })
      tabs.push(tab)
    }
  }
  if (key !== previousKey) {
    const scrollY = tab?.scrollY ?? 0
    void nextTick(() => {
      if (activeKey.value !== key) return
      window.scrollTo(0, scrollY)
      tabStrip.value?.querySelector('[aria-current="page"]')?.scrollIntoView({ block: 'nearest', inline: 'nearest' })
    })
  }
}, { immediate: true, flush: 'sync' })

function invalidate(destination: RouteLocationRaw) {
  const key = workspaceKey(router.resolve(destination))
  const tab = tabs.find(item => item.key === key)
  if (tab) tab.revision++
}

let confirming = false
async function closeTab(key: string, destination?: RouteLocationRaw, saved = false) {
  const tab = tabs.find(item => item.key === key)
  if (!tab || confirming || (key === '/' && !destination)) return
  if (!saved && tab.busy?.()) { ElMessage.info('请等当前保存操作结束后再关闭'); return }
  if (!saved && tab.dirty?.()) {
    confirming = true
    try {
      await ElMessageBox.confirm('此页签有未保存的修改，关闭后会丢失。', '关闭页签', {
        type: 'warning', confirmButtonText: '放弃修改并关闭', cancelButtonText: '继续编辑',
      })
    } catch { return }
    finally { confirming = false }
  }
  if (activeKey.value === key) {
    const targetKey = destination && workspaceKey(router.resolve(destination))
    const target = targetKey ? tabs.find(item => item.key === targetKey) : undefined
    const recent = tabs.filter(item => item.key !== key).reduce<WorkspaceTab | undefined>(
      (latest, item) => !latest || item.visited > latest.visited ? item : latest, undefined)
    await router.replace(target?.route.fullPath ?? destination ?? recent?.route.fullPath ?? '/')
    if (activeKey.value === key) return
  }
  const index = tabs.indexOf(tab)
  if (index >= 0) tabs.splice(index, 1)
}

provide(workspaceActionsKey, { closeTab, invalidate })
provide(workspaceActiveKey, () => activeKey.value)
</script>

<template>
  <nav v-if="tabs.length" class="workspace-bar" aria-label="工作页签">
    <div ref="tabStrip" class="workspace-strip">
      <div v-for="tab in tabs" :key="tab.key" class="workspace-tab" :class="{ 'is-active': tab.key === activeKey }">
        <router-link v-slot="{ href, navigate }" :to="tab.route.fullPath" custom>
          <a :href="href" :aria-current="tab.key === activeKey ? 'page' : undefined" :title="tab.label"
            class="workspace-link" @click="navigate">{{ tab.label }}</a>
        </router-link>
        <button v-if="tab.key !== '/'" class="workspace-close" type="button" :title="`关闭 ${tab.label}`"
          :aria-label="`关闭 ${tab.label}`" @click="closeTab(tab.key)"><el-icon><Close /></el-icon></button>
      </div>
    </div>
  </nav>
  <WorkspacePage v-for="tab in tabs" :key="tab.key" :tab="tab" :active="tab.key === activeKey" />
  <router-view v-if="!activeKey" />
</template>

<style scoped>
.workspace-bar { position: sticky; top: 56px; z-index: 40; margin: -12px 0 20px; padding: 5px 0; background: var(--pc-bg); }
.workspace-strip { display: flex; gap: 5px; overflow-x: auto; padding: 3px 2px; border-bottom: 1px solid var(--pc-border); scrollbar-width: thin; }
.workspace-tab { display: flex; flex: 0 0 auto; align-items: center; max-width: min(240px, 75vw); border: 1px solid var(--pc-border); border-radius: 7px; background: var(--pc-card); color: var(--pc-text-2); }
.workspace-tab.is-active { background: var(--el-color-primary-light-9); border-color: var(--el-color-primary-light-5); color: var(--el-color-primary); }
.workspace-link { padding: 6px 9px; min-width: 0; text-decoration: none; color: inherit; font-size: 13px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.workspace-close { flex: 0 0 22px; display: grid; place-items: center; width: 22px; height: 22px; margin-right: 4px; padding: 0; border: 0; border-radius: 4px; background: transparent; color: inherit; cursor: pointer; }
.workspace-close:hover, .workspace-close:focus-visible { background: var(--el-fill-color); }
</style>
