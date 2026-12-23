import axios from 'axios'
import { ElMessageBox } from 'element-plus'
import { h } from 'vue'
import { createEndpoint } from './api'
import type { EndpointDetail } from './types'

type DuplicateMatch = { id: string; name: string; method: string; url: string }

export async function createEndpointWithConfirmation(projectId: string, endpoint: EndpointDetail) {
  // Keep the confirmed payload identical to the one that triggered the warning.
  const payload: EndpointDetail = JSON.parse(JSON.stringify(endpoint))
  try {
    return await createEndpoint(projectId, payload)
  } catch (error) {
    if (!axios.isAxiosError(error) || error.response?.status !== 409 ||
      error.response.data?.code !== 'duplicate_endpoint') throw error

    const matches: DuplicateMatch[] = error.response.data.matches
    const message = h('div', [
      h('p', '当前项目已有相同请求方法和路径的接口。是否继续添加？'),
      h('ul', { class: 'duplicate-endpoint-list', tabindex: 0, 'aria-label': '匹配的接口' }, matches.map(match =>
        h('li', { key: match.id }, [
          h('strong', match.name),
          h('code', `${match.method} ${match.url}`),
        ]),
      )),
    ])
    const confirmed = await ElMessageBox.confirm(message, '发现重复接口', {
      type: 'warning',
      confirmButtonText: '继续添加',
      cancelButtonText: '取消',
      autofocus: false,
      closeOnClickModal: false,
      customClass: 'duplicate-endpoint-dialog',
    }).then(() => true, () => false)
    if (!confirmed) return
  }
  return createEndpoint(projectId, payload, true)
}
