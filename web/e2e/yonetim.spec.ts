import { expect, test, type Page } from '@playwright/test'

const adminEmail = 'admin@e2e.test'
const password = 'Kalici-Sifre1'
const shots = '../.local/ekran'

async function login(page: Page, email: string, pass: string) {
  await page.goto('/')
  await page.getByLabel('E-posta').fill(email)
  await page.getByLabel('Şifre', { exact: true }).fill(pass)
  await page.getByRole('button', { name: 'Giriş yap' }).click()
}

async function menu(page: Page, name: string, mobile: boolean) {
  if (mobile) await page.getByRole('button', { name: 'Menü' }).click()
  await page.getByRole('link', { name, exact: true }).click()
}

async function choose(page: Page, label: string, option: string) {
  await page.getByLabel(label, { exact: true }).click()
  await page.getByRole('option', { name: option, exact: true }).click()
}

test('bayi, rol ve kullanıcı baştan sona yönetilir', async ({ page, browser, isMobile }, info) => {
  const errors: string[] = []
  page.on('pageerror', (e) => errors.push(e.message))
  page.on('console', (m) => { if (m.type() === 'error' && !m.text().includes('status of 4')) errors.push(m.text()) })
  const shot = (name: string) => page.screenshot({ path: `${shots}/${info.project.name}-${name}.png`, fullPage: true, animations: 'disabled' })
  const tag = `${info.project.name}${Date.now()}`

  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Giriş yap' })).toBeVisible()
  await shot('01-giris')
  await login(page, adminEmail, 'Yanlis-Sifre1')
  await expect(page.getByText('E-posta veya şifre hatalı.')).toBeVisible()
  await login(page, adminEmail, password)
  await expect(page.getByRole('heading', { name: /Merhaba/ })).toBeVisible()
  await shot('02-ana-sayfa')

  // Bayi ekleme: önce hatalı, sonra doğru
  await menu(page, 'Bayiler', isMobile)
  await page.getByRole('link', { name: 'Bayi ekle' }).click()
  await page.getByRole('button', { name: 'Bayiyi oluştur' }).click()
  await expect(page.getByText('Bu alan zorunludur.').first()).toBeVisible()
  const email = `${tag}@bayi.test`
  await page.getByLabel('Bayi adı').fill(`Örnek Bayi ${tag}`)
  await page.getByLabel('Ad soyad').fill('Işık Şen')
  await page.getByLabel('Telefon').fill('0532 000 00 00')
  await page.getByLabel('E-posta', { exact: true }).fill(email)
  await choose(page, 'İl', 'İstanbul')
  await page.getByLabel(/^İlçe/).click()
  await page.getByRole('option', { name: 'Kadıköy' }).click()
  await page.getByLabel('Açık adres').fill('Deneme Mah. No 1')
  await expect(page.getByText('Bu alan zorunludur.')).toHaveCount(0)
  await shot('03-bayi-ekle')
  await page.getByRole('button', { name: 'Bayiyi oluştur' }).click()
  const temp = await page.locator('dd.font-mono').innerText()
  await page.getByRole('button', { name: 'Tamam' }).click()
  await page.getByRole('searchbox').fill(tag)
  await expect(page.getByText(`Örnek Bayi ${tag}`).filter({ visible: true })).toBeVisible()
  await shot('04-bayiler')

  // Bayi hesabına geçiş ve dönüş
  await page.getByRole('button', { name: `Örnek Bayi ${tag} için işlemler` }).filter({ visible: true }).click()
  await page.getByRole('menuitem', { name: 'Bayi hesabına geç' }).click()
  await expect(page.getByText('hesabını görüntülüyorsunuz.')).toBeVisible()
  await shot('05-gecis')
  await page.getByRole('button', { name: 'Yönetici hesabına dön' }).click()
  await expect(page.getByRole('heading', { name: /Merhaba/ })).toBeVisible()

  // Bayinin ilk girişi
  const ctx = await browser.newContext({ ...info.project.use })
  const bayi = await ctx.newPage()
  bayi.on('pageerror', (e) => errors.push(e.message))
  await login(bayi, email, temp)
  await bayi.getByLabel('Geçici şifre').fill(temp)
  await bayi.getByLabel('Yeni şifre', { exact: true }).fill(password)
  await bayi.getByLabel('Yeni şifre (tekrar)').fill(password)
  await bayi.getByRole('button', { name: 'Kaydet' }).click()
  await expect(bayi.getByRole('heading', { name: 'Merhaba, Işık Şen' })).toBeVisible()

  await menu(bayi, 'Roller', isMobile)
  await bayi.getByRole('button', { name: 'Rol ekle' }).click()
  await bayi.getByLabel('Rol adı').fill('Personel')
  await bayi.getByLabel('Kullanıcıları görme').click()
  await bayi.screenshot({ path: `${shots}/${info.project.name}-06-rol.png`, animations: 'disabled' })
  await bayi.getByRole('button', { name: 'Kaydet' }).click()
  await expect(bayi.getByText('Personel', { exact: true }).filter({ visible: true })).toBeVisible()

  await menu(bayi, 'Kullanıcılar', isMobile)
  await bayi.getByRole('button', { name: 'Kullanıcı ekle' }).click()
  const dialog = bayi.getByRole('dialog')
  await dialog.getByLabel('Ad soyad').fill('Çağrı Öz')
  await dialog.getByLabel('E-posta').fill(`p-${email}`)
  await choose(bayi, 'Rol', 'Personel')
  await bayi.screenshot({ path: `${shots}/${info.project.name}-07-kullanici.png`, animations: 'disabled' })
  await bayi.getByRole('button', { name: 'Kaydet' }).click()
  await bayi.getByRole('button', { name: 'Tamam' }).click()
  await expect(bayi.getByText('Çağrı Öz').filter({ visible: true })).toBeVisible()

  // Düzenleme gerçekten kaydedilir (eski sistemde kaydedilmiyordu)
  await bayi.getByRole('button', { name: 'Çağrı Öz için işlemler' }).filter({ visible: true }).click()
  await bayi.getByRole('menuitem', { name: 'Düzenle' }).click()
  await bayi.getByLabel('Ad soyad').fill('Çağrı Özdemir')
  await bayi.getByRole('button', { name: 'Kaydet' }).click()
  await expect(bayi.getByText('Kullanıcı kaydedildi.')).toBeVisible()
  await bayi.reload()
  await expect(bayi.getByText('Çağrı Özdemir').filter({ visible: true })).toBeVisible()
  await bayi.screenshot({ path: `${shots}/${info.project.name}-08-kullanicilar.png`, animations: 'disabled' })
  await expect(bayi.getByRole('link', { name: 'Bayiler' })).toHaveCount(0)
  await bayi.goto('/bayiler')
  await expect(bayi.getByText('Bu sayfa için yetkiniz yok.')).toBeVisible()

  const overflow = await bayi.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
  expect(overflow).toBeLessThanOrEqual(0)
  expect(errors).toEqual([])
})
