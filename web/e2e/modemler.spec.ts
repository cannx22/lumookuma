import { spawn } from 'node:child_process'
import { expect, test } from '@playwright/test'
import { adminEmail, api, login, menu, newReseller, overflow, password, shots, watchErrors } from './yardimci'

/** Kontrol haneli deneme IMEI'si. */
function makeImei() {
  const body = `35${String(Date.now()).slice(-9)}${String(Math.floor(Math.random() * 1000)).padStart(3, '0')}`
  const sum = [...body].reduce((s, c, i) => { const d = Number(c) * (i % 2 ? 2 : 1); return s + (d > 9 ? d - 9 : d) }, 0)
  return body + ((10 - (sum % 10)) % 10)
}

test('modem IMEI ile eklenir, bağlanınca aktif olur ve sayaçları okur', async ({ page, isMobile, browser }, info) => {
  test.setTimeout(90_000)
  const errors = watchErrors(page)
  const shot = (name: string) => page.screenshot({ path: `${shots}/${info.project.name}-${name}.png`, fullPage: true, animations: 'disabled' })
  await newReseller(page, `m${info.project.name}${Date.now()}`)
  const make = async (name: string) => (await api(page, 'POST', 'buildings', { name, cityId: 34, lowerCalorificValue: 8250, waterTemperature: 50, invoiceDay: 1, floors: 1, flatsPerFloor: 3, flatArea: 90 })).id as string
  const a = await make('Lale Apartmanı')
  const b = await make('Gül Apartmanı')
  const flats = await api(page, 'GET', `buildings/${a}/flats`)
  for (const [i, number] of ['21000001', '21000002', '21000003'].entries()) await api(page, 'POST', `flats/${flats[i].id}/meters`, { number, type: 'calorimeter', method: 'modem' })

  const imei = makeImei()
  await page.goto(`/binalar/${a}`)
  await page.getByRole('button', { name: 'Modem seç' }).click()
  await page.getByLabel('IMEI').fill('123456789012345')
  await page.getByRole('button', { name: 'Binaya bağla' }).click()
  await expect(page.getByText(/Geçerli bir IMEI girin/)).toBeVisible()
  await page.getByLabel('IMEI').fill(imei)
  await page.getByRole('button', { name: 'Binaya bağla' }).click()
  await expect(page.getByText('Bağlanması bekleniyor').filter({ visible: true }).first()).toBeVisible()
  await expect(page.getByText('Okunuyor: 0 / 3')).toBeVisible()
  await shot('20-modem-bekliyor')

  // Binadan ayrılan modem boşta kalır ve listeden seçilerek geri bağlanır.
  await page.getByRole('button', { name: `${imei} için işlemler` }).filter({ visible: true }).click()
  await page.getByRole('menuitem', { name: 'Binadan ayır' }).click()
  await expect(page.getByText('Modem bağlı değil')).toBeVisible()
  await page.getByRole('button', { name: 'Modem seç' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByRole('button', { name: 'Binaya bağla' })).toBeDisabled()
  await dialog.getByText(imei).click()
  await expect(dialog.getByRole('radio')).toBeChecked()
  await page.screenshot({ path: `${shots}/${info.project.name}-20b-modem-sec.png`, animations: 'disabled' })
  await dialog.getByRole('button', { name: 'Binaya bağla' }).click()
  await expect(page.getByRole('region', { name: 'Binanın modemi' }).getByText(imei)).toBeVisible()
  await expect(page.getByText('Okunuyor: 0 / 3')).toBeVisible()

  // Takip açıkken ekran okunan sayaca kayar; sonucu gelen daire yeşil veya kırmızı yanar.
  const size = page.viewportSize()!
  await page.setViewportSize({ width: size.width, height: 460 })
  await page.evaluate(() => window.scrollTo(0, 0))
  await page.getByRole('button', { name: /^Takip et/ }).click()
  await expect(page.getByRole('button', { name: /^Takip ediliyor/ })).toHaveAttribute('aria-pressed', 'true')
  const glow = (flat: string) => page.getByRole('listitem', { name: flat }).evaluate((el) => el.getAnimations().map((a) => a.id))

  // Üçüncü sayaç yanıt vermez.
  const modem = spawn('dotnet', [process.env.SIMULATOR!, '127.0.0.1', process.env.MODEM_PORT!, imei, '21000001:kalorimetre:1520.5', '21000002:kalorimetre:88'], { stdio: 'ignore' })
  try {
    await expect.poll(() => glow('Daire 1'), { timeout: 20_000, intervals: [100] }).toContain('okundu')
    await expect(page.getByText('Okunuyor', { exact: true })).toBeVisible()
    await page.screenshot({ path: `${shots}/${info.project.name}-20c-yesil.png` })
    await expect.poll(() => page.evaluate(() => window.scrollY)).toBeGreaterThan(0)
    await expect.poll(() => glow('Daire 3'), { timeout: 30_000, intervals: [100] }).toContain('okunamadi')
    await page.screenshot({ path: `${shots}/${info.project.name}-20d-kirmizi.png` })
    await expect(page.getByRole('button', { name: /^Takip/ })).toHaveCount(0)
    await expect.poll(() => glow('Daire 3')).toEqual([])
    await expect(page.getByRole('listitem', { name: 'Daire 1' }).getByText('Az önce')).toBeVisible()
    await page.setViewportSize(size)
    await expect(page.getByText('Aktif', { exact: true }).filter({ visible: true }).first()).toBeVisible({ timeout: 20_000 })
    // Binanın tek modemi olur: modem varken ekleme düğmesi görünmez.
    await expect(page.getByRole('button', { name: 'Modem seç' })).toHaveCount(0)
    await expect(page.getByRole('listitem', { name: 'Daire 1' }).getByText('1.520,5').first()).toBeVisible({ timeout: 20_000 })
    await shot('21-okunuyor')
    await expect(page.getByText('Son okuma: 2 / 3 sayaç okundu')).toBeVisible({ timeout: 40_000 })
    await expect(page.getByText('Sayaç yanıt vermedi.')).toBeVisible()
    await shot('22-okundu')
    await page.getByRole('button', { name: '21000001 sayacı için işlemler' }).click()
    await page.getByRole('menuitem', { name: 'Şimdi oku' }).click()
    await expect(page.getByText('Son okuma: 1 / 1 sayaç okundu')).toBeVisible({ timeout: 20_000 })

    // Yalnız seçilen sayaçlar okunur; binada olmayan tür kapalıdır.
    await page.getByRole('checkbox', { name: '21000001 sayacını seç' }).click()
    await page.getByRole('checkbox', { name: '21000002 sayacını seç' }).click()
    await expect(page.getByText('2 sayaç seçildi')).toBeVisible()
    await shot('22b-secili')
    await page.getByRole('button', { name: 'Sayaçları oku' }).click()
    await expect(page.getByRole('menuitem', { name: 'Yalnız sıcak su' })).toBeDisabled()
    await expect(page.getByRole('menuitem', { name: 'Yalnız kalorimetreler' })).toBeEnabled()
    await page.screenshot({ path: `${shots}/${info.project.name}-22c-oku-menusu.png`, animations: 'disabled' })
    await page.getByRole('menuitem', { name: 'Seçilenler' }).click()
    await expect(page.getByText('Son okuma: 2 / 2 sayaç okundu')).toBeVisible({ timeout: 20_000 })
    await expect(page.getByText('sayaç seçildi')).toHaveCount(0)
    expect(await overflow(page)).toBeLessThanOrEqual(0)
    await menu(page, 'Binalar', isMobile)
    await expect(page.getByText(imei).filter({ visible: true })).toBeVisible()
    await shot('22d-binalar')

    // Bir binaya bağlı modem başka binada seçilemez, düzenlemede de binası değişmez.
    await page.goto(`/binalar/${b}`)
    await page.getByRole('button', { name: 'Modem seç' }).click()
    await page.getByRole('tab', { name: 'Boştaki modemler' }).click()
    await expect(page.getByText(/Boşta modem yok/)).toBeVisible()
    await expect(page.getByRole('dialog').getByText(imei)).toHaveCount(0)
    await page.screenshot({ path: `${shots}/${info.project.name}-22e-bosta-yok.png`, animations: 'disabled' })
    await page.keyboard.press('Escape')
    await menu(page, 'Modemler', isMobile)
    const actions = page.getByRole('button', { name: `${imei} için işlemler` }).filter({ visible: true })
    await actions.click()
    await page.getByRole('menuitem', { name: 'Düzenle' }).click()
    await expect(page.getByText(/önce "⋯" menüsünden binadan ayırın/)).toBeVisible()
    await expect(page.getByRole('dialog').getByRole('combobox')).toHaveCount(0)
    await shot('23-modem-duzenle')
    await page.getByRole('button', { name: 'Vazgeç' }).click()

    // Ayrılınca boşa çıkar ve yeni binada seçilebilir.
    await actions.click()
    await page.getByRole('menuitem', { name: 'Binadan ayır' }).click()
    await expect(page.getByText('Boşta', { exact: true }).filter({ visible: true })).toBeVisible()
    await page.goto(`/binalar/${b}`)
    await page.getByRole('button', { name: 'Modem seç' }).click()
    await page.getByRole('dialog').getByText(imei).click()
    await page.getByRole('button', { name: 'Binaya bağla' }).click()
    await expect(page.getByRole('region', { name: 'Binanın modemi' }).getByText(imei)).toBeVisible()
    await menu(page, 'Modemler', isMobile)
    await expect(page.getByRole('link', { name: 'Gül Apartmanı' }).filter({ visible: true })).toBeVisible()
    await expect(page.getByText('Aktif', { exact: true }).filter({ visible: true })).toBeVisible()
    await shot('24-modemler')
    expect(await overflow(page)).toBeLessThanOrEqual(0)

    // Yönetici bütün modemleri görür ve silebilir; silinen modem kayıtsız sayılır.
    const ctx = await browser.newContext({ ...info.project.use })
    const admin = await ctx.newPage()
    await login(admin, adminEmail, password)
    await menu(admin, 'Modemler', isMobile)
    await admin.getByRole('searchbox').fill(imei)
    await expect(admin.getByText('Toplam modem')).toBeVisible()
    await expect(admin.getByRole('button', { name: `${imei} için işlemler` })).toHaveCount(1)
    await admin.screenshot({ path: `${shots}/${info.project.name}-25a-yonetici-modemler.png`, fullPage: true, animations: 'disabled' })
    expect(await overflow(admin)).toBeLessThanOrEqual(0)
    await admin.getByRole('button', { name: `${imei} için işlemler` }).click()
    await expect(admin.getByRole('menuitem', { name: 'Düzenle' })).toHaveCount(0)
    await admin.getByRole('menuitem', { name: 'Sil' }).click()
    await admin.getByRole('button', { name: 'Modemi sil' }).click()
    await expect(admin.getByText('Aramanıza uyan modem yok.')).toBeVisible()
    await expect(admin.getByText(imei).filter({ visible: true })).toBeVisible({ timeout: 30_000 })
    await page.reload()
    await expect(page.getByText(/Henüz modem yok/)).toBeVisible()
    await admin.screenshot({ path: `${shots}/${info.project.name}-25-kayitsiz.png`, fullPage: true, animations: 'disabled' })
  } finally {
    modem.kill()
  }
  expect(errors).toEqual([])
})
