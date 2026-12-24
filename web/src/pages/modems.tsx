import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query'
import { ChevronDown, CircleStop, Droplet, Flame, Gauge, Link2, Link2Off, Pencil, Plus, RadioTower, Router, SquareCheck, Trash2 } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router'
import { ConfirmDialog, DataList, Fact, Facts, Meterbar, PageHeader, SearchBox, States, Status, type Column } from '@/components/app/common'
import { FormDialog, Menu } from '@/components/app/dialogs'
import { SelectField, SubmitButton, TextField } from '@/components/app/form'
import { Button } from '@/components/ui/button'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { api, type Building, type Flat, type MeterType, type Modem, type ModemSummary, type Paged, type ReadingProgress, type UnknownModem } from '@/lib/api'
import { formatDate, formatNumber, useBuildings, useCan, useDebounced, useMe, useSubmit } from '@/lib/hooks'

const states = { waiting: 'Bağlanması bekleniyor', online: 'Aktif', offline: 'Pasif' } as const

export function ModemBadge({ modem: m }: { modem: Modem }) {
  return <Status tone={({ waiting: 'idle', online: 'ok', offline: 'bad' } as const)[m.state]}>{states[m.state]}</Status>
}

const place = (m: Modem) => (m.buildingId ? [m.siteName, m.buildingName].filter(Boolean).join(', ') : null)

const refresh = ['modems', 'modem-summary', 'reading', 'flats', 'properties', 'site']
function useModems(query: string, enabled = true) {
  return useQuery({ enabled, queryKey: ['modems', query], queryFn: () => api<Paged<Modem>>('GET', `modems?${query}`), placeholderData: keepPreviousData, refetchInterval: 10_000 })
}

/** Bir modemin "⋯" menüsü. Yönetici modemi siler; düzenleme ve taşıma bayinin hesabında yapılır. */
function ModemMenu({ modem: m, inBuilding }: { modem: Modem; inBuilding?: boolean }) {
  const { data: me } = useMe()
  const [open, setOpen] = useState<'edit' | 'remove' | null>(null)
  const { busy, run } = useSubmit(refresh)
  const own = !!me?.resellerId
  return (
    <>
      <Menu label={`${m.imei} için işlemler`}>
        {own && <DropdownMenuItem onSelect={() => setOpen('edit')}><Pencil />Düzenle veya taşı</DropdownMenuItem>}
        {own && inBuilding && <DropdownMenuItem onSelect={() => run(() => api('PUT', `modems/${m.id}`, { imei: m.imei, name: m.name, buildingId: null }), undefined, 'Modem binadan ayrıldı. Boştaki modemler arasında duruyor.')}><Link2Off />Binadan ayır</DropdownMenuItem>}
        <DropdownMenuItem variant="destructive" onSelect={() => setOpen('remove')}><Trash2 />Sil</DropdownMenuItem>
      </Menu>
      {open === 'edit' && <ModemDialog modem={m} onClose={() => setOpen(null)} />}
      <ConfirmDialog open={open === 'remove'} onClose={() => setOpen(null)} busy={busy} title="Modem silinsin mi?" confirm="Modemi sil"
        description={<><strong>{m.imei}</strong>{m.resellerName && ` (${m.resellerName})`} artık veri gönderemez{m.buildingId && ` ve ${place(m)} bu modemden okunmaz`}. Geçmiş okumalar saklanır.</>}
        onConfirm={() => run(() => api('DELETE', `modems/${m.id}`), () => setOpen(null), 'Modem silindi.')} />
    </>
  )
}

function ModemList({ query, page, onPage, empty }: { query: string; page: number; onPage: (p: number) => void; empty: string }) {
  const can = useCan()
  const { data: me } = useMe()
  const { data, error } = useModems(query)
  const columns: Column<Modem>[] = [
    { header: 'Modem no', cell: (m) => <div><div className="font-medium tabular-nums">{m.imei}</div>{m.name && <div className="text-sm text-muted-foreground">{m.name}</div>}</div> },
    ...(me?.resellerId ? [] : [{ header: 'Bayi', className: 'whitespace-normal', cell: (m: Modem) => m.resellerName }]),
    { header: 'Bina', className: 'whitespace-normal', cell: (m: Modem) => (m.buildingId ? (me?.resellerId ? <Link className="underline-offset-4 hover:underline" to={`/binalar/${m.buildingId}`}>{place(m)}</Link> : place(m)) : <span className="text-muted-foreground">Boşta</span>) },
    { header: 'Okuduğu sayaç', numeric: true, cell: (m) => (m.buildingId ? formatNumber(m.meterCount) : '—') },
    { header: 'Durum', cell: (m) => <span className="inline-flex flex-wrap gap-1.5 max-md:justify-end"><ModemBadge modem={m} />{m.reportsFault && <Status tone="warn">Modem arıza bildiriyor</Status>}</span> },
    { header: 'Son veri', cell: (m) => formatDate(m.lastDataAt, true) },
  ]
  return <DataList dense rows={data?.items} total={data?.total} page={page} onPage={onPage} error={error} empty={empty} columns={columns} actions={can('modems.manage') ? (m) => <ModemMenu modem={m} /> : undefined} />
}

export function ModemsPage() {
  const can = useCan()
  const { data: me } = useMe()
  const [search, setSearch] = useState('')
  const [state, setState] = useState('')
  const [page, setPage] = useState(1)
  const [adding, setAdding] = useState(false)
  const term = useDebounced(search)
  const { data: sum } = useQuery({ queryKey: ['modem-summary'], queryFn: () => api<ModemSummary>('GET', 'modems/summary'), refetchInterval: 10_000 })
  return (
    <>
      <PageHeader title="Modemler" description={me?.resellerId ? undefined : 'Bütün bayilerin modemleri. Düzenlemek veya taşımak için bayinin hesabına geçin.'}>
        {can('modems.manage') && me?.resellerId && <Button onClick={() => setAdding(true)}><Plus />Modem ekle</Button>}
      </PageHeader>
      {sum && sum.total > 0 && (
        <Facts className="grid-cols-3 lg:grid-cols-3">
          <Fact label="Toplam modem" big>{formatNumber(sum.total)}</Fact>
          <Fact label="Aktif modem" big><span className="text-ok">{formatNumber(sum.online)}</span></Fact>
          <Fact label="Pasif modem" big>{formatNumber(sum.offline + sum.waiting)}{sum.waiting > 0 && <span className="block text-sm font-normal tracking-normal text-muted-foreground">{sum.waiting} tanesi hiç bağlanmadı</span>}</Fact>
        </Facts>
      )}
      <div className="flex flex-col gap-3 sm:flex-row">
        <SearchBox value={search} onChange={(v) => { setSearch(v); setPage(1) }} placeholder="IMEI, ad veya bina ara" />
        <SelectField label="Durum" className="[&>label]:sr-only sm:w-56" value={state} onChange={(v) => { setState(v); setPage(1) }} emptyLabel="Tüm durumlar" options={Object.entries(states).map(([value, label]) => ({ value, label }))} />
      </div>
      <ModemList query={`page=${page}&search=${encodeURIComponent(term)}&state=${state}`} page={page} onPage={setPage}
        empty={term || state ? 'Aramanıza uyan modem yok.' : !me?.resellerId ? 'Henüz kayıtlı modem yok.' : 'Henüz modem yok. Modemin etiketindeki IMEI ile ekleyin; bağlandığında kendiliğinden aktif olur.'} />
      {can('modems.unknown') && <UnknownModems />}
      {adding && <ModemDialog modem={null} onClose={() => setAdding(false)} />}
    </>
  )
}

function UnknownModems() {
  const { data, error } = useQuery({ queryKey: ['modems-unknown'], queryFn: () => api<UnknownModem[]>('GET', 'modems/unknown'), refetchInterval: 15_000 })
  return (
    <section className="grid gap-3">
      <div><h2 className="text-lg font-semibold tracking-tight">Kayıtsız modemler</h2><p className="text-sm text-muted-foreground">Sunucuya bağlanan ama hiçbir bayide kayıtlı olmayan IMEI'ler. Verileri işlenmez.</p></div>
      <DataList rows={data?.map((x) => ({ ...x, id: x.imei }))} error={error} empty="Kayıtsız modem denemesi yok." columns={[
        { header: 'IMEI', cell: (x) => <span className="font-medium tabular-nums">{x.imei}</span> },
        { header: 'Son deneme', cell: (x) => formatDate(x.lastSeenAt, true) },
        { header: 'İlk deneme', cell: (x) => formatDate(x.firstSeenAt, true) },
        { header: 'Deneme', cell: (x) => x.count },
        { header: 'Adres', cell: (x) => x.address ?? '—' },
      ]} />
    </section>
  )
}

function ModemDialog({ modem: m, onClose }: { modem: Modem | null; onClose: () => void }) {
  const { busy, errors, run } = useSubmit(refresh)
  const { data } = useBuildings()
  const [f, set] = useState({ imei: m?.imei ?? '', name: m?.name ?? '', buildingId: m?.buildingId ?? '' })
  const moving = !!m?.buildingId && f.buildingId !== m.buildingId
  return (
    <FormDialog title={m ? 'Modemi düzenle' : 'Modem ekle'} busy={busy} onClose={onClose}
      description={m ? undefined : 'IMEI modemin etiketinde yazan 15 haneli numaradır. Modem bağlandığında kendiliğinden aktif olur ve binayı okumaya başlar.'}
      onSubmit={() => run(() => api(m ? 'PUT' : 'POST', m ? `modems/${m.id}` : 'modems', { ...f, buildingId: f.buildingId || null }), onClose, moving ? 'Modem taşındı.' : 'Modem kaydedildi.')}>
      <TextField label="IMEI" className="sm:col-span-2" inputMode="numeric" value={f.imei} onChange={(imei) => set({ ...f, imei })} error={errors.imei} hint={m ? 'Cihaz değiştiyse yeni cihazın IMEI numarasını yazın.' : undefined} />
      <SelectField label="Bina" className="sm:col-span-2" value={f.buildingId} onChange={(v) => set({ ...f, buildingId: v })} emptyLabel="Boşta" options={(data ?? []).map((b) => ({ value: b.id, label: [b.siteName, b.name].filter(Boolean).join(', ') }))} hint={moving ? `${place(m)} artık bu modemden okunmaz, oradaki bekleyen okumalar durur.` : undefined} />
      <TextField label="Ad" optional className="sm:col-span-2" value={f.name} onChange={(name) => set({ ...f, name })} error={errors.name} placeholder="Kazan dairesi" />
    </FormDialog>
  )
}

/** Binanın sayfasından modem bağlama: bayinin kayıtlı modemlerinden seçilir veya yenisi IMEI ile kaydedilir. */
function ConnectModemDialog({ building, onClose }: { building: Building; onClose: () => void }) {
  const [tab, setTab] = useState<string | null>(null)
  const [search, setSearch] = useState('')
  const [picked, setPicked] = useState<Modem | null>(null)
  const [f, set] = useState({ imei: '', name: '' })
  const { busy, errors, run } = useSubmit(refresh)
  const term = useDebounced(search)
  const all = useModems('pageSize=200')
  const { data, error } = useModems(`pageSize=200&search=${encodeURIComponent(term)}`)
  // Boştakiler önce gelir; bu binadakiler zaten bağlıdır, listede yer almaz.
  const other = (list?: Modem[]) => (list ?? []).filter((m) => m.buildingId !== building.id).sort((x, y) => Number(!!x.buildingId) - Number(!!y.buildingId))
  const rows = other(data?.items)
  const current = tab ?? (all.data && other(all.data.items).length === 0 ? 'yeni' : 'sec')
  const save = () => {
    if (current === 'yeni') return run(() => api('POST', 'modems', { ...f, buildingId: building.id }), onClose, 'Modem kaydedildi ve binaya bağlandı.')
    if (picked) return run(() => api('PUT', `modems/${picked.id}`, { imei: picked.imei, name: picked.name, buildingId: building.id }), onClose, 'Modem binaya bağlandı.')
  }
  return (
    <FormDialog title="Modem bağla" description={`${building.name} bu modemden okunacak.`} submit="Binaya bağla" busy={busy} disabled={current === 'sec' && !picked} onClose={onClose} onSubmit={save}>
      {!all.data ? <div className="sm:col-span-2"><States error={all.error} loading>{null}</States></div> : (
        <Tabs value={current} onValueChange={setTab} className="min-w-0 gap-4 sm:col-span-2">
          <TabsList><TabsTrigger value="sec">Modemlerimden seç</TabsTrigger><TabsTrigger value="yeni">Yeni modem kaydet</TabsTrigger></TabsList>
          <TabsContent value="sec" className="grid gap-3">
            <SearchBox value={search} onChange={(v) => { setSearch(v); setPicked(null) }} placeholder="IMEI, ad veya bina ara" />
            {error ? <States error={error}>{null}</States> : rows.length === 0
              ? <p className="rounded-lg bg-muted px-4 py-6 text-center text-muted-foreground">{term ? 'Aramanıza uyan modem yok.' : 'Seçilebilecek modem yok. "Yeni modem kaydet" ile IMEI girin.'}</p>
              : (
                <div role="radiogroup" aria-label="Modemler" className="max-h-72 divide-y overflow-y-auto rounded-lg border">
                  {rows.map((m) => (
                    <label key={m.id} className="flex min-h-14 cursor-pointer items-center gap-3 px-3 py-2 hover:bg-muted has-checked:bg-accent has-focus-visible:ring-2 has-focus-visible:ring-ring has-focus-visible:ring-inset">
                      <input type="radio" name="modem" className="size-4 shrink-0 accent-primary" checked={picked?.id === m.id} onChange={() => setPicked(m)} />
                      <span className="min-w-0 flex-1"><span className="block font-medium tabular-nums">{m.imei}</span><span className="block truncate text-sm text-muted-foreground">{[m.name, place(m) ?? 'Boşta'].filter(Boolean).join(', ')}</span></span>
                      <ModemBadge modem={m} />
                    </label>
                  ))}
                </div>
              )}
            {picked?.buildingId && <p role="status" className="rounded-lg bg-warn-soft px-3 py-2 text-warn">Modem {place(picked)} binasından alınır. O bina artık bu modemden okunmaz, bekleyen okumaları durur.</p>}
          </TabsContent>
          <TabsContent value="yeni" className="grid gap-4">
            <TextField label="IMEI" inputMode="numeric" value={f.imei} onChange={(imei) => set({ ...f, imei })} error={errors.imei} hint="Modemin etiketinde yazan 15 haneli numara. Modem bağlanınca kendiliğinden aktif olur." />
            <TextField label="Ad" optional value={f.name} onChange={(name) => set({ ...f, name })} error={errors.name} placeholder="Kazan dairesi" />
          </TabsContent>
        </Tabs>
      )}
    </FormDialog>
  )
}

const buildingQuery = (id: string) => `buildingId=${id}&pageSize=100`

/** Bina başlığındaki modem. Bir binanın tek modemi olur; yoksa buradan seçilip bağlanır. Eskiden çok modem bağlanmışsa hepsi görünür. */
export function BuildingModem({ building }: { building: Building }) {
  const can = useCan()
  const [adding, setAdding] = useState(false)
  const { data, error } = useModems(buildingQuery(building.id))
  return (
    <section aria-label="Binanın modemi" className="grid content-center gap-3 p-4 sm:p-5">
      {!data ? <span className={error ? 'text-destructive' : 'text-muted-foreground'}>{error ? error.message : 'Modem bilgisi yükleniyor'}</span> : data.items.length === 0 ? (
        <div className="flex items-center justify-between gap-3">
          <div className="flex min-w-0 items-center gap-3"><Router className="size-5 shrink-0 text-muted-foreground" /><div><div className="font-medium">Modem bağlı değil</div><div className="text-sm text-muted-foreground">Sayaçları okumak için gerekir.</div></div></div>
          {can('modems.manage') && <Button onClick={() => setAdding(true)}><Link2 />Modem seç</Button>}
        </div>
      ) : data.items.map((m) => (
        <div key={m.id} className="flex items-center justify-between gap-3">
          <div className="flex min-w-0 items-center gap-3">
            <Router className={`size-5 shrink-0 ${m.state === 'online' ? 'text-primary' : 'text-muted-foreground'}`} />
            <div className="grid min-w-0 gap-0.5">
              <span className="flex flex-wrap items-center gap-x-2.5 gap-y-1"><span className="font-medium tabular-nums">{m.imei}</span><ModemBadge modem={m} />{m.reportsFault && <Status tone="warn">Modem arıza bildiriyor</Status>}</span>
              <span className="text-sm text-muted-foreground">{[m.name, m.lastDataAt ? `Son veri ${formatDate(m.lastDataAt, true)}` : 'Henüz veri gelmedi'].filter(Boolean).join(', ')}</span>
            </div>
          </div>
          {can('modems.manage') && <ModemMenu modem={m} inBuilding />}
        </div>
      ))}
      {adding && <ConnectModemDialog building={building} onClose={() => setAdding(false)} />}
    </section>
  )
}

/** Son okumanın özeti; okuma sürerken canlı ilerler ve sayaç listesini yeniler. */
export function ReadingBar({ buildingId, selected, onRead }: { buildingId: string; selected: string[]; onRead: () => void }) {
  const can = useCan()
  const qc = useQueryClient()
  const { busy, run } = useSubmit(['reading'])
  // Modem yokken okuma başlatılamaz; tek yapılacak iş yandaki "Modem seç" olur.
  const noModem = useModems(buildingQuery(buildingId), can('modems.view')).data?.total === 0
  const { data: p, error } = useQuery({
    queryKey: ['reading', buildingId], queryFn: () => api<ReadingProgress | null>('GET', `buildings/${buildingId}/reading`),
    refetchInterval: (q) => (q.state.data?.open ? 2_000 : 20_000),
  })
  const finished = p ? p.done + p.failed + p.cancelled : 0
  const seen = useRef<string>('')
  useEffect(() => {
    const now = p ? `${p.batchId}:${finished}` : ''
    if (seen.current && now !== seen.current) for (const k of ['flats', 'building', 'properties', 'site']) qc.invalidateQueries({ queryKey: [k] })
    seen.current = now
  }, [p, finished, qc])
  if (error || p === undefined) return <States error={error} loading>{null}</States>
  const open = !!p?.open
  return (
    <section aria-label="Okuma" className="grid content-center gap-3 p-4 sm:p-5">
      <div className="flex items-center justify-between gap-3">
        <div className="flex min-w-0 items-center gap-3">
          <RadioTower className={`size-5 shrink-0 ${open ? 'text-primary motion-safe:animate-pulse' : 'text-muted-foreground'}`} />
          <div className="min-w-0" aria-live="polite">
            <div className="font-medium">{!p ? 'Henüz modemle okuma yapılmadı' : open ? `Okunuyor: ${finished} / ${p.total}` : `Son okuma: ${p.done} / ${p.total} sayaç okundu`}</div>
            {p && <div className="text-sm text-muted-foreground">
              {open ? (p.modemOnline ? (p.currentMeter ? `Sıradaki sayaç ${p.currentMeter}` : 'Sıra bekleniyor') : 'Modem pasif. Bağlanınca okuma kendiliğinden sürer.') : formatDate(p.startedAt, true)}
              {p.failed > 0 && `, ${p.failed} okunamadı`}{!open && p.cancelled > 0 && `, ${p.cancelled} iptal`}
            </div>}
          </div>
        </div>
        {can('readings.start') && (open
          ? <SubmitButton type="button" variant="outline" busy={busy} onClick={() => run(() => api('DELETE', `buildings/${buildingId}/reading`), undefined, 'Okuma durduruldu.')}><CircleStop />Durdur</SubmitButton>
          : !noModem && <ReadMenu buildingId={buildingId} selected={selected} busy={busy} onStart={(body) => run(() => api('POST', `buildings/${buildingId}/reading`, body), onRead, 'Okuma başladı.')} />)}
      </div>
      {open && p && (
        <Meterbar label="Okuma ilerlemesi" value={finished} max={p.total} />
      )}
    </section>
  )
}

const kinds: { type: MeterType; label: string; icon: typeof Flame; className: string }[] = [
  { type: 'hotWater', label: 'Yalnız sıcak su', icon: Droplet, className: 'text-hot' },
  { type: 'calorimeter', label: 'Yalnız kalorimetreler', icon: Flame, className: 'text-heat' },
  { type: 'coldWater', label: 'Yalnız soğuk su', icon: Droplet, className: 'text-cold' },
]
/** Neyin okunacağı seçilir; binada modemle okunan sayacı olmayan tür kapalıdır. */
function ReadMenu({ buildingId, selected, busy, onStart }: { buildingId: string; selected: string[]; busy: boolean; onStart: (body: { type?: MeterType; meterIds?: string[] }) => void }) {
  const { data } = useQuery({ queryKey: ['flats', buildingId], queryFn: () => api<Flat[]>('GET', `buildings/${buildingId}/flats`) })
  const meters = data?.flatMap((f) => f.meters).filter((m) => m.method === 'modem')
  const count = (n: number | undefined) => <span className="ml-auto pl-4 text-muted-foreground tabular-nums">{n}</span>
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild><SubmitButton type="button" busy={busy}>Sayaçları oku<ChevronDown /></SubmitButton></DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-64">
        <DropdownMenuItem disabled={meters?.length === 0} onSelect={() => onStart({})}><Gauge />Tüm sayaçlar{count(meters?.length)}</DropdownMenuItem>
        <DropdownMenuSeparator />
        {kinds.map((k) => {
          const n = meters?.filter((m) => m.type === k.type).length
          return <DropdownMenuItem key={k.type} disabled={n === 0} onSelect={() => onStart({ type: k.type })}><k.icon className={k.className} />{k.label}{count(n)}</DropdownMenuItem>
        })}
        <DropdownMenuSeparator />
        <DropdownMenuItem disabled={selected.length === 0} onSelect={() => onStart({ meterIds: selected })}><SquareCheck />{selected.length ? 'Seçilenler' : 'Seçilenler (listeden işaretleyin)'}{selected.length > 0 && count(selected.length)}</DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )
}
