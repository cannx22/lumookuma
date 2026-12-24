import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { FileSpreadsheet, LogIn } from 'lucide-react'
import { useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { DataList, Fact, Facts, MeterMark, PageHeader, SearchBox, Status, type Tone } from '@/components/app/common'
import { SelectField, SubmitButton, TextField } from '@/components/app/form'
import { Button } from '@/components/ui/button'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { api, auditActions, download, eventKinds, meterTypes, options, problemKinds, type Audit, type BuildingReport, type DeviceEvent, type Me, type Paged, type ProblemMeter, type ResellerListItem, type ResellerReport } from '@/lib/api'
import { formatDate, formatMoney, formatNumber, useCan, useCities, useDebounced, useMe, useSubmit, useSwitch, fold } from '@/lib/hooks'

const place = (x: { siteName: string | null; buildingName: string }) => (x.siteName ? `${x.siteName}, ${x.buildingName}` : x.buildingName)
const tones: Record<string, Tone> = { defective: 'bad', warning: 'warn', unread: 'idle' }

function usePagedSearch() {
  const [search, set] = useState('')
  const [page, setPage] = useState(1)
  return { search, page, setPage, term: useDebounced(search), setSearch: (v: string) => { set(v); setPage(1) } }
}

export function ProblemsPage() {
  const s = usePagedSearch()
  const [query, setQuery] = useSearchParams()
  const kind = query.get('durum') ?? ''
  const { data, error } = useQuery({ queryKey: ['problems', s.term, kind, s.page], queryFn: () => api<Paged<ProblemMeter>>('GET', `meters/problems?search=${encodeURIComponent(s.term)}&page=${s.page}&kind=${kind || 'all'}`), placeholderData: keepPreviousData, refetchInterval: 30_000 })
  return (
    <>
      <PageHeader title="Sorunlu sayaçlar" description="Okunamayan, uyarı veren veya bu dönem hiç okunmamış sayaçlar." />
      <div className="flex flex-col gap-3 sm:flex-row sm:items-start">
        <SearchBox value={s.search} onChange={s.setSearch} placeholder="Bina, daire veya sayaç no ara" />
        <SelectField label="Durum" className="[&>label]:sr-only sm:w-52" value={kind} onChange={(v) => { setQuery(v ? { durum: v } : {}, { replace: true }); s.setPage(1) }} emptyLabel="Tüm sorunlar" options={options(problemKinds)} />
      </div>
      <DataList rows={data?.items} error={error} total={data?.total} page={s.page} onPage={s.setPage} empty={s.search || kind ? 'Aramanıza uyan sayaç yok.' : 'Sorunlu sayaç yok.'}
        columns={[
          { header: 'Sayaç', cell: (m) => <span className="flex items-start gap-2.5 text-left"><span className="mt-0.5"><MeterMark type={m.type} /></span><span><span className="font-medium tabular-nums">{m.number}</span><span className="block text-sm text-muted-foreground">{meterTypes[m.type]}</span></span></span> },
          { header: 'Bina', cell: (m) => <Link to={`/binalar/${m.buildingId}`} className="underline-offset-4 hover:underline">{place(m)}</Link> },
          { header: 'Daire', cell: (m) => <>{m.flatNumber}{m.occupantName && <span className="text-muted-foreground">, {m.occupantName}</span>}</> },
          { header: 'Durum', className: 'whitespace-normal', cell: (m) => <Status tone={tones[m.kind] ?? 'idle'}>{m.problem ?? problemKinds[m.kind as keyof typeof problemKinds]}</Status> },
          { header: 'Son deneme', cell: (m) => formatDate(m.lastAttemptAt, true) },
          { header: 'Son okuma', cell: (m) => formatDate(m.lastReadingAt, true) },
        ]} />
    </>
  )
}

export function LogsPage() {
  const can = useCan()
  const [query, setQuery] = useSearchParams()
  const tab = query.get('sekme') ?? (can('events.view') ? 'cihaz' : 'islem')
  return (
    <>
      <PageHeader title="Olay kayıtları" description="Modem ve okuma olayları 90 gün saklanır." />
      <Tabs value={tab} onValueChange={(sekme) => setQuery({ sekme }, { replace: true })} className="gap-5">
        <TabsList>
          {can('events.view') && <TabsTrigger value="cihaz">Modem ve okuma</TabsTrigger>}
          {can('audit.view') && <TabsTrigger value="islem">Kullanıcı işlemleri</TabsTrigger>}
        </TabsList>
        <TabsContent value="cihaz" className="grid gap-5">{can('events.view') && <Events />}</TabsContent>
        <TabsContent value="islem" className="grid gap-5">{can('audit.view') && <AuditList />}</TabsContent>
      </Tabs>
    </>
  )
}

/** Yönetici bütün bayilerin kayıtlarını görür ve isterse tek bayiye süzer. Bayide görünmez. */
function useResellerFilter(onChange: () => void) {
  const can = useCan()
  const { data: me } = useMe()
  const [id, setId] = useState('')
  const admin = !!me && !me.resellerId
  const { data } = useQuery({ queryKey: ['resellers', 'filter'], queryFn: () => api<Paged<ResellerListItem>>('GET', 'resellers?pageSize=200'), enabled: admin && can('resellers.view') })
  const field = admin && data && <SelectField label="Bayi" className="[&>label]:sr-only sm:w-56" value={id} onChange={(v) => { setId(v); onChange() }} emptyLabel="Tüm bayiler" options={data.items.map((r) => ({ value: r.id, label: r.name }))} />
  return { admin, field, query: id ? `&resellerId=${id}` : '' }
}

function Events() {
  const s = usePagedSearch()
  const r = useResellerFilter(() => s.setPage(1))
  const [kind, setKind] = useState('')
  const { data, error } = useQuery({ queryKey: ['events', s.term, kind, s.page, r.query], queryFn: () => api<Paged<DeviceEvent>>('GET', `events?search=${encodeURIComponent(s.term)}&page=${s.page}&kind=${kind}${r.query}`), placeholderData: keepPreviousData, refetchInterval: 15_000 })
  return (
    <>
      <div className="flex flex-col gap-3 sm:flex-row sm:items-start">
        <SearchBox value={s.search} onChange={s.setSearch} placeholder="Sayaç no, IMEI veya açıklama ara" />
        <SelectField label="Olay" className="[&>label]:sr-only sm:w-56" value={kind} onChange={(v) => { setKind(v); s.setPage(1) }} emptyLabel="Tüm olaylar" options={options(eventKinds)} />
        {r.field}
      </div>
      <DataList rows={data?.items} error={error} total={data?.total} page={s.page} onPage={s.setPage} empty={s.search || kind || r.query ? 'Aramanıza uyan olay yok.' : 'Henüz olay yok.'}
        columns={[
          { header: 'Olay', cell: (e) => <span className="font-medium">{eventKinds[e.kind] ?? e.kind}</span> },
          { header: 'Tarih', cell: (e) => formatDate(e.at, true) },
          ...(r.admin ? [{ header: 'Bayi', cell: (e: DeviceEvent) => e.resellerName ?? 'Silinmiş bayi' }] : []),
          { header: 'Bina', cell: (e) => (e.buildingId && !r.admin ? <Link to={`/binalar/${e.buildingId}`} className="underline-offset-4 hover:underline">{e.buildingName}</Link> : e.buildingName ?? '—') },
          { header: 'Modem', cell: (e) => <span className="tabular-nums">{e.imei ?? '—'}</span> },
          { header: 'Açıklama', className: 'whitespace-normal', cell: (e) => e.detail ?? '—' },
        ]} />
    </>
  )
}

function AuditList() {
  const s = usePagedSearch()
  const r = useResellerFilter(() => s.setPage(1))
  const { data, error } = useQuery({ queryKey: ['audit', s.term, s.page, r.query], queryFn: () => api<Paged<Audit>>('GET', `audit?search=${encodeURIComponent(s.term)}&page=${s.page}${r.query}`), placeholderData: keepPreviousData })
  return (
    <>
      <div className="flex flex-col gap-3 sm:flex-row sm:items-start"><SearchBox value={s.search} onChange={s.setSearch} placeholder="Açıklamada ara" />{r.field}</div>
      <DataList rows={data?.items} error={error} total={data?.total} page={s.page} onPage={s.setPage} empty={s.search || r.query ? 'Aramanıza uyan işlem yok.' : 'Henüz işlem yok.'}
        columns={[
          { header: 'İşlem', cell: (a) => <span className="font-medium">{auditActions[a.action] ?? a.action}</span> },
          { header: 'Açıklama', className: 'whitespace-normal', cell: (a) => a.detail ?? '—' },
          { header: 'Kullanıcı', cell: (a) => a.userName ?? '—' },
          ...(r.admin ? [{ header: 'Bayi', cell: (a: Audit) => a.resellerName ?? '—' }] : []),
          { header: 'Tarih', cell: (a) => formatDate(a.at, true) },
        ]} />
    </>
  )
}

export function ReportFacts({ rows }: { rows: BuildingReport[] }) {
  const sum = (key: 'gasInvoices' | 'invoiceTotal' | 'heating' | 'hotWater') => rows.reduce((s, x) => s + x[key], 0)
  return (
    <Facts>
      <Fact label="Kesilen fatura" big>{formatMoney(sum('invoiceTotal'))}</Fact>
      <Fact label="Gaz faturaları" big>{formatMoney(sum('gasInvoices'))}</Fact>
      <Fact label="Isınma" big>{formatNumber(sum('heating'))} kWh</Fact>
      <Fact label="Sıcak su" big>{formatNumber(sum('hotWater'))} m³</Fact>
    </Facts>
  )
}

export function ReportsPage() {
  const year = new Date().getFullYear()
  const [f, set] = useState({ from: `${year}-01-01`, to: `${year}-12-31` })
  const { busy, run } = useSubmit()
  const range = new URLSearchParams(Object.entries(f).filter(([, v]) => v)).toString()
  const { data, error } = useQuery({ queryKey: ['report', range], queryFn: () => api<BuildingReport[]>('GET', `reports/buildings?${range}`), placeholderData: keepPreviousData, retry: false })
  return (
    <>
      <PageHeader title="Raporlar" description="Onaylı dönemlerin bina bina toplamı.">
        <SubmitButton type="button" variant="outline" busy={busy} disabled={busy || !data?.length} onClick={() => run(() => download(`reports/buildings/excel?${range}`))}><FileSpreadsheet />Excel indir</SubmitButton>
      </PageHeader>
      <div className="grid gap-3 sm:grid-cols-[12rem_12rem]">
        <TextField label="Fatura tarihi, ilk gün" type="date" value={f.from} onChange={(from) => set({ ...f, from })} />
        <TextField label="Fatura tarihi, son gün" type="date" value={f.to} onChange={(to) => set({ ...f, to })} />
      </div>
      {data && data.length > 0 && <ReportFacts rows={data} />}
      <DataList rows={data?.map((x) => ({ ...x, id: x.buildingId }))} error={error} empty="Bu tarihlerde onaylı dönem yok."
        columns={[
          { header: 'Bina', cell: (r) => <span className="font-medium">{place(r)}</span> },
          { header: 'Dönem', numeric: true, cell: (r) => r.terms },
          { header: 'Kesilen fatura', numeric: true, cell: (r) => <span className="tabular-nums">{formatMoney(r.invoiceTotal)}</span> },
          { header: 'Gaz faturaları', numeric: true, cell: (r) => <span className="tabular-nums">{formatMoney(r.gasInvoices)}</span> },
          { header: 'Isınma (kWh)', numeric: true, cell: (r) => <span className="tabular-nums">{formatNumber(r.heating)}</span> },
          { header: 'Sıcak su (m³)', numeric: true, cell: (r) => <span className="tabular-nums">{formatNumber(r.hotWater)}</span> },
          { header: 'Soğuk su (m³)', numeric: true, cell: (r) => <span className="tabular-nums">{formatNumber(r.coldWater)}</span> },
        ]} />
    </>
  )
}

const states = { active: 'Aktif', endingSoon: 'Bitmek üzere', grace: 'Ek sürede', expired: 'Bitti', notStarted: 'Başlamadı' }
const subscriptionTones: Record<string, Tone> = { active: 'ok', endingSoon: 'warn', grace: 'warn', expired: 'bad', notStarted: 'idle' }
/** Sistem yöneticisinin ana sayfası: hangi bayi ne kadar kullanıyor, kimin aboneliği bitiyor; tek tıkla hesabına geçilir. */
export function ResellerUsage({ me }: { me: Me }) {
  const [search, setSearch] = useState('')
  const account = useSwitch()
  const { data, error } = useQuery({ queryKey: ['report', 'resellers'], queryFn: () => api<ResellerReport[]>('GET', 'reports/resellers') })
  const { data: cities } = useCities()
  const city = (r: ResellerReport) => cities?.find((c) => c.id === r.cityId)?.name ?? ''
  const rows = data?.filter((r) => fold(`${r.name} ${city(r)}`).includes(fold(search.trim())))
  const subscription = (r: ResellerReport) => <Status tone={subscriptionTones[r.state]}>{r.endsOn && r.state !== 'active' ? `${states[r.state]}, ${formatDate(r.endsOn)}` : r.endsOn ? formatDate(r.endsOn) : states[r.state]}</Status>
  const of = (used: number, limit: number | null) => <span className="tabular-nums">{used}{limit !== null && <span className="text-muted-foreground"> / {limit}</span>}</span>
  return (
    <>
      <section className="grid gap-3">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 className="text-lg font-semibold">Bayilerin kullanımı</h2>
          <SearchBox value={search} onChange={setSearch} placeholder="Bayi veya il ara" />
        </div>
        <DataList rows={rows} error={error} empty={search ? 'Aramanıza uyan bayi yok.' : 'Henüz bayi yok.'}
          columns={[
            { header: 'Bayi', cell: (r) => <><div className="font-medium">{r.name}</div><div className="text-sm text-muted-foreground">{city(r)}</div></> },
            { header: 'Bina', numeric: true, cell: (r) => of(r.buildings, r.buildingLimit) },
            { header: 'Sayaç', numeric: true, cell: (r) => of(r.meters, r.meterLimit) },
            { header: 'Aktif modem', numeric: true, cell: (r) => <span className="tabular-nums">{r.modemsOnline} / {r.modems}</span> },
            { header: 'Abonelik', cell: (r) => subscription(r) },
          ]}
          compact={(r) => <span className="flex flex-wrap items-center gap-x-2 gap-y-1.5 text-muted-foreground"><span>{of(r.buildings, r.buildingLimit)} bina, {of(r.meters, r.meterLimit)} sayaç, {r.modemsOnline} / {r.modems} modem aktif</span>{r.state !== 'active' && subscription(r)}</span>}
          actions={me.canSwitch ? (r) => <Button size="sm" variant="outline" disabled={account.busy} aria-label={`${r.name} hesabına geç`} onClick={() => account.to(r.id)}><LogIn />Hesaba geç</Button> : undefined} />
      </section>
    </>
  )
}
