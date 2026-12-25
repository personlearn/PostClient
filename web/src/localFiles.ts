import type { ProjectLocalFile } from './types'

interface LocalFileHandleRecord {
  id: string
  handle?: FileSystemFileHandle
  directory?: string
}

const DB_NAME = 'postclient-local-files'
const STORE_NAME = 'handles'
const DB_VERSION = 1
const memoryFiles = new Map<string, File>()

function openDb(): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const request = indexedDB.open(DB_NAME, DB_VERSION)
    request.onupgradeneeded = () => request.result.createObjectStore(STORE_NAME, { keyPath: 'id' })
    request.onsuccess = () => resolve(request.result)
    request.onerror = () => reject(request.error || new Error('无法打开本地文件存储'))
  })
}

async function getRecord(id: string): Promise<LocalFileHandleRecord | undefined> {
  const db = await openDb()
  const record = await new Promise<LocalFileHandleRecord | undefined>((resolve, reject) => {
    const request = db.transaction(STORE_NAME, 'readonly').objectStore(STORE_NAME).get(id)
    request.onsuccess = () => resolve(request.result as LocalFileHandleRecord | undefined)
    request.onerror = () => reject(request.error || new Error('无法读取本地文件绑定'))
  })
  db.close()
  return record
}

async function putRecord(record: LocalFileHandleRecord) {
  const db = await openDb()
  await new Promise<void>((resolve, reject) => {
    const request = db.transaction(STORE_NAME, 'readwrite').objectStore(STORE_NAME).put(record)
    request.onsuccess = () => resolve()
    request.onerror = () => reject(request.error || new Error('无法保存本地文件信息'))
  })
  db.close()
}

async function putHandle(id: string, handle: FileSystemFileHandle, directory?: string) {
  const current = await getRecord(id)
  await putRecord({ ...current, id, handle, ...(directory !== undefined ? { directory } : {}) })
}

async function getHandle(id: string): Promise<FileSystemFileHandle | undefined> {
  return (await getRecord(id))?.handle
}

export async function clearLocalFileBinding(id: string) {
  memoryFiles.delete(id)
  const db = await openDb()
  await new Promise<void>((resolve, reject) => {
    const request = db.transaction(STORE_NAME, 'readwrite').objectStore(STORE_NAME).delete(id)
    request.onsuccess = () => resolve()
    request.onerror = () => reject(request.error || new Error('无法清除本地文件绑定'))
  })
  db.close()
}

export async function chooseLocalFile(): Promise<{ file: File; handle?: FileSystemFileHandle }> {
  const picker = (window as Window & { showOpenFilePicker?: (options?: unknown) => Promise<FileSystemFileHandle[]> }).showOpenFilePicker
  if (picker) {
    const [handle] = await picker({ multiple: false })
    if (!handle) throw new DOMException('未选择文件', 'AbortError')
    return { file: await handle.getFile(), handle }
  }
  const file = await new Promise<File>((resolve, reject) => {
    const input = document.createElement('input')
    input.type = 'file'
    input.onchange = () => input.files?.[0] ? resolve(input.files[0]) : reject(new DOMException('未选择文件', 'AbortError'))
    input.oncancel = () => reject(new DOMException('未选择文件', 'AbortError'))
    input.click()
  })
  return { file }
}

export async function bindLocalFile(id: string, file: File, handle?: FileSystemFileHandle, directory?: string) {
  memoryFiles.set(id, file)
  if (handle) await putHandle(id, handle, directory)
  else if (directory !== undefined) await setLocalFileDirectory(id, directory)
}

export async function getLocalFileDirectory(id: string): Promise<string | undefined> {
  return (await getRecord(id))?.directory
}

export async function setLocalFileDirectory(id: string, directory: string) {
  const current = await getRecord(id)
  await putRecord({ ...current, id, directory: directory.trim() })
}

export async function readBoundLocalFile(id: string): Promise<File | undefined> {
  const memoryFile = memoryFiles.get(id)
  if (memoryFile) return memoryFile
  const handle = await getHandle(id)
  if (!handle) return undefined
  const permissionApi = handle as FileSystemFileHandle & { queryPermission?: (descriptor?: { mode: 'read' }) => Promise<PermissionState>; requestPermission?: (descriptor?: { mode: 'read' }) => Promise<PermissionState> }
  const permission = permissionApi.queryPermission ? await permissionApi.queryPermission({ mode: 'read' }) : 'granted'
  if (permission !== 'granted') {
    const requested = permissionApi.requestPermission ? await permissionApi.requestPermission({ mode: 'read' }) : 'denied'
    if (requested !== 'granted') return undefined
  }
  try { return await handle.getFile() } catch { return undefined }
}

export function localFileLabel(file: ProjectLocalFile) {
  return file.fileName || file.name
}

export function formatLocalFileSize(size: number) {
  if (size < 1024) return `${size} B`
  if (size < 1024 * 1024) return `${(size / 1024).toFixed(1)} KB`
  if (size < 1024 * 1024 * 1024) return `${(size / 1024 / 1024).toFixed(1)} MB`
  return `${(size / 1024 / 1024 / 1024).toFixed(1)} GB`
}
