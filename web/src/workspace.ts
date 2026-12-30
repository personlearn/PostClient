import { computed, inject, watchEffect, type InjectionKey } from 'vue'
import type { RouteLocationNormalizedLoaded, RouteLocationRaw } from 'vue-router'

const labels: Record<string, string> = {
  projects: '项目', workbench: '调试台', project: '接口列表', documents: '文档管理',
  'endpoint-detail': '接口详情', 'endpoint-new': '新建接口', 'endpoint-edit': '编辑接口',
  'document-detail': '文档详情', 'document-new': '新建文档', 'document-edit': '编辑文档',
}

type PageRoute = Pick<RouteLocationNormalizedLoaded, 'name' | 'path' | 'query'>
export function workspaceKey(route: PageRoute) {
  if (typeof route.name !== 'string' || !Object.hasOwn(labels, route.name)) return ''
  return route.name === 'project' && route.query.tab === 'doc' ? `${route.path}?tab=doc` : route.path
}

export function workspaceLabel(route: PageRoute) {
  return route.name === 'project' && route.query.tab === 'doc' ? '接口文档' : labels[String(route.name)]
}

export interface WorkspaceTab {
  key: string
  route: RouteLocationNormalizedLoaded
  label: string
  visited: number
  scrollY: number
  revision: number
  dirty?: () => boolean
  busy?: () => boolean
}

export interface WorkspaceActions {
  closeTab: (key: string, destination?: RouteLocationRaw, saved?: boolean) => Promise<void>
  invalidate: (destination: RouteLocationRaw) => void
}

export const workspaceTabKey: InjectionKey<WorkspaceTab> = Symbol('workspace tab')
export const workspaceActionsKey: InjectionKey<WorkspaceActions> = Symbol('workspace actions')
export const workspaceActiveKey: InjectionKey<() => string> = Symbol('workspace active tab')

// Mount dialogs only on the active page so they release the global scroll lock.
export function useWorkspaceActivity() {
  const tab = inject(workspaceTabKey, null)
  const activeKey = inject(workspaceActiveKey, () => '')
  return computed(() => !tab || activeKey() === tab.key)
}

export function useWorkspacePage(options: { label?: () => string | undefined; dirty?: () => boolean; busy?: () => boolean } = {}) {
  const tab = inject(workspaceTabKey, null)
  const manager = inject(workspaceActionsKey, null)
  const isActive = useWorkspaceActivity()
  const revision = computed(() => tab?.revision ?? 0)
  if (tab) {
    tab.dirty = options.dirty
    tab.busy = options.busy
    if (options.label) watchEffect(() => { tab.label = options.label?.() || workspaceLabel(tab.route) })
  }
  return {
    isActive, revision,
    invalidate: (destination: RouteLocationRaw) => manager?.invalidate(destination),
    closeTo: (destination: RouteLocationRaw, saved = false) => tab && manager?.closeTab(tab.key, destination, saved),
  }
}
