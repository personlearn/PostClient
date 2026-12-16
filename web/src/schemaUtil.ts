// JSON Schema 拍平、示例推断与元信息合并（与后端 PostClient.Core.Schema 保持同一套规则）

export interface FlatField {
  name: string
  type: string
  required: boolean
  description: string
  format?: string
  enumText?: string
  node?: any
  parent?: any
  key?: string
}

export function primaryType(s: any): string {
  if (!s || typeof s !== 'object') return 'any'
  if (typeof s.type === 'string') return s.type
  if (Array.isArray(s.type)) return s.type.find((t: any) => t !== 'null') ?? 'any'
  if (s.properties) return 'object'
  if (s.items) return 'array'
  if (Array.isArray(s.enum)) return 'string'
  return 'any'
}

export function typeName(s: any): string {
  if (!s || typeof s !== 'object') return 'any'
  const nullable = Array.isArray(s.type) && s.type.includes('null')
  const t = primaryType(s)
  if (t === 'array' && s.items && typeof s.items === 'object') return `array<${typeName(s.items)}>` + (nullable ? '?' : '')
  return t + (nullable ? '?' : '')
}

function walkProps(obj: any, prefix: string, out: FlatField[], requiredOverride?: boolean) {
  const props = obj?.properties
  if (!props || typeof props !== 'object') return
  const req: string[] = Array.isArray(obj.required) ? obj.required : []
  for (const key of Object.keys(props)) {
    const ps = props[key]
    const name = prefix + key
    const isReq = requiredOverride === undefined ? req.includes(key) : requiredOverride
    if (!ps || typeof ps !== 'object') {
      out.push({ name, type: 'any', required: isReq, description: '', parent: obj, key })
      continue
    }
    out.push({
      name,
      type: typeName(ps),
      required: isReq,
      description: typeof ps.description === 'string' ? ps.description : '',
      format: typeof ps.format === 'string' ? ps.format : undefined,
      enumText: Array.isArray(ps.enum) ? ps.enum.join(' / ') : undefined,
      node: ps,
      parent: obj,
      key,
    })
    expand(ps, name, out)
  }
}

function expand(s: any, path: string, out: FlatField[]) {
  const t = primaryType(s)
  if (t === 'object' || s.properties) {
    walkProps(s, path + '.', out)
    return
  }
  if ((t === 'array' || s.items) && s.items && typeof s.items === 'object') {
    const it = s.items
    if (primaryType(it) === 'object' || it.properties) walkProps(it, path + '[].', out, false)
  }
}

export function flattenSchema(schema: any): FlatField[] {
  const out: FlatField[] = []
  if (!schema || typeof schema !== 'object') return out
  if (primaryType(schema) === 'array' && schema.items && typeof schema.items === 'object') {
    const it = schema.items
    if (primaryType(it) === 'object' || it.properties) {
      walkProps(it, '[].', out, false)
    } else {
      out.push({
        name: '[]',
        type: typeName(it),
        required: false,
        description: typeof it.description === 'string' ? it.description : '',
        node: it,
        parent: schema,
        key: 'items',
      })
    }
    return out
  }
  walkProps(schema, '', out)
  return out
}

export function setFieldRequired(f: FlatField, v: boolean) {
  if (!f.parent || !f.key) return
  const cur: string[] = Array.isArray(f.parent.required) ? [...f.parent.required] : []
  const i = cur.indexOf(f.key)
  if (v && i < 0) cur.push(f.key)
  if (!v && i >= 0) cur.splice(i, 1)
  if (cur.length) f.parent.required = cur
  else delete f.parent.required
}

const DATE_TIME = /^\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}(:\d{2})?(\.\d+)?(Z|[+-]\d{2}:?\d{2})?$/
const DATE = /^\d{4}-\d{2}-\d{2}$/

export function inferSchema(v: any): any {
  if (v === null || v === undefined) return { type: 'null' }
  if (Array.isArray(v)) {
    if (v.length === 0) return { type: 'array', items: {} }
    const items = v.map(inferSchema)
    return { type: 'array', items: mergeArrayItems(items) }
  }
  if (typeof v === 'object') {
    const properties: Record<string, any> = {}
    for (const k of Object.keys(v)) properties[k] = inferSchema(v[k])
    return { type: 'object', properties }
  }
  if (typeof v === 'string') {
    const s: any = { type: 'string' }
    if (DATE_TIME.test(v)) s.format = 'date-time'
    else if (DATE.test(v)) s.format = 'date'
    return s
  }
  if (typeof v === 'number') return { type: Number.isInteger(v) ? 'integer' : 'number' }
  if (typeof v === 'boolean') return { type: 'boolean' }
  return { type: 'string' }
}

function mergeArrayItems(items: any[]): any {
  const first = items[0]
  if (items.every((i) => i.type === 'object' && i.properties)) {
    const properties: Record<string, any> = {}
    for (const it of items) {
      for (const k of Object.keys(it.properties)) {
        if (!(k in properties)) properties[k] = it.properties[k]
      }
    }
    return { type: 'object', properties }
  }
  const types = new Set(items.map((i) => i.type))
  if (types.size === 1) return first
  return items.find((i) => i.type !== 'null') ?? first
}

/** 用示例重新推断 Schema 时，保留旧 Schema 里的字段说明与必填设置。 */
export function mergeSchemaMeta(next: any, prev: any): any {
  if (!next || !prev || typeof next !== 'object' || typeof prev !== 'object') return next
  if (typeof prev.description === 'string' && prev.description && !next.description) next.description = prev.description
  if (prev.type === 'object' && next.type === 'object' && prev.properties && next.properties) {
    const prevReq: string[] = Array.isArray(prev.required) ? prev.required : []
    for (const k of Object.keys(next.properties)) {
      if (prev.properties[k]) next.properties[k] = mergeSchemaMeta(next.properties[k], prev.properties[k])
    }
    const req = prevReq.filter((k) => k in next.properties)
    if (req.length) next.required = req
  }
  if (prev.type === 'array' && next.type === 'array' && prev.items && next.items) {
    next.items = mergeSchemaMeta(next.items, prev.items)
  }
  return next
}