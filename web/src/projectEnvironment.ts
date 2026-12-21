import { computed, type Ref } from 'vue'
import { useProjectStore } from './stores/project'
import type { Project } from './types'

export function useProjectEnvironment(project: Ref<Project | null>) {
  const store = useProjectStore()
  const selected = computed(() => {
    const current = project.value
    return current?.environments?.find(item => item.name === store.environments[current.id])
  })
  const environment = computed({
    get: () => selected.value?.name ?? '',
    set: (name: string) => {
      if (project.value) store.environments[project.value.id] = name
    },
  })
  const baseUrl = computed(() => selected.value?.baseUrl ?? project.value?.baseUrl ?? '')
  return { environment, baseUrl }
}
