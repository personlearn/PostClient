import { createRouter, createWebHistory } from 'vue-router'

const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/', name: 'projects', component: () => import('./views/ProjectsView.vue') },
    { path: '/projects/:id', name: 'project', component: () => import('./views/ProjectView.vue') },
    { path: '/projects/:projectId/endpoints/new', name: 'endpoint-new', component: () => import('./views/EndpointEditorView.vue') },
    { path: '/endpoints/:id', name: 'endpoint-edit', component: () => import('./views/EndpointEditorView.vue') },
    { path: '/:pathMatch(.*)*', redirect: '/' },
  ],
  scrollBehavior: () => ({ top: 0 }),
})

export default router