import { defineStore } from 'pinia'
import { ref } from 'vue'
import type { Project } from '../types'
import { listProjects } from '../api'

export const useProjectStore = defineStore('projects', () => {
  const projects = ref<Project[]>([])
  const loading = ref(false)
  const loaded = ref(false)
  const environments = ref<Record<string, string>>({})
  let generation = 0

  function reset() {
    generation++
    projects.value = []
    environments.value = {}
    loading.value = false
    loaded.value = false
  }

  async function load(force = false) {
    if (loading.value) return
    if (loaded.value && !force) return
    loading.value = true
    const requestGeneration = generation
    try {
      const result = await listProjects()
      if (generation === requestGeneration) { projects.value = result; loaded.value = true }
    } finally {
      if (generation === requestGeneration) loading.value = false
    }
  }

  return { projects, loading, loaded, environments, load, reset }
})
