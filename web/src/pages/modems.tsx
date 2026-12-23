import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query'
import { CircleStop, Pencil, Plus, RadioTower, Trash2 } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router'
import { ConfirmDialog, DataList, PageHeader, SearchBox, States, type Column } from '@/components/app/common'
import { FormDialog, Menu } from '@/components/app/dialogs'
import { SelectField, SubmitButton, TextField } from '@/components/app/form'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { DropdownMenuItem } from '@/components/ui/dropdown-menu'
import { api, type Building, type Modem, type Paged, type ReadingProgress, type UnknownModem } from '@/lib/api'
import { formatDate, useBuildings, useCan, useDebounced, useMe, useSubmit } from '@/lib/hooks'

const states = { waiting: 'Bağlanması bekleniyor', online: 'Çevrimiçi', offline: 'Çevrimdışı' } as const

export function ModemBadge({ modem: m }: { modem: Modem }) {
  const look = { waiting: 'text-muted-foreground', online: 'border-emerald-200 bg-emerald-50 text-emerald-800', offline: 'border-red-200 bg-red-50 text-red-800' }[m.state]
  return <Badge variant="outline" className={look}>{states[m.state]}</Badge>
}

const place = (m: Modem) => (m.buildingId ? [m.siteName, m.buildingName].filter(Boolean).join(', ') : null)

function useModems(query: string) {
  return useQuery({ queryKey: ['modems', query], queryFn: () => api<Paged<Modem>>('GET', `modems?${query}`), placeholderData: keepPreviousData, refetchInterval: 10_000 })
}

function ModemList({ query, page, onPage, empty, inBuilding }: { query: string; page?: number; onPage?: (p: number) => void; empty: string; inBuilding?: string }) {
  const can = useCan()
  const { data: me } = useMe()
  const [edit, setEdit] = useState<Modem | null>(null)
  const [remove, setRemove] = useState<Modem | null>(null)
  const { busy, run } = useSubmit(['modems', 'reading'])
  const { data, error } = useModems(query)
  const columns: Column<Modem>[] = [
    { header: 'Modem', cell: (m) => <div><div className="font-medium tabular-nums">{m.imei}</div>{m.name && <div className="text-sm text-muted-foreground">{m.name}</div>}</div> },
    { header: 'Durum', cell: (m) => <span className="inline-flex flex-wrap justify-end gap-1.5"><ModemBadge modem={m} />{m.reportsFault && <Badge variant="outline" className="border-amber-300 bg-amber-50 text-amber-900">Modem arıza bildiriyor</Badge>}</span> },
    { header: 'Son veri', cell: (m) => formatDate(m.lastDataAt, true) },
    ...(inBuilding ? [] : [{ header: 'Bina', cell: (m: Modem) => (m.buildingId ? (me?.resellerId ? <Link className="underline-offset-4 hover:underline" to={`/binalar/${m.buildingId}?sekme=modemler`}>{place(m)}</Link> : place(m)) : <span className="text-muted-foreground">Boşta</span>) }]),
    ...(me?.resellerId ? [] : [{ header: 'Bayi', cell: (m: Modem) => m.resellerName }]),
  ]
  const manage = can('modems.manage') && !!me?.resellerId
  return (
    <>
      <DataList rows={data?.items} total={data?.total} page={page} onPage={onPage} error={error} empty={empty} columns={columns}
        actions={manage ? (m) => (
          <Menu label={`${m.imei} için işlemler`}>
            <DropdownMenuItem onSelect={() => setEdit(m)}><Pencil />Düzenle veya taşı</DropdownMenuItem>
            <DropdownMenuItem variant="destructive" onSelect={() => setRemove(m)}><Trash2 />Sil</DropdownMenuItem>
          </Menu>
        ) : undefined} />
      {edit && <ModemDialog modem={edit} onClose={() => setEdit(null)} />}
      <ConfirmDialog open={!!remove} onClose={() => setRemove(null)} busy={busy} title="Modem silinsin mi?" confirm="Modemi sil"
        description={<><strong>{remove?.imei}</strong> artık veri gönderemez{remove?.buildingId && ` ve ${place(remove)} bu modemden okunmaz`}. Geçmiş okumalar saklanır.</>}
        onConfirm={() => run(() => api('DELETE', `modems/${remove!.id}`), () => setRemove(null), 'Modem silindi.')} />
    </>
  )
}

export function ModemsPage() {
  const can = useCan()
  const { data: me } = useMe()
  const [search, setSearch] = useState('')
  const [state, setState] = useState('')
  const [page, setPage] = useState(1)
  const [adding, setAdding] = useState(false)
  const term = useDebounced(search)
  return (
    <>
      <PageHeader title="Modemler" description={me?.resellerId ? undefined : 'Tüm bayilerin modemleri. Değişiklik için bayinin hesabına geçin.'}>
        {can('modems.manage') && me?.resellerId && <Button onClick={() => setAdding(true)}><Plus />Modem ekle</Button>}
      </PageHeader>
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

function ModemDialog({ modem: m, buildingId, onClose }: { modem: Modem | null; buildingId?: string; onClose: () => void }) {
  const { busy, errors, run } = useSubmit(['modems', 'reading', 'flats'])
  const { data } = useBuildings()
  const [f, set] = useState({ imei: m?.imei ?? '', name: m?.name ?? '', buildingId: m?.buildingId ?? buildingId ?? '' })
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

export function BuildingModems({ building }: { building: Building }) {
  const can = useCan()
  const [adding, setAdding] = useState(false)
  return (
    <>
      {can('modems.manage') && <Button className="sm:justify-self-end" onClick={() => setAdding(true)}><Plus />Modem ekle</Button>}
      <ModemList query={`buildingId=${building.id}&pageSize=100`} inBuilding={building.id} empty="Bu binada modem yok. Modem eklenince sayaçlar kendiliğinden okunur." />
      {adding && <ModemDialog modem={null} buildingId={building.id} onClose={() => setAdding(false)} />}
    </>
  )
}

/** Son okumanın özeti; okuma sürerken canlı ilerler ve sayaç listesini yeniler. */
export function ReadingBar({ buildingId }: { buildingId: string }) {
  const can = useCan()
  const qc = useQueryClient()
  const { busy, run } = useSubmit(['reading'])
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
    <div className="grid gap-3 rounded-2xl border bg-card p-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex min-w-0 items-center gap-3">
          <RadioTower className={`size-5 shrink-0 ${open ? 'text-primary motion-safe:animate-pulse' : 'text-muted-foreground'}`} />
          <div className="min-w-0" aria-live="polite">
            <div className="font-medium">{!p ? 'Henüz modemle okuma yapılmadı' : open ? `Okunuyor: ${finished} / ${p.total}` : `Son okuma: ${p.done} / ${p.total} sayaç okundu`}</div>
            {p && <div className="text-sm text-muted-foreground">
              {open ? (p.modemOnline ? (p.currentMeter ? `Sıradaki sayaç ${p.currentMeter}` : 'Sıra bekleniyor') : 'Modem çevrimdışı. Bağlanınca okuma kendiliğinden sürer.') : formatDate(p.startedAt, true)}
              {p.failed > 0 && `, ${p.failed} okunamadı`}{!open && p.cancelled > 0 && `, ${p.cancelled} iptal`}
            </div>}
          </div>
        </div>
        {can('readings.start') && (open
          ? <SubmitButton type="button" variant="outline" busy={busy} onClick={() => run(() => api('DELETE', `buildings/${buildingId}/reading`), undefined, 'Okuma durduruldu.')}><CircleStop />Durdur</SubmitButton>
          : <SubmitButton type="button" busy={busy} onClick={() => run(() => api('POST', `buildings/${buildingId}/reading`, {}), undefined, 'Okuma başladı.')}>Sayaçları oku</SubmitButton>)}
      </div>
      {open && p && (
        <div role="progressbar" aria-label="Okuma ilerlemesi" aria-valuenow={finished} aria-valuemin={0} aria-valuemax={p.total} className="h-2 overflow-hidden rounded-full bg-muted">
          <div className="h-full rounded-full bg-primary transition-[width]" style={{ width: `${(finished / Math.max(p.total, 1)) * 100}%` }} />
        </div>
      )}
    </div>
  )
}
