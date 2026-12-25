import { expect, test, type Page } from '@playwright/test'
import { adminEmail, login, overflow, password, shots, watchErrors } from './yardimci'

const isDark = (page: Page) => page.evaluate(() => document.documentElement.classList.contains('dark'))
const pick = async (page: Page, name: string) => {
  await page.getByRole('button', { name: 'Görünüm' }).click()
  await page.getByRole('menuitemradio', { name }).click()
}

test('görünüm seçilir, saklanır ve cihazı izler', async ({ page, isMobile }, info) => {
  const errors = watchErrors(page)
  await page.emulateMedia({ colorScheme: 'light' })
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Giriş yap' })).toBeVisible()
  expect(await isDark(page)).toBe(false)

  // Seçim yapılmadıysa cihaz izlenir
  await page.emulateMedia({ colorScheme: 'dark' })
  await expect.poll(() => isDark(page)).toBe(true)
  await page.emulateMedia({ colorScheme: 'light' })
  await expect.poll(() => isDark(page)).toBe(false)

  await pick(page, 'Koyu')
  expect(await isDark(page)).toBe(true)
  await login(page, adminEmail, password)
  await expect(page.getByRole('heading', { name: /Merhaba/ })).toBeVisible()

  // Yenilemede uygulama yüklenmeden önce de koyudur; beyaz parlama olmaz
  await page.route('**/assets/*.js', (r) => r.abort())
  await page.reload({ waitUntil: 'commit' })
  await expect.poll(() => isDark(page)).toBe(true)
  await page.unroute('**/assets/*.js')
  errors.length = 0
  await page.reload()
  await expect(page.getByRole('heading', { name: /Merhaba/ })).toBeVisible()
  expect(await isDark(page)).toBe(true)

  if (isMobile) await page.getByRole('button', { name: 'Menü' }).click()
  await page.getByRole('button', { name: 'Görünüm' }).click()
  await expect(page.getByRole('menuitemradio', { name: 'Koyu' })).toBeChecked()
  await page.screenshot({ path: `${shots}/${info.project.name}-60-gorunum.png`, animations: 'disabled' })
  await page.getByRole('menuitemradio', { name: 'Cihazla aynı' }).click()
  await expect.poll(() => isDark(page)).toBe(false)
  expect(await overflow(page)).toBe(0)
  expect(errors).toEqual([])
})

test('yazı renkleri iki görünümde de okunur', async ({ page }) => {
  for (const colorScheme of ['light', 'dark'] as const) {
    await page.emulateMedia({ colorScheme })
    await page.goto('/')
    await expect.poll(() => isDark(page)).toBe(colorScheme === 'dark')
    const weak = await page.evaluate(() => {
      const css = getComputedStyle(document.documentElement)
      const cx = document.createElement('canvas').getContext('2d', { willReadFrequently: true })!
      const lum = (name: string) => {
        cx.fillStyle = name.startsWith('--') ? css.getPropertyValue(name) : name
        cx.fillRect(0, 0, 1, 1)
        const [r, g, b] = [...cx.getImageData(0, 0, 1, 1).data].map((v) => { const c = v / 255; return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4 })
        return 0.2126 * r + 0.7152 * g + 0.0722 * b
      }
      const pairs = [
        ...['--background', '--card', '--popover', '--muted', '--stripe', '--sidebar'].flatMap((b) => [['--foreground', b], ['--muted-foreground', b]]),
        ...['--background', '--card', '--popover'].flatMap((b) => [['--primary', b], ['--destructive', b], ['--ok', b], ['--warn', b], ['--bad', b]]),
        ['--primary-foreground', '--primary'], ['--secondary-foreground', '--secondary'], ['--accent-foreground', '--accent'], ['--sidebar-foreground', '--sidebar'],
        ['--foreground', '--flash-ok'], ['--foreground', '--flash-bad'], ['--ok', '--ok-soft'], ['--warn', '--warn-soft'], ['--bad', '--bad-soft'], ['--foreground', '--warn-soft'], ['--muted-foreground', '--warn-soft'], ['white', '--ink'], ['white', '--ink-red'],
      ]
      return pairs.map(([a, b]) => { const [x, y] = [lum(a), lum(b)].sort((p, q) => q - p); return { a, b, ratio: +((x + 0.05) / (y + 0.05)).toFixed(2) } }).filter((p) => p.ratio < 4.5)
    })
    expect(weak, colorScheme).toEqual([])
  }
})
