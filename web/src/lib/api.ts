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
  /** Boşsa logo yok; logo değişince değişir. */
  logoVersion: string | null
  isActing: boolean
  canSwitch: boolean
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
  districtId: number | null
  address: string
  contactName: string
  contactEmail: string
  contactPhone: string
  buildings: number
  flats: number
  meters: number
  modems: number
  createdAt: string
}
export type SwitchTarget = { id: string; name: string; cityId: number; isActive: boolean }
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

export type Package = {
  buildings: number
  buildingLimit: number | null
  meters: number
  meterLimit: number | null
  startsOn: string | null
  endsOn: string | null
  state: 'active' | 'endingSoon' | 'grace' | 'expired' | 'notStarted'
  daysLeft: number | null
  readOnlyFrom: string | null
}

type Counts = { id: string; name: string; cityId: number; districtId: number | null; flatCount: number; meterCount: number; readCount: number; problemCount: number; modemCount: number; modemsOnline: number }
export type Block = Counts & { invoiceDay: number; readingEveryDays: number | null; modemImei: string | null; modemWaiting: boolean }
export type Property = Counts & { isSite: boolean; building: Block | null; blocks: Block[] }
export type Site = { id: string; name: string; cityId: number; districtId: number | null; address: string | null; blocks: Block[] }
export type Building = {
  id: string
  siteId: string | null
  siteName: string | null
  name: string
  cityId: number
  districtId: number | null
  address: string | null
  lowerCalorificValue: number
  waterTemperature: number
  gasUnitPrice: number
  waterUnitPrice: number
  serviceFee: number
  manipulationRate: number
  sharedRate: number
  invoiceDay: number
  readingEveryDays: number | null
  resetViaNetworkLayer: boolean
  flatCount: number
  meterCount: number
}

export type Modem = {
  id: string
  imei: string
  name: string | null
  state: 'waiting' | 'online' | 'offline'
  buildingId: string | null
  buildingName: string | null
  siteName: string | null
  meterCount: number
  resellerName: string | null
  lastDataAt: string | null
  connectedAt: string | null
  version: string | null
  reportsFault: boolean
}
export type ModemSummary = { total: number; online: number; offline: number; waiting: number }
export type UnknownModem = { imei: string; address: string | null; firstSeenAt: string; lastSeenAt: string; count: number }
export type ReadingProgress = { batchId: string; startedAt: string; total: number; done: number; failed: number; cancelled: number; open: number; currentMeter: string | null; currentMeterId: string | null; modemOnline: boolean; recent: { meterId: string; ok: boolean; at: string }[] }

export type MeterType = 'calorimeter' | 'hotWater' | 'coldWater' | 'electric' | 'heatShare'
export type Sharing = 'none' | 'buildingAverage' | 'buildingHighest' | 'buildingLowest'
export type Meter = {
  id: string
  number: string
  type: MeterType
  method: 'manual' | 'modem'
  room: string | null
  installedOn: string | null
  firstIndex: number | null
  lastIndex: number | null
  carriedUsage: number
  usage: number | null
  termFirstReadingAt: string | null
  termLastReadingAt: string | null
  lastAttemptAt: string | null
  isDefective: boolean
  problem: string | null
  flowTemp: number | null
  returnTemp: number | null
  volumeFlow: number | null
  manufacturer: string | null
  sharing: Sharing
  manipulationRate: number | null
  sharingIsPersistent: boolean
  isExempt: boolean
  exemptAmount: number | null
}
export type Flat = {
  id: string
  subscriberNo: number
  number: string
  type: 'flat' | 'shop' | 'caretaker'
  floorArea: number
  floor: number | null
  facade: string | null
  occupantName: string | null
  phone: string | null
  email: string | null
  phoneConsent: boolean
  emailConsent: boolean
  isManager: boolean
  isIncludedInShared: boolean
  isServiceFeeExempt: boolean
  meters: Meter[]
}
export type Reading = { at: string; meterNumber: string; index: number; source: 'modem' | 'manual' | 'excel' | 'replacement'; flowTemp: number | null; returnTemp: number | null; volumeFlow: number | null }

export const meterTypes: Record<MeterType, string> = { calorimeter: 'Kalorimetre', hotWater: 'Sıcak su', coldWater: 'Soğuk su', electric: 'Elektrik', heatShare: 'Isı pay ölçer' }
export const flatTypes = { flat: 'Daire', shop: 'Dükkan', caretaker: 'Kapıcı dairesi' } as const
export const sharings: Record<Sharing, string> = { none: 'Kendi okuması', buildingAverage: 'Bina ortalaması', buildingHighest: 'Binadaki en yüksek', buildingLowest: 'Binadaki en düşük' }
export const readingSources = { modem: 'Modem', manual: 'Elle', excel: 'Excel', replacement: 'Sayaç değişimi' } as const
export const rooms = {
  livingRoom: 'Oturma odası', lounge: 'Salon', kitchen: 'Mutfak', hallway: 'Antre', kidsRoom1: 'Çocuk odası 1', kidsRoom2: 'Çocuk odası 2',
  bathroom1: 'Banyo 1', bathroom2: 'Banyo 2', dressingRoom: 'Giyinme odası', bedroom: 'Yatak odası', studyRoom: 'Çalışma odası',
} as const
export const options = (map: Record<string, string>) => Object.entries(map).map(([value, label]) => ({ value, label }))

export type TermType = 'winter' | 'summer' | 'reset'
export type CostSharing = 'equal' | 'floorArea' | 'direct'
export type TermListItem = {
  id: string
  buildingId: string
  buildingName: string
  siteId: string | null
  siteName: string | null
  groupId: string | null
  name: string
  type: TermType
  startsAt: string
  endsAt: string
  dueDate: string | null
  invoiceTotal: number
  invoiceCount: number
  isApproved: boolean
  createdAt: string
}
export type Invoice = {
  id: string
  flatId: string
  subscriberNo: number
  flatNumber: string
  flatType: Flat['type']
  floorArea: number
  occupantName: string | null
  phone: string | null
  total: number
  meters: { number: string; type: MeterType; firstIndex: number | null; lastIndex: number | null; carriedUsage: number; usage: number; lastReadingAt: string | null; isDefective: boolean; sharing: Sharing; isExempt: boolean }[]
  lines: { group: string; label: string; amount: number }[]
  notes: string[]
}
export type Term = Omit<TermListItem, 'groupId' | 'invoiceCount' | 'isApproved'> & {
  gasPriceType: 'invoiced' | 'inferred'
  billDate: string | null
  parameters: { gasInvoiceAmount: number; waterUnitPrice: number; serviceFee: number; manipulationRate: number; sharedRate: number; waterTemperature: number; lowerCalorificValue: number }
  summary: { invoicedFloorArea: number; hotWaterUsage: number; averageUsagePerM2: number; invoicedGasUsage: number; waterHeatingCost: number; waterHeatingCostPerM3: number; heatingCost: number; heatingCostPerM2: number; heatingUnitPrice: number; sharedGasCost: number; hotWaterCityCost: number }
  waterInvoiceAmount: number | null
  gasUnitPrice: number
  uninvoicedExtraCosts: number
  undistributedExemptions: number
  description: string | null
  reminder: string | null
  approvedAt: string | null
  approvedBy: string | null
  canRevert: boolean
  invoices: Invoice[]
}
export type TermDraft = {
  buildingId: string
  buildingName: string
  startsAt: string | null
  blocked: string | null
  gasUnitPrice: number
  waterUnitPrice: number
  serviceFee: number
  manipulationRate: number
  sharedRate: number
  waterTemperature: number
  lowerCalorificValue: number
  meterCount: number
  missing: MissingMeter[]
}
export type MissingMeter = { id: string; flat: string; flatType: Flat['type']; occupantName: string | null; number: string; type: MeterType; firstIndex: number | null; lastIndex: number | null; reason: string; sharing: Sharing; manipulationRate: number | null; isResolved: boolean; needsSharing: boolean }
export type ExtraCost = { id: string; description: string; amount: number; sharing: CostSharing; isRecurring: boolean; isEnabled: boolean; flatIds: string[] }
export type SheetResult = {
  applied: boolean
  rows: number
  newFlats: number
  updatedFlats: number
  newMeters: number
  updatedMeters: number
  indexChanges: number
  errors: { row: number; text: string }[]
  warnings: { row: number; text: string }[]
}

export const termTypes: Record<TermType, string> = { winter: 'Kış', summer: 'Yaz', reset: 'Devir' }
export const costSharings: Record<CostSharing, string> = { equal: 'Dairelere eşit bölünür', floorArea: 'Daire alanına göre bölünür', direct: 'Her daireye bu tutar yazılır' }

/** Dosyayı indirir; hata olursa sayfa bozulmaz, sunucunun mesajı fırlatılır. */
export async function download(path: string, body?: unknown) {
  let res: Response
  try {
    res = await fetch(`/api/v1/${path}`, { method: body ? 'POST' : 'GET', headers: { 'X-Lumo': '1', ...(body ? { 'Content-Type': 'application/json' } : {}) }, body: body ? JSON.stringify(body) : undefined })
  } catch {
    throw new ApiError(0, 'offline', 'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edin.')
  }
  if (!res.ok) {
    const e = await res.json().catch(() => null)
    throw new ApiError(res.status, e?.code ?? 'unexpected', e?.message ?? 'Dosya hazırlanamadı.', e?.fields)
  }
  const name = /filename\*=UTF-8''([^;]+)/.exec(res.headers.get('Content-Disposition') ?? '')?.[1]
  const url = URL.createObjectURL(await res.blob())
  const a = Object.assign(document.createElement('a'), { href: url, download: name ? decodeURIComponent(name) : 'belge' })
  a.click()
  setTimeout(() => URL.revokeObjectURL(url), 60_000)
}

export type Totals = {
  sites: number
  buildings: number
  flats: number
  meters: number
  metersRead: number
  defective: number
  warnings: number
  unread: number
  modems: number
  modemsOnline: number
  modemsWaiting: number
  readingsLastDay: number
}
export type Overview = { resellers: number; pendingResellers: number; totals: Totals }
export type Charts = {
  days: { day: string; done: number; failed: number }[]
  types: { type: MeterType; total: number; read: number }[]
  /** Bayide binalar, yöneticide bayiler; oranı en düşük olan başta. */
  lowest: { id: string; name: string; siteName: string | null; total: number; read: number }[]
}
export type Dashboard = {
  totals: Totals
  active: { buildingId: string; buildingName: string; siteName: string | null; total: number; done: number; failed: number; currentMeter: string | null; modemOnline: boolean; startedAt: string }[]
  waitingTermCount: number
  waitingTerms: { id: string; buildingName: string; siteName: string | null; name: string; invoiceTotal: number; createdAt: string }[]
}
export type ProblemKind = 'all' | 'defective' | 'warning' | 'unread'
export type ProblemMeter = { id: string; number: string; type: MeterType; buildingId: string; buildingName: string; siteName: string | null; flatNumber: string; occupantName: string | null; kind: ProblemKind; problem: string | null; lastAttemptAt: string | null; lastReadingAt: string | null }
export type DeviceEvent = { id: string; at: string; kind: string; resellerName: string | null; buildingId: string | null; buildingName: string | null; imei: string | null; detail: string | null }
export type Audit = { id: string; at: string; action: string; userName: string | null; resellerName: string | null; detail: string | null }
export type BuildingReport = { buildingId: string; buildingName: string; siteName: string | null; terms: number; gasInvoices: number; invoiceTotal: number; heating: number; hotWater: number; coldWater: number }
export type ResellerReport = { id: string; name: string; cityId: number; buildings: number; buildingLimit: number | null; meters: number; meterLimit: number | null; modems: number; modemsOnline: number; endsOn: string | null; state: Package['state'] }

export const problemKinds = { defective: 'Okunamadı', warning: 'Uyarı var', unread: 'Bu dönem okunmadı' } as const
export const eventKinds: Record<string, string> = {
  modemActivated: 'Modem aktif oldu', modemConnected: 'Modem bağlandı', modemDisconnected: 'Modem bağlantısı koptu', modemMoved: 'Modemin binası değişti',
  meterFailed: 'Sayaç okunamadı', meterWarning: 'Sayaç uyarısı', readingStarted: 'Okuma başladı', readingCancelled: 'Okuma durduruldu',
}
export const auditActions: Record<string, string> = {
  'building.create': 'Bina ekledi', 'building.update': 'Binayı düzenledi', 'building.delete': 'Binayı sildi', 'site.create': 'Site ekledi', 'site.update': 'Siteyi düzenledi', 'site.delete': 'Siteyi sildi',
  'flat.delete': 'Daireyi sildi', 'meter.delete': 'Sayacı sildi', 'meter.number': 'Sayaç numarasını düzeltti', 'meter.replace': 'Sayacı değiştirdi', 'meter.first-index': 'İlk endeksi değiştirdi', 'meters.import': "Excel'den aktardı",
  'modem.delete': 'Modemi sildi', 'modem.imei': 'Modem IMEI değiştirdi', 'cost.delete': 'Gideri sildi', 'term.create': 'Dönem oluşturdu', 'term.approve': 'Dönemi onayladı', 'term.revert': 'Dönem onayını geri aldı', 'term.delete': 'Dönemi sildi',
  'profile.update': 'Bayi bilgilerini düzenledi', 'reseller.create': 'Bayi ekledi', 'reseller.reset-password': 'Bayi şifresini sıfırladı', 'reseller.apply': 'Hesap başvurusu yaptı', 'reseller.approve': 'Bayi başvurusunu onayladı', 'reseller.reject': 'Bayi başvurusunu reddetti', 'reseller.update': 'Bayiyi düzenledi', 'reseller.delete': 'Bayiyi sildi', 'reseller.logo': 'Logoyu değiştirdi', 'reseller.package': 'Paketi değiştirdi', 'reseller.switch': 'Bayi hesabına geçti',
  'role.create': 'Rol ekledi', 'role.update': 'Rolü düzenledi', 'role.delete': 'Rolü sildi', 'user.create': 'Kullanıcı ekledi', 'user.update': 'Kullanıcıyı düzenledi', 'user.delete': 'Kullanıcıyı sildi', 'user.set-password': 'Kullanıcıya şifre belirledi',
}
