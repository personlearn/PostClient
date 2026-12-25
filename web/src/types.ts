import type { PreRequestConfig } from './preRequest'

export interface ProjectVariableName {
  name: string
  inherited: boolean
}

export interface ProjectEnvironment {
  id: string
  name: string
  baseUrl: string
}

export interface Project {
  id: string
  key: string
  name: string
  description?: string
  baseUrl?: string
  environments?: ProjectEnvironment[]
  createdAt: string
  updatedAt: string
  endpointCount?: number
}

export interface ParamDef {
  name: string
  type: string
  required: boolean
  description?: string
  example?: string
}

export interface RequestBodyDef {
  type: string // none | json | urlencoded | multipart | raw
  contentType?: string
  fields?: ParamDef[]
  schema?: any
  example?: any
  rawText?: string
}

export interface AuthDef {
  type: string // none | bearer | basic
  token?: string
  username?: string
  password?: string
}

export interface RequestDef {
  headers: ParamDef[]
  pathParams: ParamDef[]
  queryParams: ParamDef[]
  body: RequestBodyDef
  auth: AuthDef
  preRequest?: PreRequestConfig
}

export interface ResponseDef {
  status: number
  description: string
  headers?: ParamDef[]
  schema?: any
  example?: any
  rawText?: string
}

export interface EndpointSummary {
  id: string
  projectId: string
  name: string
  method: string
  path: string
  tag?: string // legacy API name for the group
  tags?: string[]
  summary?: string
  status: string
  sortOrder: number
  version: number
  createdAt: string
  updatedAt: string
  projectKey?: string
  projectName?: string
}

export interface EndpointDetail extends EndpointSummary {
  description?: string
  request: RequestDef
  responses: ResponseDef[]
}

export interface CurlParseResult {
  url?: string
  rawBody?: string
  ok: boolean
  error?: string
  method: string
  path: string
  request: RequestDef
  responses: ResponseDef[]
  warnings: string[]
}

export interface ProjectDocumentSummary {
  id: string
  projectId: string
  title: string
  documentType: string
  tags: string[]
  isPinned: boolean
  version: number
  createdAt: string
  updatedAt: string
  createdBy?: string
  updatedBy?: string
}

export interface ProjectDocument extends ProjectDocumentSummary {
  content: string
  changeNote?: string
}

export interface ProjectLocalFile {
  id: string
  projectId: string
  name: string
  fileName: string
  mimeType?: string
  extension?: string
  size: number
  modifiedAt?: string
  tags: string[]
  isPinned: boolean
  version: number
  createdAt: string
  updatedAt: string
  createdBy?: string
  updatedBy?: string
}

export interface ProjectDocumentRevision {
  id: number
  documentId: string
  version: number
  title: string
  documentType: string
  content: string
  tags: string[]
  isPinned: boolean
  changeNote?: string
  changedBy?: string
  createdAt: string
}

export interface RevisionInfo {
  id: number
  version: number
  createdAt: string
  name?: string
  method?: string
  path?: string
  changeNote?: string
  changedBy?: string
}

export interface HttpSendResult {
  ok: boolean
  status: number
  statusText: string
  headers: { name: string; value: string }[]
  body: string
  durationMs: number
  sizeBytes: number
  truncated: boolean
  error?: string
}

export interface ImportResult {
  created: number
  updated: number
  deleted: number
}