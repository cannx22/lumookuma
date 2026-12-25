import { useSyncExternalStore } from 'react'

export type Theme = 'light' | 'dark' | 'system'
const key = 'lumo-gorunum'
const device = window.matchMedia('(prefers-color-scheme: dark)')
const listeners = new Set<() => void>()

function read(): Theme {
  try {
    const t = localStorage.getItem(key)
    return t === 'light' || t === 'dark' ? t : 'system'
  } catch { return 'system' }
}
let current = read()
const isDark = () => current === 'dark' || (current === 'system' && device.matches)

function apply() {
  document.documentElement.classList.toggle('dark', isDark())
  document.querySelector('meta[name=theme-color]')?.setAttribute('content', isDark() ? '#0c0f15' : '#f4f6fa')
  listeners.forEach((f) => f())
}
device.addEventListener('change', apply)
// Başka sekmede değiştirilen görünüm burada da geçerli olur.
window.addEventListener('storage', (e) => { if (e.key === key || e.key === null) { current = read(); apply() } })
apply()

/** Seçim bu tarayıcıda saklanır; hesap değiştirince veya çıkış yapınca değişmez. */
export function setTheme(t: Theme) {
  current = t
  try { if (t === 'system') localStorage.removeItem(key); else localStorage.setItem(key, t) } catch { /* saklanamazsa bu oturumda geçerlidir */ }
  apply()
}

const subscribe = (f: () => void) => { listeners.add(f); return () => { listeners.delete(f) } }
export const useTheme = () => ({ theme: useSyncExternalStore(subscribe, () => current), dark: useSyncExternalStore(subscribe, isDark) })
