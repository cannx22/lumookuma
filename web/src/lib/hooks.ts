import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { toast } from 'sonner'
import { api, ApiError, type City, type Me } from './api'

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

export const formatDate = (iso: string | null, time = false) =>
  iso ? new Date(iso).toLocaleString('tr-TR', time ? { dateStyle: 'medium', timeStyle: 'short' } : { dateStyle: 'medium' }) : '—'
