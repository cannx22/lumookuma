import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState, useSyncExternalStore } from 'react'
import { useNavigate } from 'react-router'
import { toast } from 'sonner'
import { api, ApiError, type City, type Me, type ReadingProgress, type SwitchTarget } from './api'

export const useMe = () =>
  useQuery({
    queryKey: ['me'],
    queryFn: async () => {
      try {
        return await api<Me>('GET', 'auth/me')
      } catch (e) {
        if (e instanceof ApiError && e.status === 401) return null
        throw e
      }
    },
    staleTime: 60_000,
  })

export function useCan() {
  const { data } = useMe()
  return (permission: string) => data?.permissions.includes(permission) ?? false
}

export const useCities = () => useQuery({ queryKey: ['cities'], queryFn: () => api<City[]>('GET', 'cities'), staleTime: Infinity })

/** "Kadıköy, İstanbul" */
export function usePlace() {
  const { data } = useCities()
  return (x: { cityId: number; districtId: number | null }) => {
    const city = data?.find((c) => c.id === x.cityId)
    return [city?.districts.find((d) => d.id === x.districtId)?.name, city?.name].filter(Boolean).join(', ')
  }
}

export const useBuildings = (enabled = true) => useQuery({ enabled, queryKey: ['properties', 'options'], queryFn: () => api<{ id: string; name: string; siteId: string | null; siteName: string | null; hasModem: boolean }[]>('GET', 'buildings') })

/** Binanın süren veya son okuması; okuma sürerken sık yenilenir. */
export const useReading = (buildingId: string) => useQuery({
  queryKey: ['reading', buildingId], queryFn: () => api<ReadingProgress | null>('GET', `buildings/${buildingId}/reading`),
  refetchInterval: (q) => (q.state.data?.open ? 1_500 : 20_000),
})

// "3 dakika önce" yazıları tek zamanlayıcıyla ilerler.
let now = Date.now()
const watchers = new Set<() => void>()
let timer = 0
const tick = () => { now = Date.now(); watchers.forEach((f) => f()) }
const watch = (f: () => void) => {
  if (watchers.add(f).size === 1) { now = Date.now(); timer = window.setInterval(tick, 10_000) }
  return () => { if (watchers.delete(f) && watchers.size === 0) window.clearInterval(timer) }
}
export function useAgo(iso: string | null) {
  const at = useSyncExternalStore(watch, () => now)
  if (!iso) return null
  const minutes = Math.floor((Math.max(at, Date.parse(iso)) - Date.parse(iso)) / 60_000)
  if (minutes < 1) return 'Az önce'
  if (minutes < 60) return `${minutes} dakika önce`
  return minutes < 1440 ? `${Math.floor(minutes / 60)} saat önce` : `${Math.floor(minutes / 1440)} gün önce`
}

export function useDebounced<T>(value: T, ms = 300) {
  const [v, set] = useState(value)
  useEffect(() => {
    const t = setTimeout(() => set(value), ms)
    return () => clearTimeout(t)
  }, [value, ms])
  return v
}

/** Kaydetme işlemi: bekleme durumu, alan hataları ve bildirimler tek yerde. Doğrulamanın sahibi sunucudur. */
export function useSubmit(invalidate: string[] = []) {
  const qc = useQueryClient()
  const [busy, setBusy] = useState(false)
  const [errors, setErrors] = useState<Record<string, string>>({})

  async function run<T>(action: () => Promise<T>, done?: (result: T) => void, success?: string) {
    if (busy) return
    setBusy(true)
    setErrors({})
    try {
      const result = await action()
      await Promise.all(invalidate.map((k) => qc.invalidateQueries({ queryKey: [k] })))
      if (success) toast.success(success)
      done?.(result)
    } catch (e) {
      const err = e instanceof ApiError ? e : new ApiError(0, 'unexpected', 'Beklenmeyen bir hata oluştu.')
      setErrors(err.fields)
      if (err.status === 401 && err.code === 'unauthenticated') qc.setQueryData(['me'], null)
      toast.error(err.message)
    } finally {
      setBusy(false)
    }
  }
  return { busy, errors, run }
}

/** Hesap değişince önceki bayinin önbellekteki verisi ekranda kalmamalı. */
export function useReset() {
  const qc = useQueryClient()
  const navigate = useNavigate()
  return async () => {
    navigate('/')
    await qc.resetQueries()
  }
}

/** Bayi hesabına geçer; null yönetici hesabına döner. Bir bayiden diğerine doğrudan geçilebilir. */
export function useSwitch() {
  const { busy, run } = useSubmit()
  const reset = useReset()
  return { busy, to: (resellerId: string | null) => run(() => (resellerId ? api('POST', 'auth/switch-reseller', { resellerId }) : api('DELETE', 'auth/switch-reseller')), reset) }
}
export const useSwitchTargets = (enabled: boolean) => useQuery({ queryKey: ['switch-targets'], queryFn: () => api<SwitchTarget[]>('GET', 'auth/resellers'), enabled })

/** Büyük küçük harf ve Türkçe karakter farkı gözetmez: "isik" yazınca "Işık" bulunur. */
export const fold = (text: string) => text.toLocaleLowerCase('tr').normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/ı/g, 'i')

/** http ile açılan sayfada tarayıcı pano erişimini kapatır; o zaman eski yöntem kullanılır. */
export async function copyText(text: string) {
  if (navigator.clipboard) return navigator.clipboard.writeText(text)
  const area = Object.assign(document.createElement('textarea'), { value: text, readOnly: true })
  area.style.cssText = 'position:fixed;opacity:0'
  // Açık pencere odağı kendinde tutar; alan pencerenin içine konmazsa seçilemez.
  ;(document.querySelector('[role=dialog]') ?? document.body).append(area)
  area.select()
  const ok = document.execCommand('copy')
  area.remove()
  if (!ok) throw new Error('copy')
}

export const formatDate = (iso: string | null, time = false) =>
  iso ? new Date(iso).toLocaleString('tr-TR', time ? { dateStyle: 'medium', timeStyle: 'short' } : { dateStyle: 'medium' }) : '—'

const plain = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 3 })
const currency = new Intl.NumberFormat('tr-TR', { style: 'currency', currency: 'TRY' })
export const formatNumber = (v: number | null | undefined) => (v == null ? '—' : plain.format(v))
/** Tamamlanmadan %100 yazılmaz: 999/1000 "%99" görünür. */
export const formatRate = (part: number, all: number) => (all === 0 ? '—' : `%${Math.floor((part / all) * 100)}`)
export const formatMoney = (v: number | null | undefined) => (v == null ? '—' : currency.format(v))

/** "1.234,5", "1234,5" ve "1234.5" aynı sayıdır. "9.000" Türkçe yazımdaki gibi dokuz bindir, dokuz değil. Boşsa null, okunamıyorsa NaN döner. */
export function parseNumber(text: string): number | null {
  const t = text.trim().replace(/\s/g, '')
  if (!t) return null
  return Number(t.includes(',') || /^\d{1,3}(\.\d{3})+$/.test(t) ? t.replace(/\./g, '').replace(',', '.') : t)
}
/** Okunamayan sayı sunucuya -1 gider; alanın kendi hata metni gösterilir. */
export const sendNumber = (text: string) => {
  const n = parseNumber(text)
  return n !== null && Number.isNaN(n) ? -1 : n
}
export const inputNumber = (v: number | null | undefined) => (v == null ? '' : String(v).replace('.', ','))
