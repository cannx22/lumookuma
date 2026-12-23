import { readFileSync } from 'node:fs'
import { expect, test, type Page } from '@playwright/test'
import { api, choose, menu, newReseller, overflow, shots, watchErrors } from './yardimci'

const building = { cityId: 34, lowerCalorificValue: 8250, waterTemperature: 55, waterUnitPrice: 45, gasUnitPrice: 12.5, serviceFee: 35, manipulationRate: 40, sharedRate: 30, invoiceDay: 1, floors: 1, flatsPerFloor: 2, flatArea: 90 }
async function block(page: Page, name: string, siteId?: string) {
  const id = (await api(page, 'POST', 'buildings', { ...building, name, siteId })).id as string
  const flats = await api(page, 'GET', `buildings/${id}/flats`)
  for (const [i, f] of flats.entries()) {
    await api(page, 'PUT', `flats/${f.id}`, { ...f, occupantName: ['Şükrü Çağlayan', 'Işıl Öztürk'][i] })
    await api(page, 'POST', `flats/${f.id}/meters`, { number: `3100${i}`, type: 'calorimeter', method: 'modem', firstIndex: 100, lastIndex: 500 + i * 300 })
    await api(page, 'POST', `flats/${f.id}/meters`, { number: `3200${i}`, type: 'hotWater', method: 'modem', firstIndex: 10, lastIndex: 14 + i })
  }
  return id
}

test('tek binada gider, dönem, fatura, onay ve geri alma', async ({ page, isMobile }, info) => {
  test.setTimeout(90_000)
  const errors = watchErrors(page)
  const shot = (name: string) => page.screenshot({ path: `${shots}/${info.project.name}-${name}.png`, fullPage: true, animations: 'disabled' })
  await newReseller(page, `d${info.project.name}${Date.now()}`)
  const id = await block(page, 'Çınar Apartmanı')
  await page.goto(`/binalar/${id}?sekme=giderler`)
  await page.getByRole('button', { name: 'Gider ekle' }).click()
  await page.getByLabel('Açıklama').fill('Asansör bakımı')
  await page.getByLabel('Tutar (TL)').fill('1.250,50')
  await page.getByRole('button', { name: 'Kaydet' }).click()
  await expect(page.getByText('₺1.250,50').filter({ visible: true })).toBeVisible()
  await shot('30-giderler')

  await page.getByRole('tab', { name: 'Dönemler' }).click()
  await page.getByRole('link', { name: 'Dönem oluştur' }).click()
  await page.getByLabel('Dönem adı').fill('Aralık 2026')
  await choose(page, 'Dönem türü', 'Kış (ısınma ve su)')
  await choose(page, 'Gaz birim fiyatı', 'Fatura tutarından hesaplansın')
  await expect(page.getByLabel('Gaz birim fiyatı (TL/m³)')).toHaveCount(0)
  await choose(page, 'Gaz birim fiyatı', 'Faturadaki fiyatı gireceğim')
  await expect(page.getByLabel('Gaz birim fiyatı (TL/m³)')).toHaveValue('12,5')
  await page.getByRole('button', { name: 'Dönemi oluştur' }).click()
  await expect(page.getByText('Gaz faturası tutarını girin.')).toBeVisible()
  await page.getByLabel('Gaz faturası tutarı (TL)').fill('9.000')
  await shot('31-donem-formu')
  expect(await overflow(page)).toBeLessThanOrEqual(0)
  await page.getByRole('button', { name: 'Dönemi oluştur' }).click()

  await expect(page.getByRole('heading', { name: 'Aralık 2026' })).toBeVisible()
  await expect(page.getByText('₺9.000,00')).toBeVisible()
  await expect(page.getByText('Onay bekliyor')).toBeVisible()
  const invoice = page.getByRole('listitem', { name: 'Daire 1 faturası' })
  await invoice.getByText('Şükrü Çağlayan').click()
  await expect(invoice.getByText('Asansör bakımı')).toBeVisible()
  await expect(invoice.getByText('Ortak alan payı')).toBeVisible()
  await shot('32-donem')
  expect(await overflow(page)).toBeLessThanOrEqual(0)
  for (const [item, ext, head] of [['Faturalar (A5)', '.pdf', '%PDF'], ['Fişler (80 mm)', '.pdf', '%PDF'], ['Döküm (Excel)', '.xlsx', 'PK']]) {
    await page.getByRole('button', { name: 'İndir', exact: true }).click()
    const [file] = await Promise.all([page.waitForEvent('download'), page.getByRole('menuitem', { name: item }).click()])
    expect(file.suggestedFilename()).toContain('Çınar-Apartmanı')
    expect(file.suggestedFilename().endsWith(ext)).toBe(true)
    expect(readFileSync(await file.path()).subarray(0, head.length).toString()).toBe(head)
  }

  await page.getByRole('button', { name: 'Onayla' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Onayla' }).click()
  await expect(page.getByText('Onaylı', { exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Onayı geri al' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Onayı geri al' }).click()
  await expect(page.getByText('Onay bekliyor')).toBeVisible()
  await menu(page, 'Dönemler', isMobile)
  await expect(page.getByRole('link', { name: 'Aralık 2026' }).filter({ visible: true })).toBeVisible()
  await shot('33-donemler')
  expect(await overflow(page)).toBeLessThanOrEqual(0)
  expect(errors).toEqual([])
})

test('sitede tüm bloklar tek ekrandan, Excel aktarımı ve eksik okuma uyarısı', async ({ page }, info) => {
  test.setTimeout(90_000)
  const errors = watchErrors(page)
  const shot = (name: string) => page.screenshot({ path: `${shots}/${info.project.name}-${name}.png`, fullPage: true, animations: 'disabled' })
  await newReseller(page, `s${info.project.name}${Date.now()}`)
  const site = (await api(page, 'POST', 'sites', { name: 'Işık Sitesi', cityId: 34 })).id
  await block(page, 'A Blok', site)
  const b = await block(page, 'B Blok', site)

  // Şablon indirilir, olduğu gibi geri yüklenir: sayaç numarası olmayan satırlar yalnızca daire ekler.
  await page.goto(`/binalar/${b}`)
  await page.getByRole('button', { name: 'Excel' }).click()
  await page.getByRole('menuitem', { name: 'Boş şablon hazırla' }).click()
  await page.getByLabel('Kat sayısı').fill('3')
  await page.getByLabel('Kattaki daire sayısı').fill('1')
  const [file] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: 'Şablonu indir' }).click()])
  const sheet = readFileSync(await file.path())
  await page.getByRole('button', { name: 'Excel' }).click()
  await page.getByRole('menuitem', { name: "Excel'den aktar" }).click()
  await page.getByLabel('Excel dosyası').setInputFiles({ name: 'bozuk.xlsx', mimeType: 'application/octet-stream', buffer: Buffer.from('bozuk') })
  await expect(page.getByText(/Dosya açılamadı/)).toBeVisible()
  await page.getByLabel('Excel dosyası').setInputFiles({ name: 'sablon.xlsx', mimeType: 'application/octet-stream', buffer: sheet })
  await expect(page.getByText(/1 yeni daire, 2 daire güncellemesi aktarılacak/)).toBeVisible()
  await shot('34-excel')
  await page.getByRole('button', { name: 'Aktar', exact: true }).click()
  await expect(page.getByRole('listitem', { name: 'Daire 3' })).toBeVisible()
  const flats = await api(page, 'GET', `buildings/${b}/flats`)
  const extra = (await api(page, 'POST', `flats/${flats[2].id}/meters`, { number: '777', type: 'calorimeter', method: 'modem' })).id

  await page.goto(`/siteler/${site}?sekme=donemler`)
  await page.getByRole('link', { name: 'Tüm bloklar için dönem oluştur' }).click()
  await page.getByLabel('Dönem adı').fill('Kış 1')
  await choose(page, 'Dönem türü', 'Kış (ısınma ve su)')
  await expect(page.getByText(/1 sayacın güncel okuması yok/)).toBeVisible()
  await page.getByLabel('A Blok gaz faturası (TL)').fill('9000')
  await page.getByLabel('B Blok gaz faturası (TL)').fill('8000')
  await page.getByRole('button', { name: '2 blok için dönem oluştur' }).click()
  await expect(page.getByRole('alert').getByText(/777/)).toBeVisible()
  await shot('35-site-donemi')
  const name = await page.getByLabel('Dönem adı').boundingBox()
  expect(name!.width).toBeGreaterThan(200)
  await api(page, 'PUT', `meters/${extra}/index`, { firstIndex: 0, index: 250 })
  await page.getByRole('button', { name: '2 blok için dönem oluştur' }).click()
  const card = page.getByRole('listitem', { name: 'Kış 1' })
  await expect(card.getByRole('link', { name: /B Blok/ })).toBeVisible()
  await page.getByRole('button', { name: 'Kış 1 dönemi için işlemler' }).click()
  await page.getByRole('menuitem', { name: 'Tümünü onayla' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Onayla' }).click()
  await expect(card.getByText('Onaylı', { exact: true })).toBeVisible()
  await shot('36-site-donemleri')
  expect(await overflow(page)).toBeLessThanOrEqual(0)
  expect(errors).toEqual([])
})
