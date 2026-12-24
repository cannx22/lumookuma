import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Building2, Eye, Pencil, Plus, RadioTower, Trash2, Warehouse } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { BackLink, ConfirmDialog, DataList, FormBar, More, PageHeader, ReadRate, SearchBox, Section, States, Status } from '@/components/app/common'
import { Menu } from '@/components/app/dialogs'
import { SelectField, SubmitButton, TextField } from '@/components/app/form'
import { Button } from '@/components/ui/button'
import { DropdownMenuItem } from '@/components/ui/dropdown-menu'
import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { api, type Block, type Building, type Paged, type Property, type Site } from '@/lib/api'
import { inputNumber, sendNumber, useCan, useCities, useDebounced, usePlace, useSubmit } from '@/lib/hooks'
import { ExcelMenu } from './sheets'
import { OwnerTerms } from './terms'

const period = (days: number | null) => (days === null ? 'Kapalı' : days === 1 ? 'Her gün' : `${days} günde bir`)

function ModemCell({ block: b }: { block: Block }) {
  if (b.modemCount === 0) return <Status tone="idle">Modem yok</Status>
  return (
    <span className="grid gap-1 max-md:justify-items-end">
      <span className="tabular-nums">{b.modemImei}{b.modemCount > 1 && ` ve ${b.modemCount - 1} modem`}</span>
      {b.modemsOnline > 0 ? <Status tone="ok">Aktif</Status> : b.modemWaiting ? <Status tone="idle">Bağlanması bekleniyor</Status> : <Status tone="bad">Pasif</Status>}
    </span>
  )
}

export function DeleteBuildingDialog({ building: b, onClose, onDone }: { building: { id: string; name: string; flatCount: number; meterCount: number }; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useSubmit(['properties', 'site', 'package', 'modems', 'modem-summary'])
  return <ConfirmDialog open onClose={onClose} busy={busy} title="Bina silinsin mi?" confirm="Binayı sil"
    description={<><strong>{b.name}</strong>, {b.flatCount} dairesi ve {b.meterCount} sayacıyla listeden ve okuma sisteminden çıkar. Geçmiş okumalar ve faturalar saklanır.</>}
    onConfirm={() => run(() => api('DELETE', `buildings/${b.id}`), onDone, 'Bina silindi.')} />
}

function DeleteSiteDialog({ site: s, onClose, onDone }: { site: { id: string; name: string; blocks: Block[] }; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useSubmit(['properties', 'package', 'modems', 'modem-summary'])
  return <ConfirmDialog open onClose={onClose} busy={busy} title="Site silinsin mi?" confirm="Siteyi sil"
    description={<><strong>{s.name}</strong> ve {s.blocks.length} bloğu, daireleri ve sayaçlarıyla birlikte listeden ve okuma sisteminden çıkar. Geçmiş okumalar ve faturalar saklanır.</>}
    onConfirm={() => run(() => api('DELETE', `sites/${s.id}`), onDone, 'Site silindi.')} />
}

type Row = { id: string; site?: Property; block?: Block; inSite?: boolean }

/** Bina, blok ve sitelerin ortak tablosu. Sitede toplam görünür, blokları hemen altında listelenir. */
function PropertyTable({ rows, error, empty, total, page, onPage }: { rows: Row[] | undefined; error?: Error | null; empty: ReactNode; total?: number; page?: number; onPage?: (p: number) => void }) {
  const can = useCan()
  const navigate = useNavigate()
  const place = usePlace()
  const [deleting, setDeleting] = useState<Row | null>(null)
  const read = useSubmit(['reading'])
  const start = (path: string) => read.run(() => api('POST', `${path}/reading`, {}), undefined, 'Okuma başladı.')
  const data = (r: Row) => (r.site ?? r.block)!
  return (
    <>
      <DataList dense rows={rows} error={error} empty={empty} total={total} page={page} onPage={onPage}
        columns={[
          {
            header: 'Bina', className: 'whitespace-normal', cell: ({ site, block, inSite }) => (
              <Link to={site ? `/siteler/${site.id}` : `/binalar/${block!.id}`} className={`group flex items-center gap-3 ${inSite ? 'md:pl-7' : ''}`}>
                {site ? <Warehouse className="size-4.5 shrink-0 text-primary" /> : <Building2 className="size-4.5 shrink-0 text-muted-foreground" />}
                <span className="min-w-0"><span className="font-semibold underline-offset-4 group-hover:underline">{(site ?? block)!.name}</span>{site && <span className="block text-sm text-muted-foreground">Site, {site.blocks.length} blok</span>}{block && block.problemCount > 0 && <span className="block text-sm text-bad">{block.problemCount} sayaç okunamadı</span>}</span>
              </Link>
            ),
          },
          { header: 'Daire', numeric: true, cell: (r) => data(r).flatCount },
          { header: 'İl / ilçe', className: 'whitespace-normal', cell: (r) => place(data(r)) },
          { header: 'Okunma oranı', cell: (r) => <ReadRate read={data(r).readCount} total={data(r).meterCount} /> },
          { header: 'Fatura günü', numeric: true, cell: (r) => r.block?.invoiceDay ?? '' },
          { header: 'Okuma periyodu', cell: (r) => (r.block ? period(r.block.readingEveryDays) : '') },
          ...(can('modems.view') ? [{ header: 'Modem', cell: (r: Row) => (r.block ? <ModemCell block={r.block} /> : r.site!.modemCount > 0 ? <span className="text-muted-foreground">{r.site!.modemsOnline} / {r.site!.modemCount} aktif</span> : '') }] : []),
        ]}
        actions={(r) => {
          const x = data(r)
          const path = r.site ? `sites/${x.id}` : `buildings/${x.id}`
          return (
            <Menu label={`${x.name} için işlemler`}>
              <DropdownMenuItem onSelect={() => navigate(r.site ? `/siteler/${x.id}` : `/binalar/${x.id}`)}><Eye />Aç</DropdownMenuItem>
              {can('readings.start') && x.modemCount > 0 && <DropdownMenuItem onSelect={() => start(path)}><RadioTower />{r.site ? 'Tüm blokları oku' : 'Sayaçları oku'}</DropdownMenuItem>}
              {r.site && can('buildings.create') && <DropdownMenuItem onSelect={() => navigate(`/binalar/yeni?site=${x.id}`)}><Plus />Blok ekle</DropdownMenuItem>}
              {can('buildings.update') && <DropdownMenuItem onSelect={() => navigate(r.site ? `/siteler/${x.id}/duzenle` : `/binalar/${x.id}/duzenle`)}><Pencil />Düzenle</DropdownMenuItem>}
              {can('buildings.delete') && <DropdownMenuItem variant="destructive" onSelect={() => setDeleting(r)}><Trash2 />Sil</DropdownMenuItem>}
            </Menu>
          )
        }} />
      {deleting?.site && <DeleteSiteDialog site={deleting.site} onClose={() => setDeleting(null)} onDone={() => setDeleting(null)} />}
      {deleting?.block && <DeleteBuildingDialog building={deleting.block} onClose={() => setDeleting(null)} onDone={() => setDeleting(null)} />}
    </>
  )
}

export function PropertiesPage() {
  const can = useCan()
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const term = useDebounced(search)
  const { data, error } = useQuery({
    queryKey: ['properties', term, page],
    queryFn: () => api<Paged<Property>>('GET', `properties?page=${page}&search=${encodeURIComponent(term)}`),
    placeholderData: keepPreviousData,
    refetchInterval: 30_000,
  })
  const rows = data?.items.flatMap((p): Row[] => (p.isSite ? [{ id: p.id, site: p }, ...p.blocks.map((block) => ({ id: block.id, block, inSite: true }))] : p.building ? [{ id: p.id, block: p.building }] : []))
  return (
    <>
      <PageHeader title="Binalar">
        {can('buildings.create') && <>
          <Button asChild variant="outline"><Link to="/siteler/yeni"><Warehouse />Site ekle</Link></Button>
          <Button asChild><Link to="/binalar/yeni"><Plus />Bina ekle</Link></Button>
        </>}
      </PageHeader>
      <SearchBox value={search} onChange={(v) => { setSearch(v); setPage(1) }} placeholder="Bina, site veya blok ara" />
      <PropertyTable rows={rows} error={error} total={data?.total} page={page} onPage={setPage}
        empty={term ? 'Aramanıza uyan bina yok.' : 'Henüz bina yok. Tek bina için "Bina ekle", birden çok bloklu yerleşim için "Site ekle" ile başlayın.'} />
    </>
  )
}

export function SitePage() {
  const { id } = useParams()
  const [query, setQuery] = useSearchParams()
  const can = useCan()
  const navigate = useNavigate()
  const [deleting, setDeleting] = useState(false)
  const read = useSubmit(['reading'])
  const { data: s, error } = useQuery({ queryKey: ['site', id], queryFn: () => api<Site>('GET', `sites/${id}`) })
  return (
    <>
      <BackLink to="/binalar">Binalar</BackLink>
      <States error={error} loading={!s}>
        {s && <>
          <PageHeader title={s.name} description={s.address ?? undefined}>
            {can('buildings.update') && <Button asChild variant="outline"><Link to={`/siteler/${id}/duzenle`}><Pencil />Düzenle</Link></Button>}
            {s.blocks.length > 0 && <ExcelMenu path={`sites/${s.id}`} />}
            {can('readings.start') && s.blocks.length > 0 && <SubmitButton type="button" variant="outline" busy={read.busy} onClick={() => read.run(() => api('POST', `sites/${id}/reading`), undefined, 'Tüm blokların okuması başladı.')}><RadioTower />Tüm blokları oku</SubmitButton>}
            {can('buildings.create') && <Button asChild><Link to={`/binalar/yeni?site=${id}`}><Plus />Blok ekle</Link></Button>}
            {can('buildings.delete') && <Menu label="Site işlemleri"><DropdownMenuItem variant="destructive" onSelect={() => setDeleting(true)}><Trash2 />Siteyi sil</DropdownMenuItem></Menu>}
          </PageHeader>
          <Tabs value={query.get('sekme') ?? 'bloklar'} onValueChange={(sekme) => setQuery(sekme === 'bloklar' ? {} : { sekme }, { replace: true })} className="gap-5">
            <TabsList><TabsTrigger value="bloklar">Bloklar</TabsTrigger>{can('terms.view') && <TabsTrigger value="donemler">Dönemler</TabsTrigger>}</TabsList>
            <TabsContent value="bloklar">
              <States empty={s.blocks.length === 0 && 'Bu sitede henüz blok yok. "Blok ekle" ile ilk bloğu oluşturun.'}>
                <PropertyTable rows={s.blocks.map((block) => ({ id: block.id, block }))} empty="" />
              </States>
            </TabsContent>
            <TabsContent value="donemler" className="grid gap-5"><OwnerTerms siteId={s.id} /></TabsContent>
          </Tabs>
          {deleting && <DeleteSiteDialog site={s} onClose={() => setDeleting(false)} onDone={() => navigate('/binalar')} />}
        </>}
      </States>
    </>
  )
}

function PlaceFields({ f, patch, errors }: { f: { cityId: string; districtId: string; address: string }; patch: (p: { cityId?: string; districtId?: string; address?: string }) => void; errors: Record<string, string> }) {
  const { data: cities } = useCities()
  const districts = cities?.find((c) => String(c.id) === f.cityId)?.districts ?? []
  return <>
    <SelectField label="İl" value={f.cityId} onChange={(cityId) => patch({ cityId, districtId: '' })} error={errors.cityId} options={(cities ?? []).map((c) => ({ value: String(c.id), label: c.name }))} />
    <SelectField label="İlçe" optional value={f.districtId} onChange={(districtId) => patch({ districtId })} error={errors.districtId} emptyLabel="Seçilmedi" disabled={!f.cityId} options={districts.map((d) => ({ value: String(d.id), label: d.name }))} />
    <TextField label="Açık adres" optional className="sm:col-span-2" value={f.address} onChange={(address) => patch({ address })} error={errors.address} />
  </>
}

const place = (x: { cityId: number; districtId: number | null; address: string | null } | null | undefined) => ({ cityId: x ? String(x.cityId) : '', districtId: x?.districtId ? String(x.districtId) : '', address: x?.address ?? '' })
const sendPlace = (f: { cityId: string; districtId: string; address: string }) => ({ cityId: Number(f.cityId) || 0, districtId: f.districtId ? Number(f.districtId) : null, address: f.address })

export function SiteFormPage() {
  const { id } = useParams()
  const { data, error } = useQuery({ queryKey: ['site', id], queryFn: () => api<Site>('GET', `sites/${id}`), enabled: !!id, refetchOnWindowFocus: false })
  return <States error={error} loading={!!id && !data}><SiteForm site={data ?? null} /></States>
}

function SiteForm({ site }: { site: Site | null }) {
  const navigate = useNavigate()
  const { busy, errors, run } = useSubmit(['properties', 'site'])
  const [f, set] = useState({ name: site?.name ?? '', ...place(site) })
  const patch = (p: Partial<typeof f>) => set({ ...f, ...p })
  return (
    <form noValidate className="grid gap-5" onSubmit={(e) => {
      e.preventDefault()
      const body = { name: f.name, ...sendPlace(f) }
      if (site) run(() => api('PUT', `sites/${site.id}`, body), () => navigate(`/siteler/${site.id}`), 'Site kaydedildi.')
      else run(() => api<{ id: string }>('POST', 'sites', body), (r) => navigate(`/siteler/${r.id}`), 'Site oluşturuldu. Şimdi bloklarını ekleyin.')
    }}>
      <BackLink to={site ? `/siteler/${site.id}` : '/binalar'}>{site ? site.name : 'Binalar'}</BackLink>
      <PageHeader title={site ? 'Siteyi düzenle' : 'Site ekle'} description={site ? undefined : 'Siteyi kaydettikten sonra bloklarını eklersiniz.'} />
      <Section title="Site">
        <TextField label="Site adı" className="sm:col-span-2" value={f.name} onChange={(name) => patch({ name })} error={errors.name} />
        <PlaceFields f={f} patch={patch} errors={errors} />
      </Section>
      <FormBar><SubmitButton busy={busy}>{site ? 'Kaydet' : 'Siteyi oluştur'}</SubmitButton></FormBar>
    </form>
  )
}

export function BuildingFormPage() {
  const { id } = useParams()
  const [query] = useSearchParams()
  const siteId = query.get('site')
  const building = useQuery({ queryKey: ['building', id], queryFn: () => api<Building>('GET', `buildings/${id}`), enabled: !!id, refetchOnWindowFocus: false })
  const site = useQuery({ queryKey: ['site', siteId], queryFn: () => api<Site>('GET', `sites/${siteId}`), enabled: !!siteId, refetchOnWindowFocus: false })
  // Yeni blok, sitedeki son bloğun ayarlarıyla başlar; aynı bilgiler tekrar yazılmaz.
  const last = site.data?.blocks.at(-1)?.id
  const sample = useQuery({ queryKey: ['building', last], queryFn: () => api<Building>('GET', `buildings/${last}`), enabled: !!last, refetchOnWindowFocus: false })
  const loading = (!!id && !building.data) || (!!siteId && !site.data) || (!!last && !sample.data)
  return <States error={building.error ?? site.error ?? sample.error} loading={loading}><BuildingForm building={building.data ?? null} site={site.data ?? null} sample={sample.data ?? null} /></States>
}

function BuildingForm({ building: b, site, sample }: { building: Building | null; site: Site | null; sample: Building | null }) {
  const navigate = useNavigate()
  const { busy, errors, run } = useSubmit(['properties', 'site', 'building', 'flats', 'package'])
  const from = b ?? sample
  const siteId = b?.siteId ?? site?.id ?? null
  const block = !!siteId
  const [f, set] = useState({
    name: b?.name ?? '', ...place(b ?? site), lowerCalorificValue: inputNumber(from?.lowerCalorificValue ?? 8250), waterTemperature: inputNumber(from?.waterTemperature ?? 50),
    gasUnitPrice: inputNumber(from?.gasUnitPrice ?? 0), waterUnitPrice: inputNumber(from?.waterUnitPrice ?? 0), serviceFee: inputNumber(from?.serviceFee ?? 0),
    manipulationRate: inputNumber(from?.manipulationRate ?? 0), sharedRate: inputNumber(from?.sharedRate ?? 30), invoiceDay: inputNumber(from?.invoiceDay ?? 1),
    readingEveryDays: inputNumber(from ? from.readingEveryDays : 1), resetViaNetworkLayer: from?.resetViaNetworkLayer ?? false, auto: !b, floors: '', flatsPerFloor: '', flatArea: '100',
  })
  const patch = (p: Partial<typeof f>) => set({ ...f, ...p })
  const number = (key: keyof typeof f, label: string, hint?: string) =>
    <TextField label={label} inputMode="decimal" value={f[key] as string} onChange={(v) => patch({ [key]: v })} error={errors[key]} hint={hint} />
  const whole = (v: string) => { const n = sendNumber(v); return n === null ? 0 : Number.isInteger(n) ? n : -1 }
  const back = b ? `/binalar/${b.id}` : site ? `/siteler/${site.id}` : '/binalar'
  return (
    <form noValidate className="grid gap-5" onSubmit={(e) => {
      e.preventDefault()
      const body = {
        siteId, name: f.name, ...sendPlace(f), lowerCalorificValue: whole(f.lowerCalorificValue), waterTemperature: whole(f.waterTemperature),
        gasUnitPrice: sendNumber(f.gasUnitPrice) ?? 0, waterUnitPrice: sendNumber(f.waterUnitPrice) ?? 0, serviceFee: sendNumber(f.serviceFee) ?? 0,
        manipulationRate: whole(f.manipulationRate), sharedRate: whole(f.sharedRate), invoiceDay: whole(f.invoiceDay), readingEveryDays: f.readingEveryDays ? whole(f.readingEveryDays) : null,
        resetViaNetworkLayer: f.resetViaNetworkLayer, ...(f.auto && !b ? { floors: whole(f.floors), flatsPerFloor: whole(f.flatsPerFloor), flatArea: sendNumber(f.flatArea) } : {}),
      }
      if (b) run(() => api('PUT', `buildings/${b.id}`, body), () => navigate(back), 'Bina kaydedildi.')
      else run(() => api<{ id: string }>('POST', 'buildings', body), (r) => navigate(`/binalar/${r.id}`), block ? 'Blok oluşturuldu.' : 'Bina oluşturuldu.')
    }}>
      <BackLink to={back}>{b?.name ?? site?.name ?? 'Binalar'}</BackLink>
      <PageHeader title={b ? (block ? 'Bloğu düzenle' : 'Binayı düzenle') : block ? 'Blok ekle' : 'Bina ekle'} description={site ? site.name : (b?.siteName ?? undefined)} />
      <Section title={block ? 'Blok' : 'Bina'}>
        <TextField label={block ? 'Blok adı' : 'Bina adı'} className="sm:col-span-2" value={f.name} onChange={(name) => patch({ name })} error={errors.name} placeholder={block ? 'A Blok' : undefined} />
        <PlaceFields f={f} patch={patch} errors={errors} />
      </Section>
      {!b && (
        <Section title="Daireler" description="Daireleri kat düzenine göre hemen oluşturabilir veya sonra tek tek ekleyebilirsiniz.">
          <Label className="justify-between rounded-lg border p-3 sm:col-span-2">Daireleri otomatik oluştur<Switch checked={f.auto} onCheckedChange={(auto) => patch({ auto })} /></Label>
          {f.auto && <>
            {number('floors', 'Kat sayısı')}
            {number('flatsPerFloor', 'Kattaki daire sayısı')}
            {number('flatArea', 'Daire alanı (m²)', 'Farklı olanları sonra düzeltebilirsiniz.')}
          </>}
        </Section>
      )}
      <Section title="Fatura ayarları" description="Dönem oluştururken hazır gelir, orada değiştirebilirsiniz.">
        {number('gasUnitPrice', 'Gaz birim fiyatı (TL/m³)')}
        {number('waterUnitPrice', 'Su birim fiyatı (TL/m³)')}
        {number('serviceFee', 'Hizmet bedeli (TL/daire)')}
        {number('invoiceDay', 'Fatura günü', 'Ayın kaçıncı günü.')}
      </Section>
      <Section title="Okuma">
        {number('readingEveryDays', 'Kaç günde bir okunsun', 'Boş bırakılırsa otomatik okunmaz.')}
      </Section>
      <More title="Gelişmiş ayarlar" open={['sharedRate', 'manipulationRate', 'lowerCalorificValue', 'waterTemperature'].some((k) => errors[k])}>
        <p className="max-w-prose text-muted-foreground">Hazır gelen değerler çoğu bina için uygundur.</p>
        <div className="grid gap-4 sm:grid-cols-2">
          {number('sharedRate', 'Ortak alan oranı (%)', 'Isınma giderinin alana göre bölünen kısmı.')}
          {number('manipulationRate', 'En az ısınma payı (%)', 'Az tüketen daire, bina ortalamasının en az bu kadarını öder.')}
          {number('lowerCalorificValue', 'Gazın alt ısıl değeri (kcal/m³)')}
          {number('waterTemperature', 'Sıcak su sıcaklığı (°C)')}
        <Label className="justify-between gap-4 rounded-lg border p-3 sm:col-span-2">
          <span className="grid gap-1">Ağ katmanından sıfırla<span className="text-sm font-normal text-muted-foreground">Yalnızca sayaçlar normal ayarla hiç yanıt vermiyorsa açın.</span></span>
          <Switch checked={f.resetViaNetworkLayer} onCheckedChange={(resetViaNetworkLayer) => patch({ resetViaNetworkLayer })} />
        </Label>
        </div>
      </More>
      <FormBar><SubmitButton busy={busy}>{b ? 'Kaydet' : block ? 'Bloğu oluştur' : 'Binayı oluştur'}</SubmitButton></FormBar>
    </form>
  )
}
