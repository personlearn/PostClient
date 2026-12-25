import axios from 'axios'
import { appBase } from './appBase'
import { clearSession, getToken } from './session'
import type {
  CurlParseResult,
  EndpointDetail,
  EndpointSummary,
  HttpSendResult,
  ImportResult,
  Project,
  ProjectVariableName,
  RevisionInfo,
} from './types'

export const http = axios.create({ baseURL: `${appBase}api`, timeout: 120000 })

http.interceptors.request.use((config) => {
  const token = getToken()
  if (token) config.headers.Authorization = `Bearer ${token}`
  return config
})

http.interceptors.response.use(response => response, error => {
  if (axios.isAxiosError(error) && error.response?.status === 401 && error.config?.url !== '/auth/login') {
    clearSession()
    window.dispatchEvent(new Event('postclient-session-expired'))
  }
  return Promise.reject(error)
})

export function errMsg(e: unknown): string {
  if (axios.isAxiosError(e)) {
    const data = e.response?.data as any
    if (data && typeof data === 'object' && data.error) return String(data.error)
    if (e.code === 'ECONNABORTED') return '请求超时'
    return e.message || '请求失败'
  }
  const msg = (e as Error)?.message
  return msg || '未知错误'
}

// ---------------- 项目 ----------------
export const listProjects = () => http.get<Project[]>('/projects').then((r) => r.data)
export const getProject = (id: string) => http.get<Project>(`/projects/${id}`).then((r) => r.data)
export const createProject = (p: Partial<Project>) => http.post<Project>('/projects', p).then((r) => r.data)
export const updateProject = (id: string, p: Partial<Project>) => http.put<Project>(`/projects/${id}`, p).then((r) => r.data)
export const deleteProject = (id: string) => http.delete(`/projects/${id}`)

export const listProjectVariables = (id: string, environment: string) =>
  http.get<ProjectVariableName[]>(`/projects/${id}/variables`, { params: { environment } }).then(r => r.data)
export const saveProjectVariable = (id: string, environment: string, name: string, value: string) =>
  http.put(`/projects/${id}/variables/${encodeURIComponent(name)}`, { value }, { params: { environment } })
export const deleteProjectVariable = (id: string, environment: string, name: string) =>
  http.delete(`/projects/${id}/variables/${encodeURIComponent(name)}`, { params: { environment } })
export const resolveProjectVariables = (id: string, environment: string, names: string[]) =>
  http.post<Record<string, string>>(`/projects/${id}/variables/resolve`, { environment, names }).then(r => r.data)

// ---------------- 接口 ----------------
export const listEndpoints = (projectId: string, params?: { keyword?: string; tag?: string; tags?: string[]; method?: string; page?: number; pageSize?: number }) =>
  http.get<{ items: EndpointSummary[]; total: number }>(`/projects/${projectId}/endpoints`, { params, paramsSerializer: { indexes: null } }).then((r) => r.data)

export const getEndpoint = (id: string) => http.get<EndpointDetail>(`/endpoints/${id}`).then((r) => r.data)
export const createEndpoint = (projectId: string, ep: EndpointDetail, allowDuplicate = false) =>
  http.post<EndpointDetail>(`/projects/${projectId}/endpoints`, ep, {
    params: allowDuplicate ? { allowDuplicate: true } : undefined,
  }).then((r) => r.data)
export const updateEndpoint = (id: string, ep: EndpointDetail) => http.put<EndpointDetail>(`/endpoints/${id}`, ep).then((r) => r.data)
export const deleteEndpoint = (id: string) => http.delete(`/endpoints/${id}`)

// ---------------- cURL 解析 ----------------
export const parseCurl = (curl: string, debug = false) =>
  http.post<CurlParseResult>('/curl/parse', { curl }, { params: debug ? { debug } : undefined }).then(r => r.data)

// ---------------- 项目 Markdown 文档 ----------------
export interface DocumentWritePayload {
  title: string
  documentType: string
  content: string
  tags?: string[]
  isPinned?: boolean
  version?: number
  changeNote?: string
}
export const listProjectDocuments = (projectId: string, params?: { keyword?: string; documentType?: string; tags?: string[]; pinned?: boolean; page?: number; pageSize?: number }) =>
  http.get<{ items: import('./types').ProjectDocumentSummary[]; total: number }>(`/projects/${projectId}/documents`, { params, paramsSerializer: { indexes: null } }).then(r => r.data)
export const getProjectDocument = (id: string) => http.get<import('./types').ProjectDocument>(`/documents/${id}`).then(r => r.data)
export const createProjectDocument = (projectId: string, input: DocumentWritePayload) => http.post<import('./types').ProjectDocument>(`/projects/${projectId}/documents`, input).then(r => r.data)
export const updateProjectDocument = (id: string, input: DocumentWritePayload) => http.put<import('./types').ProjectDocument>(`/documents/${id}`, input).then(r => r.data)
export const deleteProjectDocument = (id: string) => http.delete(`/documents/${id}`)
export const pinProjectDocument = (id: string, version: number, pinned: boolean) => http.post<import('./types').ProjectDocument>(`/documents/${id}/pin`, { version, isPinned: pinned }).then(r => r.data)
export const listProjectDocumentRevisions = (id: string) => http.get<import('./types').ProjectDocumentRevision[]>(`/documents/${id}/revisions`).then(r => r.data)
export const getProjectDocumentRevision = (id: string, revisionId: number) => http.get<import('./types').ProjectDocument>(`/documents/${id}/revisions/${revisionId}`).then(r => r.data)
export const restoreProjectDocumentRevision = (id: string, revisionId: number, version: number) => http.post<import('./types').ProjectDocument>(`/documents/${id}/revisions/${revisionId}/restore`, { version }).then(r => r.data)
export const listProjectTags = (projectId: string) => http.get<string[]>(`/projects/${projectId}/tags`).then(r => r.data)

export interface LocalFileWritePayload {
  name: string
  fileName: string
  mimeType?: string
  extension?: string
  size: number
  modifiedAt?: string
  tags?: string[]
  isPinned?: boolean
  version?: number
}
export const listProjectLocalFiles = (projectId: string, params?: { keyword?: string; tags?: string[]; pinned?: boolean }) =>
  http.get<{ items: import('./types').ProjectLocalFile[]; total: number }>(`/projects/${projectId}/local-files`, { params, paramsSerializer: { indexes: null } }).then(r => r.data)
export const createProjectLocalFile = (projectId: string, input: LocalFileWritePayload) =>
  http.post<import('./types').ProjectLocalFile>(`/projects/${projectId}/local-files`, input).then(r => r.data)
export const updateProjectLocalFile = (id: string, input: LocalFileWritePayload) =>
  http.put<import('./types').ProjectLocalFile>(`/local-files/${id}`, input).then(r => r.data)
export const deleteProjectLocalFile = (id: string) => http.delete(`/local-files/${id}`)

// ---------------- 文档与导出 ----------------
export const getProjectDoc = (id: string, mask = false, tags: string[] = [], environment?: string) =>
  http.get(`/projects/${id}/doc`, { params: { mask, tags, environment }, paramsSerializer: { indexes: null }, responseType: 'text', transformResponse: [(d) => d] }).then((r) => r.data as string)

export const getEndpointDoc = (id: string, mask = false, environment?: string) =>
  http.get(`/endpoints/${id}/doc`, { params: { mask, environment }, responseType: 'text', transformResponse: [(d) => d] }).then((r) => r.data as string)

export const getEndpointCurl = (id: string, mask = false, environment?: string) =>
  http.get<{ curl: string }>(`/endpoints/${id}/curl`, { params: { mask, environment } }).then((r) => r.data.curl)

export async function downloadProjectExport(id: string, format: 'md' | 'zip' | 'jsonl', mask: boolean, filename: string, tags: string[] = [], environment?: string) {
  const res = await http.get(`/projects/${id}/export`, { params: { format, mask, tags, environment }, paramsSerializer: { indexes: null }, responseType: 'blob' })
  triggerBlobDownload(res.data, filename)
}

export function triggerBlobDownload(blob: Blob, filename: string) {
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = filename
  document.body.appendChild(a)
  a.click()
  a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 2000)
}

export const importJsonl = (id: string, mode: 'merge' | 'replace', content: string) =>
  http
    .post<ImportResult>(`/projects/${id}/import`, content, { params: { mode }, headers: { 'Content-Type': 'text/plain; charset=utf-8' } })
    .then((r) => r.data)

// ---------------- 在线调试 ----------------
export interface SendRequestPayload {
  method: string
  url: string
  headers: { name: string; value: string }[]
  body?: string | null
  timeoutMs?: number
}
export const sendHttpRequest = (payload: SendRequestPayload) =>
  http.post<HttpSendResult>('/http/send', payload).then((r) => r.data)

// ---------------- 变更历史 ----------------
export const listRevisions = (id: string) => http.get<RevisionInfo[]>(`/endpoints/${id}/revisions`).then((r) => r.data)
export const getRevision = (id: string, revId: number) => http.get<EndpointDetail>(`/endpoints/${id}/revisions/${revId}`).then((r) => r.data)
export const restoreRevision = (id: string, revId: number) =>
  http.post<EndpointDetail>(`/endpoints/${id}/revisions/${revId}/restore`, {}).then((r) => r.data)
