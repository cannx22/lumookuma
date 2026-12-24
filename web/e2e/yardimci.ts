import type { Page } from '@playwright/test'

export const adminEmail = 'admin@e2e.test'
export const password = 'Kalici-Sifre1'
export const shots = '../.local/ekran'

export async function login(page: Page, email: string, pass: string) {
  await page.goto('/')
  await page.getByLabel('E-posta').fill(email)
  await page.getByLabel('Şifre', { exact: true }).fill(pass)
  await page.getByRole('button', { name: 'Giriş yap' }).click()
}

export async function menu(page: Page, name: string, mobile: boolean) {
  if (mobile) await page.getByRole('button', { name: 'Menü' }).click()
  await page.locator('[data-slot=sidebar]').getByRole('link', { name, exact: true }).click()
}

export async function choose(page: Page, label: string, option: string) {
  await page.getByLabel(label, { exact: true }).click()
  await page.getByRole('option', { name: option, exact: true }).click()
}


export async function api(page: Page, method: string, path: string, data?: unknown) {
  const r = await page.request.fetch(`/api/v1/${path}`, { method, data, headers: { 'X-Lumo': '1' } })
  if (!r.ok()) throw new Error(`${method} ${path} -> ${r.status()} ${await r.text()}`)
  const text = await r.text()
  return text ? JSON.parse(text) : null
}

/** API ile bayi açar, geçici şifreyi değiştirir ve sayfayı o bayiyle girilmiş bırakır. */
export async function newReseller(page: Page, tag: string, pack: object = {}) {
  const email = `${tag}@bayi.test`
  await api(page, 'POST', 'auth/login', { email: adminEmail, password })
  const r = await api(page, 'POST', 'resellers', { name: `Bayi ${tag}`, type: 'main', accountType: 'limitedCompany', isActive: true, cityId: 34, districtId: 1421, address: 'Deneme Mah. 1', contactName: 'Işık Şen', contactEmail: email, contactPhone: '05320000000' })
  await api(page, 'PUT', `resellers/${r.id}/package`, pack)
  await api(page, 'POST', 'auth/logout')
  await api(page, 'POST', 'auth/login', { email, password: r.temporaryPassword })
  await api(page, 'POST', 'auth/change-password', { currentPassword: r.temporaryPassword, newPassword: password })
  return { id: r.id as string, email }
}

export function watchErrors(page: Page) {
  const errors: string[] = []
  page.on('pageerror', (e) => errors.push(e.message))
  page.on('console', (m) => { if (m.type() === 'error' && !m.text().includes('status of 4')) errors.push(m.text()) })
  return errors
}

export const overflow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
