export class ApiError extends Error {
  status: number
  code: string
  fields: Record<string, string>
  constructor(status: number, code: string, message: string, fields?: Record<string, string> | null) {
    super(message)
    this.status = status
    this.code = code
    this.fields = fields ?? {}
  }
}

export async function api<T = void>(method: string, path: string, body?: unknown): Promise<T> {
  let res: Response
  try {
    const raw = body instanceof Blob
    res = await fetch(`/api/v1/${path}`, {
      method,
      headers: { 'X-Lumo': '1', ...(body !== undefined && !raw ? { 'Content-Type': 'application/json' } : {}) },
      body: body === undefined ? undefined : raw ? body : JSON.stringify(body),
    })
  } catch {
    throw new ApiError(0, 'offline', 'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edin.')
  }
  const text = await res.text()
  let data = null
  try {
    data = text ? JSON.parse(text) : null
  } catch {
    // JSON olmayan yanıt (ör. vekil sunucu hatası) aşağıda genel hata olur.
  }
  if (!res.ok) throw new ApiError(res.status, data?.code ?? 'unexpected', data?.message ?? 'Beklenmeyen bir hata oluştu.', data?.fields)
  return data as T
}

export type Paged<T> = { items: T[]; total: number }

export type Me = {
  id: string
  fullName: string
  email: string
  kind: 'admin' | 'reseller'
  mustChangePassword: boolean
  resellerId: string | null
  resellerName: string | null
  isActing: boolean
  permissions: string[]
}

export type User = {
  id: string
  fullName: string
  email: string
  phone: string | null
  roleId: string
  roleName: string
  isActive: boolean
  mustChangePassword: boolean
  lastLoginAt: string | null
  createdAt: string
}

export type Role = { id: string; name: string; isSystem: boolean; permissions: string[]; userCount: number }
export type PermissionInfo = { name: string; group: string; label: string }
export type City = { id: number; name: string; districts: { id: number; name: string }[] }

export type ResellerListItem = {
  id: string
  name: string
  type: ResellerType
  isActive: boolean
  cityId: number
  contactName: string
  contactEmail: string
  contactPhone: string
  userCount: number
  hasLogo: boolean
  createdAt: string
}
export type ResellerType = 'distributor' | 'main' | 'sub'
export type Reseller = {
  id: string
  name: string
  type: ResellerType
  accountType: 'soleProprietorship' | 'limitedCompany'
  parentId: string | null
  isActive: boolean
  cityId: number
  districtId: number | null
  address: string
  website: string | null
  ministryDocumentNo: string | null
  contactName: string
  contactEmail: string
  contactPhone: string
  smtp: { host: string | null; port: number | null; userName: string | null; hasPassword: boolean; useSsl: boolean; fromAddress: string | null }
  sms: { header: string | null; userCode: string | null; hasPassword: boolean }
  hasLogo: boolean
}

export const resellerTypes: Record<ResellerType, string> = { distributor: 'Distribütör', main: 'Ana bayi', sub: 'Alt bayi' }
export const accountTypes = { soleProprietorship: 'Şahıs şirketi', limitedCompany: 'Limited / anonim şirket' } as const
