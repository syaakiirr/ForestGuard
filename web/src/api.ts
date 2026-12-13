export type Role = 'Applicant' | 'TeamLeader' | 'Officer' | 'Supervisor' | 'Admin'

export interface User {
  id: string
  email: string
  fullName: string
  phone?: string
  roles: Role[]
  isActive: boolean
  companyId?: string | null
  companyName?: string | null
  companyStatus?: string | null
}

export type Geo = GeoJSON.Geometry
export interface FC<P = Record<string, unknown>> {
  type: 'FeatureCollection'
  features: { type: 'Feature'; geometry: Geo; properties: P }[]
}

const TOKEN_KEY = 'fg.token'
export const tokenStore = {
  get: () => sessionStorage.getItem(TOKEN_KEY),
  set: (t: string) => sessionStorage.setItem(TOKEN_KEY, t),
  clear: () => sessionStorage.removeItem(TOKEN_KEY),
}

export class ApiError extends Error {
  status: number
  errors: string[]
  constructor(status: number, message: string, errors: string[] = []) {
    super(message)
    this.status = status
    this.errors = errors
  }
}

let onUnauthorized: () => void = () => {}
export const setUnauthorizedHandler = (fn: () => void) => { onUnauthorized = fn }

async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
  const headers: Record<string, string> = {}
  const token = tokenStore.get()
  if (token) headers.Authorization = `Bearer ${token}`
  let payload: BodyInit | undefined
  if (body instanceof FormData) payload = body
  else if (body !== undefined) {
    headers['Content-Type'] = 'application/json'
    payload = JSON.stringify(body)
  }
  let res: Response
  try {
    res = await fetch(path, { method, headers, body: payload })
  } catch {
    throw new ApiError(0, 'Tidak dapat menghubungi pelayan. Semak sambungan rangkaian.')
  }
  if (res.status === 401 && token) onUnauthorized()
  if (!res.ok) {
    let msg = res.statusText || `HTTP ${res.status}`
    let errors: string[] = []
    try {
      const j = await res.json()
      msg = j.error ?? j.title ?? msg
      errors = j.errors ? (Array.isArray(j.errors) ? j.errors : Object.values(j.errors).flat() as string[]) : []
    } catch { /* non-JSON error */ }
    if (res.status === 403 && msg === res.statusText) msg = 'Anda tidak mempunyai kebenaran untuk tindakan ini.'
    throw new ApiError(res.status, msg, errors)
  }
  if (res.status === 204) return undefined as T
  const ct = res.headers.get('content-type') ?? ''
  return (ct.includes('json') ? res.json() : res.blob()) as Promise<T>
}

export const api = {
  get: <T>(p: string) => request<T>('GET', p),
  post: <T>(p: string, b?: unknown) => request<T>('POST', p, b ?? {}),
  put: <T>(p: string, b?: unknown) => request<T>('PUT', p, b),
  patch: <T>(p: string, b?: unknown) => request<T>('PATCH', p, b),
  del: <T>(p: string) => request<T>('DELETE', p),
}

/** Download an authenticated file (CSV/zip) through a blob URL. */
export async function download(path: string, filename: string) {
  const blob = await request<Blob>('GET', path)
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = filename
  a.click()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}

export const fmt = {
  date: (s?: string | null) => (s ? new Date(s).toLocaleDateString('ms-MY', { day: '2-digit', month: 'short', year: 'numeric' }) : '–'),
  dateTime: (s?: string | null) => (s ? new Date(s).toLocaleString('ms-MY', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }) : '–'),
  ha: (n?: number | null) => (n == null ? '–' : `${n.toLocaleString('ms-MY', { maximumFractionDigits: 2 })} ha`),
  bytes: (n: number) => (n > 1048576 ? `${(n / 1048576).toFixed(1)} MB` : `${Math.ceil(n / 1024)} KB`),
}
