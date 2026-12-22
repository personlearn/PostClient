import { computed, ref } from 'vue'

export interface UserAccount {
  id: string
  username: string
  role: 'admin' | 'user'
  enabled: boolean
  projectIds: string[]
  editableProjectIds: string[]
  documentProjectIds: string[]
  editableDocumentProjectIds: string[]
  createdAt: string
}

const TOKEN_KEY = 'postclient_token'
export const currentUser = ref<UserAccount | null>(null)
export const isAdmin = computed(() => currentUser.value?.role === 'admin')
export const canEditEndpoints = (projectId: string) =>
  isAdmin.value || currentUser.value?.editableProjectIds?.includes(projectId) === true
export const canViewDocuments = (projectId: string) =>
  isAdmin.value || currentUser.value?.documentProjectIds?.includes(projectId) === true
export const canEditDocuments = (projectId: string) =>
  isAdmin.value || currentUser.value?.editableDocumentProjectIds?.includes(projectId) === true
export const getToken = () => sessionStorage.getItem(TOKEN_KEY)
export function setSession(token: string, user: UserAccount) {
  sessionStorage.setItem(TOKEN_KEY, token)
  currentUser.value = user
}
export function clearSession() {
  sessionStorage.removeItem(TOKEN_KEY)
  localStorage.removeItem('postclient_api_key')
  currentUser.value = null
}
