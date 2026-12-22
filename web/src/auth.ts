import { http } from './api'
import { clearSession, currentUser, getToken, setSession, type UserAccount } from './session'

let pending: Promise<void> | null = null
export interface WelcomeCredentials { username: string; password: string }
export const getInitialSetup = () => http.get<{ welcome: WelcomeCredentials | null }>('/auth/setup').then(r => r.data.welcome)

export async function loadSession() {
  if (currentUser.value || !getToken()) return
  if (!pending) {
    pending = http.get<UserAccount>('/auth/me')
      .then(({ data }) => { currentUser.value = data })
      .finally(() => { pending = null })
  }
  await pending
}
export async function login(username: string, password: string) {
  const { data } = await http.post<{ token: string; user: UserAccount }>('/auth/login', { username, password })
  setSession(data.token, data.user)
}
export async function logout() {
  try { await http.post('/auth/logout') } finally { clearSession() }
}
export const changePassword = (currentPassword: string, newPassword: string) => http.post('/auth/password', { currentPassword, newPassword })
export interface SaveUserInput {
  username: string
  password: string
  role: 'admin' | 'user'
  enabled: boolean
  projectIds: string[]
  editableProjectIds: string[]
  documentProjectIds: string[]
  editableDocumentProjectIds: string[]
}
export const listUsers = () => http.get<UserAccount[]>('/users').then(r => r.data)
export const saveUser = (id: string | null, input: SaveUserInput) => id
  ? http.put<UserAccount>(`/users/${id}`, input).then(r => r.data)
  : http.post<UserAccount>('/users', input).then(r => r.data)
export const deleteUser = (id: string) => http.delete(`/users/${id}`)
