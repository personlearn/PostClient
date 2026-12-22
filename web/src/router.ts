import { createRouter, createWebHistory } from 'vue-router'
import { appBase } from './appBase'
import { loadSession } from './auth'
import { currentUser, getToken, isAdmin } from './session'

const router = createRouter({
  history: createWebHistory(appBase),
  routes: [
    { path: '/login', name: 'login', component: () => import('./views/LoginView.vue') },
    { path: '/users', name: 'users', component: () => import('./views/UsersView.vue'), meta: { admin: true } },
    { path: '/', name: 'projects', component: () => import('./views/ProjectsView.vue') },
    { path: '/workbench', name: 'workbench', component: () => import('./views/DebugWorkbenchView.vue') },
    { path: '/projects/:id', name: 'project', component: () => import('./views/ProjectView.vue') },
    { path: '/projects/:projectId/documents', name: 'documents', component: () => import('./views/DocumentsView.vue') },
    { path: '/projects/:projectId/documents/new', name: 'document-new', component: () => import('./views/DocumentEditorView.vue') },
    { path: '/documents/:id', name: 'document-detail', component: () => import('./views/DocumentDetailView.vue') },
    { path: '/documents/:id/edit', name: 'document-edit', component: () => import('./views/DocumentEditorView.vue') },
    { path: '/projects/:projectId/endpoints/new', name: 'endpoint-new', component: () => import('./views/EndpointEditorView.vue') },
    { path: '/endpoints/:id', name: 'endpoint-detail', component: () => import('./views/EndpointDetailView.vue') },
    { path: '/endpoints/:id/edit', name: 'endpoint-edit', component: () => import('./views/EndpointEditorView.vue') },
    { path: '/:pathMatch(.*)*', redirect: '/' },
  ],
  scrollBehavior: () => ({ top: 0 }),
})

router.beforeEach(async to => {
  if (!getToken()) return to.name === 'login' ? true : { name: 'login', query: { redirect: to.fullPath } }
  try { await loadSession() } catch {
    if (!getToken()) return { name: 'login', query: { redirect: to.fullPath } }
    // Keep a reachable login page when the server is temporarily unavailable.
    if (to.name === 'login') return true
    throw new Error('无法连接服务器，请稍后重试')
  }
  if (!currentUser.value) return { name: 'login' }
  if (to.name === 'login' || (to.meta.admin && !isAdmin.value)) return '/'
  return true
})

export default router
