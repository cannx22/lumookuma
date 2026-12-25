import { useQuery } from '@tanstack/react-query'
import { Gauge, History, LocateFixed, Pencil, PencilLine, Plus, RadioTower, Repeat2, Split, Trash2 } from 'lucide-react'
import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { BackLink, ConfirmDialog, FormBar, MeterMark, PageHeader, Register, SearchBox, States, Status } from '@/components/app/common'
import { FormDialog, Menu, Toggle } from '@/components/app/dialogs'
import { SelectField, SubmitButton, TextField } from '@/components/app/form'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Label } from '@/components/ui/label'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { DropdownMenuItem, DropdownMenuSeparator } from '@/components/ui/dropdown-menu'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { api, flatTypes, meterTypes, options, readingSources, rooms, sharings, type Building, type Flat, type Meter, type MeterType, type Reading, type ReadingProgress, type Sharing } from '@/lib/api'
import { formatDate, formatNumber, inputNumber, sendNumber, useAgo, useCan, useReading, useSubmit } from '@/lib/hooks'
import { BuildingModem, ReadingBar } from './modems'
import { BuildingCosts } from './costs'
import { DeleteBuildingDialog } from './properties'
import { ExcelMenu } from './sheets'
import { OwnerTerms } from './terms'

type Modal =
  | { kind: 'flat'; flat: Flat | null }
  | { kind: 'delete-flat'; flat: Flat }
  | { kind: 'meter'; flat: Flat; meter: Meter | null }
  | { kind: 'replace' | 'index' | 'sharing' | 'history' | 'delete-meter'; flat: Flat; meter: Meter }

const refresh = ['flats', 'building', 'properties', 'site', 'package']

export function BuildingPage() {
  const { id } = useParams()
  const can = useCan()
  const navigate = useNavigate()
  const [deleting, setDeleting] = useState(false)
  const [query, setQuery] = useSearchParams()
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set())
  const { data: b, error } = useQuery({ queryKey: ['building', id], queryFn: () => api<Building>('GET', `buildings/${id}`) })
  return (
    <>
      <BackLink to={b?.siteId ? `/siteler/${b.siteId}` : '/binalar'}>{b?.siteName ?? 'Binalar'}</BackLink>
      <States error={error} loading={!b}>
        {b && <>
          <PageHeader title={b.name} description={`${b.flatCount} daire, ${b.meterCount} sayaç`}>
            {can('buildings.update') && <Button asChild variant="outline"><Link to={`/binalar/${id}/duzenle`}><Pencil />Düzenle</Link></Button>}
            <ExcelMenu path={`buildings/${b.id}`} />
            {can('buildings.delete') && <Menu label="Bina işlemleri"><DropdownMenuItem variant="destructive" onSelect={() => setDeleting(true)}><Trash2 />Binayı sil</DropdownMenuItem></Menu>}
          </PageHeader>
          <div className={`grid divide-y rounded-xl border lg:divide-x lg:divide-y-0 ${can('modems.view') ? 'lg:grid-cols-[1.4fr_1fr]' : ''}`}>
            <ReadingBar buildingId={b.id} selected={[...selected]} onRead={() => setSelected(new Set())} />
            {can('modems.view') && <BuildingModem building={b} />}
          </div>
          <Tabs value={['donemler', 'giderler'].includes(query.get('sekme') ?? '') ? query.get('sekme')! : 'daireler'} onValueChange={(sekme) => setQuery(sekme === 'daireler' ? {} : { sekme }, { replace: true })} className="gap-5">
            <TabsList>
              <TabsTrigger value="daireler">Daireler</TabsTrigger>
              {can('terms.view') && <TabsTrigger value="donemler">Dönemler</TabsTrigger>}
              {can('terms.view') && <TabsTrigger value="giderler">Giderler</TabsTrigger>}
            </TabsList>
            <TabsContent value="daireler" className="grid gap-5"><Flats buildingId={b.id} selected={selected} onSelect={setSelected} /></TabsContent>
            <TabsContent value="donemler" className="grid gap-5"><OwnerTerms buildingId={b.id} /></TabsContent>
            <TabsContent value="giderler" className="grid gap-5"><BuildingCosts buildingId={b.id} /></TabsContent>
          </Tabs>
          {deleting && <DeleteBuildingDialog building={b} onClose={() => setDeleting(false)} onDone={() => navigate(b.siteId ? `/siteler/${b.siteId}` : '/binalar')} />}
        </>}
      </States>
    </>
  )
}

export function MeterState({ meter: m }: { meter: Meter }) {
  if (m.isDefective) return <Status tone="bad">{m.problem ?? 'Okunamadı'}</Status>
  if (m.problem) return <Status tone="warn">{m.problem}</Status>
  if (m.lastIndex === null) return <Status tone="idle">Hiç okunmadı</Status>
  return <Status tone="ok">Okundu</Status>
}

const ledger = 'xl:grid-cols-[10.5rem_1fr] xl:gap-x-4'
const meterGrid = 'xl:grid xl:grid-cols-[1.25rem_minmax(7.5rem,1.2fr)_7.25rem_7.25rem_5rem_5.5rem_minmax(6.5rem,1fr)_auto] xl:gap-x-3'

/** Sonucu yeni gelen sayacın dairesi kısa süre yeşil (okundu) veya kırmızı (okunamadı) yanıp eski rengine döner. */
function useFlash(p: ReadingProgress | null | undefined) {
  const seen = useRef<Set<string> | null>(null)
  useEffect(() => {
    if (p === undefined) return
    const recent = p?.recent ?? []
    // Sayfa açılmadan önce bitmiş okumalar yanmaz.
    const fresh = seen.current ? recent.filter((r) => !seen.current!.has(r.meterId + r.at)) : []
    seen.current = new Set(recent.map((r) => r.meterId + r.at))
    for (const r of fresh) {
      const row = document.querySelector(`[data-meter="${r.meterId}"]`)
      const color = `var(--flash-${r.ok ? 'ok' : 'bad'})`
      const glow = (el: Element | null | undefined, backgroundColor: string) => el?.animate([{ backgroundColor, offset: 0 }, { backgroundColor, offset: 0.5 }], { duration: 3_000, easing: 'ease-out', id: r.ok ? 'okundu' : 'okunamadi' })
      glow(row?.closest('li'), `color-mix(in oklab, ${color} 55%, var(--card))`)
      glow(row, color)
    }
  }, [p])
}

/** Okuma sürerken sağ altta durur; açıkken ekran sıradaki sayaca kendiliğinden kayar, elle kaydırınca bırakır. */
function FollowButton({ progress: p, raised, onStart }: { progress: ReadingProgress; raised: boolean; onStart: () => void }) {
  const [batch, setBatch] = useState<string | null>(null)
  const on = batch === p.batchId
  const current = p.currentMeterId
  useEffect(() => {
    if (!on || !current) return
    const calm = window.matchMedia('(prefers-reduced-motion: reduce)').matches
    // Süzgeç yeni kalktıysa satır bir sonraki çizimde gelir.
    const frame = requestAnimationFrame(() => document.querySelector(`[data-meter="${current}"]`)?.scrollIntoView({ block: 'center', behavior: calm ? 'auto' : 'smooth' }))
    return () => cancelAnimationFrame(frame)
  }, [on, current])
  useEffect(() => {
    if (!on) return
    const stop = () => setBatch(null)
    window.addEventListener('wheel', stop, { passive: true })
    window.addEventListener('touchmove', stop, { passive: true })
    return () => { window.removeEventListener('wheel', stop); window.removeEventListener('touchmove', stop) }
  }, [on])
  return (
    <Button size="lg" variant={on ? 'default' : 'outline'} aria-pressed={on} onClick={() => { if (!on) onStart(); setBatch(on ? null : p.batchId) }}
      className={`fixed right-4 z-20 h-11 rounded-full px-5 shadow-lg sm:right-8 dark:bg-popover dark:aria-pressed:bg-primary ${raised ? 'bottom-20' : 'bottom-5'}`}>
      <LocateFixed className={on ? 'motion-safe:animate-pulse' : ''} />{on ? 'Takip ediliyor' : 'Takip et'}<span className="tabular-nums opacity-75">{p.done + p.failed + p.cancelled} / {p.total}</span>
    </Button>
  )
}

function Flats({ buildingId, selected, onSelect }: { buildingId: string; selected: ReadonlySet<string>; onSelect: (ids: ReadonlySet<string>) => void }) {
  const can = useCan()
  const [search, setSearch] = useState('')
  const [only, setOnly] = useState('')
  const [modal, setModal] = useState<Modal | null>(null)
  const { busy, run } = useSubmit(refresh)
  const read = useSubmit(['reading'])
  const { data, error } = useQuery({ queryKey: ['flats', buildingId], queryFn: () => api<Flat[]>('GET', `buildings/${buildingId}/flats`) })
  const { data: progress } = useReading(buildingId)
  useFlash(progress)
  const reading = progress?.open ? progress.currentMeterId : null
  const close = () => setModal(null)
  const rows = useMemo(() => {
    const t = search.trim().toLocaleLowerCase('tr')
    return data
      ?.map((f) => ({ ...f, meters: f.meters.filter((m) => !only || (only === 'problem' ? m.isDefective || !!m.problem || m.lastIndex === null : m.type === only)) }))
      .filter((f) => (!only || f.meters.length > 0) && (!t || [f.number, f.occupantName, f.phone, String(f.subscriberNo), ...f.meters.map((m) => m.number)].some((x) => x?.toLocaleLowerCase('tr').includes(t))))
  }, [data, search, only])
  const start = (body: object, done?: () => void) => read.run(() => api('POST', `buildings/${buildingId}/reading`, body), done, 'Okuma sırasına alındı.')
  // Yalnız modemle okunan sayaçlar seçilir; "tümünü seç" o an listede görünenleri kapsar.
  const selectable = can('readings.start') ? (rows ?? []).flatMap((f) => f.meters).filter((m) => m.method === 'modem').map((m) => m.id) : []
  const chosen = selectable.filter((id) => selected.has(id)).length
  const toggle = (ids: string[], on: boolean) => { const next = new Set(selected); for (const id of ids) if (on) next.add(id); else next.delete(id); onSelect(next) }
  const all = selectable.length > 0 && <Checkbox aria-label="Listedeki tüm sayaçları seç" checked={chosen === 0 ? false : chosen === selectable.length ? true : 'indeterminate'} onCheckedChange={() => toggle(selectable, chosen < selectable.length)} />
  return (
    <>
      <div className="flex flex-wrap gap-3 sm:items-start">
        <SearchBox value={search} onChange={setSearch} placeholder="Daire, sakin veya sayaç no ara" />
        <SelectField label="Sayaçları süz" className="min-w-0 flex-1 [&>label]:sr-only sm:w-52 sm:flex-none" value={only} onChange={setOnly} emptyLabel="Tüm sayaçlar" options={[{ value: 'problem', label: 'Yalnız sorunlular' }, ...options(meterTypes)]} />
        {can('flats.create') && <Button variant="outline" className="h-10 sm:ml-auto" onClick={() => setModal({ kind: 'flat', flat: null })}><Plus />Daire ekle</Button>}
      </div>
      <States error={error} loading={!rows} empty={rows?.length === 0 && (search || only ? 'Aramanıza uyan daire yok.' : 'Bu binada henüz daire yok.')}>
        <div className="overflow-hidden rounded-xl border bg-card">
          <div className={`hidden border-b bg-muted/70 px-5 py-2 text-xs font-medium text-muted-foreground xl:grid ${ledger}`}>
            <span>Daire</span>
            <span className={meterGrid}><span>{all}</span><span>Sayaç no</span><span className="text-right">İlk okuma</span><span className="text-right">Son okuma</span><span className="text-right">Giriş / çıkış</span><span className="text-right">Tüketim</span><span>Durum</span><span className="w-9" /></span>
          </div>
          {all && <Label className="border-b bg-muted/70 px-4 py-2.5 font-normal xl:hidden">{all}Tümünü seç</Label>}
          <ul className="striped divide-y">
            {rows?.map((f) => (
              <li key={f.id} aria-label={`Daire ${f.number}`} className={`xl:grid xl:px-5 ${ledger}`}>
                <div className="flex items-start gap-1 max-xl:bg-muted/50 max-xl:px-4 max-xl:py-2 xl:py-3">
                  <div className="min-w-0 flex-1 max-xl:py-1.5">
                    <div className="font-semibold">{flatTypes[f.type]} {f.number}</div>
                    {f.occupantName && <div className="truncate" title={f.occupantName}>{f.occupantName}</div>}
                    <div className="text-sm text-muted-foreground">{formatNumber(f.floorArea)} m²{f.isIncludedInShared ? '' : ', ortak gidere dahil değil'}</div>
                  </div>
                  {(can('meters.create') || can('flats.update') || can('flats.delete')) && (
                    <Menu label={`Daire ${f.number} için işlemler`}>
                      {can('meters.create') && <DropdownMenuItem onSelect={() => setModal({ kind: 'meter', flat: f, meter: null })}><Plus />Sayaç ekle</DropdownMenuItem>}
                      {can('flats.update') && <DropdownMenuItem onSelect={() => setModal({ kind: 'flat', flat: f })}><Pencil />Düzenle</DropdownMenuItem>}
                      {can('flats.delete') && <DropdownMenuItem variant="destructive" onSelect={() => setModal({ kind: 'delete-flat', flat: f })}><Trash2 />Sil</DropdownMenuItem>}
                    </Menu>
                  )}
                </div>
                <div className="divide-y divide-border/60">
                  {f.meters.map((m) => (
                    <div key={m.id} data-meter={m.id} data-selected={selected.has(m.id) || undefined} data-reading={reading === m.id || undefined} className={`items-center py-2.5 data-selected:bg-accent/60 data-reading:bg-accent data-reading:shadow-[inset_3px_0_0_var(--primary)] xl:-mr-5 xl:-ml-3 xl:pr-5 xl:pl-3 max-xl:grid max-xl:grid-cols-[auto_1fr_auto] max-xl:gap-x-3 max-xl:gap-y-2 max-xl:px-4 ${meterGrid}`}>
                      <span className="flex">{can('readings.start') && m.method === 'modem' && <Checkbox className="relative after:absolute after:-inset-3" aria-label={`${m.number} sayacını seç`} checked={selected.has(m.id)} onCheckedChange={(on) => toggle([m.id], on === true)} />}</span>
                      <div className="flex min-w-0 gap-2.5"><span className="mt-1"><MeterMark type={m.type} /></span><div className="min-w-0"><div className="font-medium break-all tabular-nums">{m.number}</div><div className="text-sm text-muted-foreground">{meterTypes[m.type]}{m.isExempt && ', muaf'}{m.sharing !== 'none' && `, ${sharings[m.sharing].toLocaleLowerCase('tr')}`}</div></div></div>
                      <div className="col-span-3 grid grid-cols-2 gap-3 max-xl:order-last sm:grid-cols-4 xl:contents">
                        <Cell label="İlk okuma"><Register value={m.firstIndex} /><When at={m.termFirstReadingAt} /></Cell>
                        <Cell label="Son okuma"><Register value={m.lastIndex} className="font-medium" /><When at={m.termLastReadingAt} /><Ago at={m.termLastReadingAt} /></Cell>
                        <Cell label="Giriş / çıkış">{m.flowTemp === null && m.returnTemp === null ? <span className="text-muted-foreground">—</span> : <><span className="block tabular-nums">{degrees(m.flowTemp)}</span><span className="block text-muted-foreground tabular-nums">{degrees(m.returnTemp)}</span></>}</Cell>
                        <Cell label="Tüketim"><Register value={m.usage} className="font-medium" />{m.usage !== null && <span className="text-xs text-muted-foreground"> {units[m.type]}</span>}{m.carriedUsage > 0 && <span className="block text-xs text-muted-foreground">{formatNumber(m.carriedUsage)} eski sayaçtan</span>}</Cell>
                      </div>
                      <div className="max-xl:order-last max-xl:col-span-3">{reading === m.id ? <Status tone="idle" className="bg-primary text-primary-foreground motion-safe:animate-pulse">Okunuyor</Status> : <MeterState meter={m} />}</div>
                      <Menu label={`${m.number} sayacı için işlemler`}>
                        <DropdownMenuItem onSelect={() => setModal({ kind: 'history', flat: f, meter: m })}><History />Okuma geçmişi</DropdownMenuItem>
                        {can('readings.start') && m.method === 'modem' && <DropdownMenuItem onSelect={() => start({ meterId: m.id })}><RadioTower />Şimdi oku</DropdownMenuItem>}
                        {can('meters.set-index') && <DropdownMenuItem onSelect={() => setModal({ kind: 'index', flat: f, meter: m })}><Gauge />Endeks gir</DropdownMenuItem>}
                        {can('meters.update') && <>
                          {m.type === 'calorimeter' && <DropdownMenuItem onSelect={() => setModal({ kind: 'sharing', flat: f, meter: m })}><Split />Paylaşım tipi</DropdownMenuItem>}
                          <DropdownMenuSeparator />
                          <DropdownMenuItem onSelect={() => setModal({ kind: 'meter', flat: f, meter: m })}><PencilLine />Bilgileri düzelt</DropdownMenuItem>
                          <DropdownMenuItem onSelect={() => setModal({ kind: 'replace', flat: f, meter: m })}><Repeat2 />Sayaç değişti</DropdownMenuItem>
                        </>}
                        {can('meters.delete') && <DropdownMenuItem variant="destructive" onSelect={() => setModal({ kind: 'delete-meter', flat: f, meter: m })}><Trash2 />Sil</DropdownMenuItem>}
                      </Menu>
                    </div>
                  ))}
                  {f.meters.length === 0 && <div className="flex h-full items-center px-4 py-3 text-sm text-muted-foreground xl:px-0">{can('meters.create') && !only && !search
                    ? <Button size="sm" variant="ghost" className="-ml-3 text-primary" aria-label={`Daire ${f.number} için sayaç ekle`} onClick={() => setModal({ kind: 'meter', flat: f, meter: null })}><Plus />Sayaç ekle</Button> : 'Sayaç yok'}</div>}
                </div>
              </li>
            ))}
          </ul>
        </div>
      </States>
      {!!progress?.open && <FollowButton progress={progress} raised={selected.size > 0} onStart={() => { setSearch(''); setOnly('') }} />}
      {selected.size > 0 && (
        <FormBar>
          <span className="mr-auto self-center font-medium" role="status">{selected.size} sayaç seçildi</span>
          <Button type="button" variant="outline" onClick={() => onSelect(new Set())}>Seçimi kaldır</Button>
          <SubmitButton type="button" busy={read.busy} onClick={() => start({ meterIds: [...selected] }, () => onSelect(new Set()))}><RadioTower />Seçilenleri oku</SubmitButton>
        </FormBar>
      )}
      {modal?.kind === 'flat' && <FlatDialog buildingId={buildingId} flat={modal.flat} area={data?.at(-1)?.floorArea} onClose={close} />}
      {modal?.kind === 'meter' && <MeterDialog flat={modal.flat} meter={modal.meter} onClose={close} />}
      {modal?.kind === 'replace' && <ReplaceDialog meter={modal.meter} onClose={close} />}
      {modal?.kind === 'index' && <IndexDialog meter={modal.meter} onClose={close} />}
      {modal?.kind === 'sharing' && <SharingDialog meter={modal.meter} onClose={close} />}
      {modal?.kind === 'history' && <HistoryDialog meter={modal.meter} onClose={close} />}
      <ConfirmDialog open={modal?.kind === 'delete-flat'} onClose={close} busy={busy} title="Daire silinsin mi?" confirm="Daireyi sil"
        description={<><strong>Daire {modal?.kind === 'delete-flat' && modal.flat.number}</strong> ve sayaçları listeden ve okuma sisteminden çıkar. Geçmiş okumalar ve faturalar saklanır.</>}
        onConfirm={() => modal?.kind === 'delete-flat' && run(() => api('DELETE', `flats/${modal.flat.id}`), () => { toggle(modal.flat.meters.map((m) => m.id), false); close() }, 'Daire silindi.')} />
      <ConfirmDialog open={modal?.kind === 'delete-meter'} onClose={close} busy={busy} title="Sayaç silinsin mi?" confirm="Sayacı sil"
        description={<><strong>{modal?.kind === 'delete-meter' && modal.meter.number}</strong> artık okunmaz ve faturaya girmez. Sayaç yenisiyle değiştiyse silmek yerine "Sayaç değişti" işlemini kullanın; tüketim kaybolmaz.</>}
        onConfirm={() => modal?.kind === 'delete-meter' && run(() => api('DELETE', `meters/${modal.meter.id}`), () => { toggle([modal.meter.id], false); close() }, 'Sayaç silindi.')} />
    </>
  )
}

const units: Record<MeterType, string> = { calorimeter: 'kWh', heatShare: '', hotWater: 'm³', coldWater: 'm³', electric: 'kWh' }
const degrees = (v: number | null) => (v === null ? '—' : `${formatNumber(v)} °C`)
const When = ({ at }: { at: string | null }) => <span className="block text-xs text-muted-foreground tabular-nums">{at ? formatDate(at, true) : 'Okunmadı'}</span>
function Ago({ at }: { at: string | null }) {
  const text = useAgo(at)
  return text && <span className="block text-xs font-medium text-muted-foreground">{text}</span>
}
const Cell = ({ label, children }: { label: string; children: ReactNode }) => <div className="xl:text-right"><div className="text-xs text-muted-foreground xl:hidden">{label}</div>{children}</div>

function FlatDialog({ buildingId, flat, area, onClose }: { buildingId: string; flat: Flat | null; area?: number; onClose: () => void }) {
  const { busy, errors, run } = useSubmit(refresh)
  const [f, set] = useState({
    number: flat?.number ?? '', type: (flat?.type ?? 'flat') as string, floorArea: inputNumber(flat?.floorArea ?? area ?? 100), floor: inputNumber(flat?.floor), facade: flat?.facade ?? '', occupantName: flat?.occupantName ?? '',
    phone: flat?.phone ?? '', email: flat?.email ?? '', phoneConsent: flat?.phoneConsent ?? false, emailConsent: flat?.emailConsent ?? false, isManager: flat?.isManager ?? false,
    isIncludedInShared: flat?.isIncludedInShared ?? true, isServiceFeeExempt: flat?.isServiceFeeExempt ?? false,
  })
  const text = (key: keyof typeof f, label: string, extra: object = {}) => <TextField label={label} value={f[key] as string} onChange={(v) => set({ ...f, [key]: v })} error={errors[key]} {...extra} />
  const toggle = (key: keyof typeof f, label: string, hint?: string) => <Toggle label={label} hint={hint} checked={f[key] as boolean} onChange={(v) => set({ ...f, [key]: v })} />
  return (
    <FormDialog title={flat ? `Daire ${flat.number}` : 'Daire ekle'} description={flat ? `Abone no ${flat.subscriberNo}` : undefined} busy={busy} onClose={onClose} onSubmit={() => {
      const body = { ...f, floorArea: sendNumber(f.floorArea) ?? 0, floor: f.floor.trim() ? Math.trunc(Number(f.floor)) || 0 : null }
      run(() => (flat ? api('PUT', `flats/${flat.id}`, body) : api('POST', `buildings/${buildingId}/flats`, body)), onClose, 'Daire kaydedildi.')
    }}>
      {text('number', 'Daire no')}
      <SelectField label="Tip" value={f.type} onChange={(type) => set({ ...f, type })} options={options(flatTypes)} error={errors.type} />
      {text('floorArea', 'Alan (m²)', { inputMode: 'decimal' })}
      {text('floor', 'Kat', { optional: true, inputMode: 'numeric' })}
      {text('occupantName', 'Oturan kişi', { optional: true, className: 'sm:col-span-2' })}
      {text('phone', 'Telefon', { optional: true, type: 'tel' })}
      {text('email', 'E-posta', { optional: true, type: 'email' })}
      {text('facade', 'Cephe', { optional: true, className: 'sm:col-span-2' })}
      {toggle('isIncludedInShared', 'Ortak gidere dahil', 'Kapalıysa ortak giderden pay almaz ve muafiyetleri uygulanmaz.')}
      {toggle('isServiceFeeExempt', 'Hizmet bedelinden muaf')}
      {toggle('isManager', 'Bina yöneticisi')}
      {toggle('phoneConsent', 'Telefonla iletişim izni var (KVKK)')}
      {toggle('emailConsent', 'E-postayla iletişim izni var (KVKK)')}
    </FormDialog>
  )
}

function MeterDialog({ flat, meter: m, onClose }: { flat: Flat; meter: Meter | null; onClose: () => void }) {
  const { busy, errors, run } = useSubmit(refresh)
  const missing = (['calorimeter', 'hotWater', 'coldWater'] as MeterType[]).find((t) => !flat.meters.some((x) => x.type === t)) ?? 'calorimeter'
  const [f, set] = useState({ number: m?.number ?? '', type: (m?.type ?? missing) as string, method: (m?.method ?? 'modem') as string, room: m?.room ?? '', installedOn: m?.installedOn ?? '', firstIndex: '', lastIndex: '', isExempt: m?.isExempt ?? false, exemptAmount: inputNumber(m?.exemptAmount) })
  return (
    <FormDialog title={m ? 'Sayaç bilgilerini düzelt' : 'Sayaç ekle'} description={m ? 'Numara yanlış yazıldıysa buradan düzeltin; okuma yeni numarayla sürer. Sayacın kendisi değiştiyse "Sayaç değişti" işlemini kullanın.' : `Daire ${flat.number}`} busy={busy} onClose={onClose} onSubmit={() => {
      const body = { ...f, room: f.room || null, installedOn: f.installedOn || null, firstIndex: m ? null : sendNumber(f.firstIndex), lastIndex: m ? null : sendNumber(f.lastIndex), exemptAmount: sendNumber(f.exemptAmount) }
      run(() => (m ? api('PUT', `meters/${m.id}`, body) : api('POST', `flats/${flat.id}/meters`, body)), onClose, 'Sayaç kaydedildi.')
    }}>
      <TextField label="Sayaç no" value={f.number} onChange={(number) => set({ ...f, number })} error={errors.number} />
      <SelectField label="Tip" value={f.type} onChange={(type) => set({ ...f, type })} options={options(meterTypes)} error={errors.type} />
      <SelectField label="Okuma şekli" value={f.method} onChange={(method) => set({ ...f, method })} options={[{ value: 'modem', label: 'Modemle' }, { value: 'manual', label: 'Elle' }]} error={errors.method} />
      <SelectField label="Oda" optional value={f.room} onChange={(room) => set({ ...f, room })} options={options(rooms)} emptyLabel="Seçilmedi" error={errors.room} />
      {!m && <>
        <TextField label="İlk endeks" optional inputMode="decimal" value={f.firstIndex} onChange={(firstIndex) => set({ ...f, firstIndex })} error={errors.firstIndex} hint="Boşsa ilk okuma ilk endeks olur." />
        <TextField label="Son endeks" optional inputMode="decimal" value={f.lastIndex} onChange={(lastIndex) => set({ ...f, lastIndex })} error={errors.lastIndex} />
      </>}
      <TextField label="Montaj tarihi" optional type="date" className="sm:col-span-2" value={f.installedOn} onChange={(installedOn) => set({ ...f, installedOn })} error={errors.installedOn} />
      <Toggle label="Muaf" hint="Tutarı ortak gidere dahil diğer dairelere dağıtılır." checked={f.isExempt} onChange={(isExempt) => set({ ...f, isExempt })} />
      {f.isExempt && <TextField label="Muafiyet üst sınırı (TL)" optional inputMode="decimal" className="sm:col-span-2" value={f.exemptAmount} onChange={(exemptAmount) => set({ ...f, exemptAmount })} error={errors.exemptAmount} hint="Boşsa tamamı muaftır." />}
    </FormDialog>
  )
}

function ReplaceDialog({ meter: m, onClose }: { meter: Meter; onClose: () => void }) {
  const { busy, errors, run } = useSubmit(refresh)
  const [f, set] = useState({ newNumber: '', oldLastIndex: inputNumber(m.lastIndex), newFirstIndex: '0' })
  return (
    <FormDialog title="Sayaç değişti" description={`${m.number} sökülür, yerine yeni sayaç geçer. Bu dönemde ikisinin tüketimi toplanır.`} busy={busy} submit="Değişikliği kaydet" onClose={onClose}
      onSubmit={() => run(() => api('POST', `meters/${m.id}/replace`, { newNumber: f.newNumber, oldLastIndex: sendNumber(f.oldLastIndex), newFirstIndex: sendNumber(f.newFirstIndex) }), onClose, 'Sayaç değişikliği kaydedildi.')}>
      <TextField label="Eski sayacın sökülürkenki endeksi" className="sm:col-span-2" inputMode="decimal" value={f.oldLastIndex} onChange={(oldLastIndex) => set({ ...f, oldLastIndex })} error={errors.oldLastIndex} />
      <TextField label="Yeni sayaç no" value={f.newNumber} onChange={(newNumber) => set({ ...f, newNumber })} error={errors.newNumber} />
      <TextField label="Yeni sayacın ilk endeksi" inputMode="decimal" value={f.newFirstIndex} onChange={(newFirstIndex) => set({ ...f, newFirstIndex })} error={errors.newFirstIndex} />
    </FormDialog>
  )
}

function IndexDialog({ meter: m, onClose }: { meter: Meter; onClose: () => void }) {
  const { busy, errors, run } = useSubmit(refresh)
  const [f, set] = useState({ firstIndex: inputNumber(m.firstIndex), index: '' })
  return (
    <FormDialog title="Endeks gir" description={`${m.number}, ${meterTypes[m.type].toLocaleLowerCase('tr')}. Son endeks: ${formatNumber(m.lastIndex)}`} busy={busy} onClose={onClose}
      onSubmit={() => run(() => api('PUT', `meters/${m.id}/index`, { firstIndex: sendNumber(f.firstIndex), index: sendNumber(f.index) }), onClose, 'Endeks kaydedildi.')}>
      <TextField label="Dönemin ilk endeksi" inputMode="decimal" value={f.firstIndex} onChange={(firstIndex) => set({ ...f, firstIndex })} error={errors.firstIndex} />
      <TextField label="Yeni son endeks" inputMode="decimal" autoFocus value={f.index} onChange={(index) => set({ ...f, index })} error={errors.index} />
    </FormDialog>
  )
}

function SharingDialog({ meter: m, onClose }: { meter: Meter; onClose: () => void }) {
  const { busy, errors, run } = useSubmit(refresh)
  const [f, set] = useState({ sharing: m.sharing as string, manipulationRate: inputNumber(m.manipulationRate), isPersistent: m.sharingIsPersistent })
  return (
    <FormDialog title="Paylaşım tipi" description="Okunamayan veya hatalı okuyan kalorimetrenin nasıl faturalanacağını belirler." busy={busy} onClose={onClose}
      onSubmit={() => run(() => api('PUT', `meters/${m.id}/sharing`, { sharing: f.sharing as Sharing, manipulationRate: sendNumber(f.manipulationRate), isPersistent: f.isPersistent }), onClose, 'Paylaşım tipi kaydedildi.')}>
      <SelectField label="Faturalanacak değer" value={f.sharing} onChange={(sharing) => set({ ...f, sharing })} options={options(sharings)} error={errors.sharing} />
      <TextField label="Sayaca özel en az pay (%)" optional inputMode="numeric" value={f.manipulationRate} onChange={(manipulationRate) => set({ ...f, manipulationRate })} error={errors.manipulationRate} hint="Boşsa binanın oranı geçerlidir." />
      <Toggle label="Sonraki dönemlerde de geçerli" hint="Kapalıysa dönem onaylanınca kendi okumasına döner." checked={f.isPersistent} onChange={(isPersistent) => set({ ...f, isPersistent })} />
    </FormDialog>
  )
}

function HistoryDialog({ meter: m, onClose }: { meter: Meter; onClose: () => void }) {
  const { data, error } = useQuery({ queryKey: ['readings', m.id], queryFn: () => api<Reading[]>('GET', `meters/${m.id}/readings`) })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="max-h-[90svh] overflow-y-auto sm:max-w-xl">
        <DialogHeader><DialogTitle>Okuma geçmişi</DialogTitle><DialogDescription>{m.number}, {meterTypes[m.type].toLocaleLowerCase('tr')}</DialogDescription></DialogHeader>
        <States error={error} loading={!data} empty={data?.length === 0 && 'Henüz okuma yok.'}>
          <ul className="striped -mx-2 divide-y text-sm">
            {data?.map((r, i) => (
              <li key={i} className="flex items-baseline justify-between gap-3 px-2 py-2">
                <span className="grid"><span>{formatDate(r.at, true)}</span><span className="text-muted-foreground">{readingSources[r.source]}{r.meterNumber !== m.number && `, sayaç ${r.meterNumber}`}{r.flowTemp !== null && `, gidiş ${formatNumber(r.flowTemp)}°, dönüş ${formatNumber(r.returnTemp)}°`}</span></span>
                <Register value={r.index} className="font-medium" />
              </li>
            ))}
          </ul>
        </States>
      </DialogContent>
    </Dialog>
  )
}
