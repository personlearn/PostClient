import { defineStore } from 'pinia'
import { ref } from 'vue'
import type { Project } from '../types'
import { listProjects } from '../api'

export const useProjectStore = defineStore('projects', () => {
  const projects = ref<Project[]>([])
  const loading = ref(false)
  const loaded = ref(false)

  async function load(force = false) {
    if (loading.value) return
    if (loaded.value && !force) return
    loading.value = true
    try {
      projects.value = await listProjects()
      loaded.value = true
    } finally {
      loading.value = false
    }
  }

  return { projects, loading, loaded, load }
})