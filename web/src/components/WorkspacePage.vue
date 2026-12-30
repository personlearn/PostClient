<script setup lang="ts">
import { provide, computed } from 'vue'
import { routeLocationKey, type RouteLocationNormalizedLoaded } from 'vue-router'
import { workspaceTabKey, type WorkspaceTab } from '../workspace'

const props = defineProps<{ tab: WorkspaceTab; active: boolean }>()
provide(workspaceTabKey, props.tab)
// A cached page reads its own URL even when another tab is the active route.
provide(routeLocationKey, new Proxy({} as RouteLocationNormalizedLoaded, {
  get: (_, key: keyof RouteLocationNormalizedLoaded) => props.tab.route[key],
}))
const component = computed(() => props.tab.route.matched.at(-1)?.components?.default)
</script>

<template>
  <KeepAlive>
    <component :is="component" v-if="active && component" />
  </KeepAlive>
</template>
