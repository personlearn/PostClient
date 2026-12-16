import { computed, ref } from 'vue'

export interface UserAccount {
  id: string
  username: string
  role: 'admin' | 'user'
  enabled: boolean
  projectIds: string[]
  createdAt: string
}

const TOKEN_KEY = 'postclient_token'
export const currentUser = ref<UserAccount | null>(null)
export const isAdmin = computed(() => currentUser.value?.role === 'admin')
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
