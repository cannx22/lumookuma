import { useQuery } from '@tanstack/react-query'
import { Gauge, History, MoreHorizontal, Pencil, PencilLine, Plus, Repeat2, Split, Trash2 } from 'lucide-react'
import { useMemo, useState, type ReactNode } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { ConfirmDialog, PageHeader, SearchBox, States } from '@/components/app/common'
import { SelectField, SubmitButton, TextField } from '@/components/app/form'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import { api, flatTypes, meterTypes, options, readingSources, rooms, sharings, type Building, type Flat, type Meter, type MeterType, type Reading, type Sharing } from '@/lib/api'
import { formatDate, formatNumber, inputNumber, sendNumber, useCan, useSubmit } from '@/lib/hooks'
import { BackLink } from './properties'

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
  const { busy, run } = useSubmit(['properties', 'site', 'package'])
  const { data: b, error } = useQuery({ queryKey: ['building', id], queryFn: () => api<Building>('GET', `buildings/${id}`) })
  return (
    <>
      <BackLink to={b?.siteId ? `/siteler/${b.siteId}` : '/binalar'}>{b?.siteName ?? 'Binalar'}</BackLink>
      <States error={error} loading={!b}>
        {b && <>
          <PageHeader title={b.name} description={`${b.flatCount} daire, ${b.meterCount} sayaç`}>
            {can('buildings.delete') && <Button variant="outline" onClick={() => setDeleting(true)}><Trash2 />Sil</Button>}
            {can('buildings.update') && <Button asChild variant="outline"><Link to={`/binalar/${id}/duzenle`}><Pencil />Düzenle</Link></Button>}
          </PageHeader>
          <Flats buildingId={b.id} />
          <ConfirmDialog open={deleting} onClose={() => setDeleting(false)} busy={busy} title="Bina silinsin mi?" confirm="Binayı sil"
            description={<><strong>{b.name}</strong>, {b.flatCount} dairesi ve {b.meterCount} sayacıyla listeden ve okuma sisteminden çıkar. Geçmiş okumalar ve faturalar saklanır.</>}
            onConfirm={() => run(() => api('DELETE', `buildings/${id}`), () => navigate(b.siteId ? `/siteler/${b.siteId}` : '/binalar'), 'Bina silindi.')} />
        </>}
      </States>
    </>
  )
}

export function MeterState({ meter: m }: { meter: Meter }) {
  if (m.isDefective) return <Badge variant="outline" className="border-red-200 bg-red-50 whitespace-normal text-red-800">{m.problem ?? 'Okunamadı'}</Badge>
  if (m.lastIndex === null) return <Badge variant="outline" className="text-muted-foreground">Hiç okunmadı</Badge>
  return <Badge variant="outline" className="border-emerald-200 bg-emerald-50 text-emerald-800">Okundu</Badge>
}

function Flats({ buildingId }: { buildingId: string }) {
  const can = useCan()
  const [search, setSearch] = useState('')
  const [only, setOnly] = useState('')
  const [modal, setModal] = useState<Modal | null>(null)
  const { busy, run } = useSubmit(refresh)
  const { data, error } = useQuery({ queryKey: ['flats', buildingId], queryFn: () => api<Flat[]>('GET', `buildings/${buildingId}/flats`) })
  const close = () => setModal(null)
  const rows = useMemo(() => {
    const t = search.trim().toLocaleLowerCase('tr')
    return data
      ?.map((f) => ({ ...f, meters: f.meters.filter((m) => !only || (only === 'problem' ? m.isDefective || m.lastIndex === null : m.type === only)) }))
      .filter((f) => (!only || f.meters.length > 0) && (!t || [f.number, f.occupantName, f.phone, String(f.subscriberNo), ...f.meters.map((m) => m.number)].some((x) => x?.toLocaleLowerCase('tr').includes(t))))
  }, [data, search, only])
  return (
    <>
      <div className="flex flex-col gap-3 sm:flex-row sm:items-start">
        <SearchBox value={search} onChange={setSearch} placeholder="Daire, sakin veya sayaç no ara" />
        <SelectField label="Sayaçları süz" className="[&>label]:sr-only sm:w-52" value={only} onChange={setOnly} emptyLabel="Tüm sayaçlar" options={[{ value: 'problem', label: 'Yalnız sorunlular' }, ...options(meterTypes)]} />
        {can('flats.create') && <Button className="sm:ml-auto" onClick={() => setModal({ kind: 'flat', flat: null })}><Plus />Daire ekle</Button>}
      </div>
      <States error={error} loading={!rows} empty={rows?.length === 0 && (search || only ? 'Aramanıza uyan daire yok.' : 'Bu binada henüz daire yok.')}>
        <ul className="grid gap-3">
          {rows?.map((f) => (
            <li key={f.id} aria-label={`Daire ${f.number}`} className="overflow-hidden rounded-xl border bg-card">
              <div className="flex items-center gap-3 bg-muted/40 px-4 py-2.5">
                <span className="flex min-w-0 flex-1 flex-wrap items-baseline gap-x-3 gap-y-0.5">
                  <span className="font-semibold">{flatTypes[f.type]} {f.number}</span>
                  <span className="truncate">{f.occupantName}</span>
                  <span className="text-sm text-muted-foreground">{formatNumber(f.floorArea)} m²{f.isIncludedInShared ? '' : ', ortak gidere dahil değil'}</span>
                </span>
                {can('meters.create') && <Button size="sm" variant="ghost" onClick={() => setModal({ kind: 'meter', flat: f, meter: null })}><Plus />Sayaç</Button>}
                {(can('flats.update') || can('flats.delete')) && (
                  <Menu label={`Daire ${f.number} için işlemler`}>
                    {can('flats.update') && <DropdownMenuItem onSelect={() => setModal({ kind: 'flat', flat: f })}><Pencil />Düzenle</DropdownMenuItem>}
                    {can('flats.delete') && <DropdownMenuItem variant="destructive" onSelect={() => setModal({ kind: 'delete-flat', flat: f })}><Trash2 />Sil</DropdownMenuItem>}
                  </Menu>
                )}
              </div>
              {f.meters.map((m) => (
                <div key={m.id} className="grid grid-cols-[1fr_auto] items-center gap-x-3 gap-y-2 border-t px-4 py-2.5 md:grid-cols-[minmax(9rem,1.2fr)_repeat(3,minmax(5rem,1fr))_minmax(9rem,1.3fr)_minmax(6rem,1.2fr)_auto]">
                  <div><div className="font-medium tabular-nums">{m.number}</div><div className="text-sm text-muted-foreground">{meterTypes[m.type]}{m.isExempt && ', muaf'}{m.sharing !== 'none' && `, ${sharings[m.sharing].toLocaleLowerCase('tr')}`}</div></div>
                  <div className="col-span-2 grid grid-cols-3 gap-3 text-sm max-md:order-last md:contents">
                    <Cell label="İlk endeks">{formatNumber(m.firstIndex)}</Cell>
                    <Cell label="Son endeks">{formatNumber(m.lastIndex)}</Cell>
                    <Cell label="Tüketim">{formatNumber(m.usage)}{m.carriedUsage > 0 && <span className="block text-xs text-muted-foreground">{formatNumber(m.carriedUsage)} eski sayaçtan</span>}</Cell>
                  </div>
                  <div className="col-span-2 text-sm text-muted-foreground max-md:order-last md:col-span-1">{m.termLastReadingAt ? formatDate(m.termLastReadingAt, true) : 'Okuma yok'}</div>
                  <div className="max-md:order-last max-md:col-span-2"><MeterState meter={m} /></div>
                  <Menu label={`${m.number} sayacı için işlemler`}>
                    <DropdownMenuItem onSelect={() => setModal({ kind: 'history', flat: f, meter: m })}><History />Okuma geçmişi</DropdownMenuItem>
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
              {f.meters.length === 0 && <p className="border-t px-4 py-3 text-sm text-muted-foreground">Sayaç yok</p>}
            </li>
          ))}
        </ul>
      </States>
      {modal?.kind === 'flat' && <FlatDialog buildingId={buildingId} flat={modal.flat} area={data?.at(-1)?.floorArea} onClose={close} />}
      {modal?.kind === 'meter' && <MeterDialog flat={modal.flat} meter={modal.meter} onClose={close} />}
      {modal?.kind === 'replace' && <ReplaceDialog meter={modal.meter} onClose={close} />}
      {modal?.kind === 'index' && <IndexDialog meter={modal.meter} onClose={close} />}
      {modal?.kind === 'sharing' && <SharingDialog meter={modal.meter} onClose={close} />}
      {modal?.kind === 'history' && <HistoryDialog meter={modal.meter} onClose={close} />}
      <ConfirmDialog open={modal?.kind === 'delete-flat'} onClose={close} busy={busy} title="Daire silinsin mi?" confirm="Daireyi sil"
        description={<><strong>Daire {modal?.kind === 'delete-flat' && modal.flat.number}</strong> ve sayaçları listeden ve okuma sisteminden çıkar. Geçmiş okumalar ve faturalar saklanır.</>}
        onConfirm={() => modal?.kind === 'delete-flat' && run(() => api('DELETE', `flats/${modal.flat.id}`), close, 'Daire silindi.')} />
      <ConfirmDialog open={modal?.kind === 'delete-meter'} onClose={close} busy={busy} title="Sayaç silinsin mi?" confirm="Sayacı sil"
        description={<><strong>{modal?.kind === 'delete-meter' && modal.meter.number}</strong> artık okunmaz ve faturaya girmez. Sayaç yenisiyle değiştiyse silmek yerine "Sayaç değişti" işlemini kullanın; tüketim kaybolmaz.</>}
        onConfirm={() => modal?.kind === 'delete-meter' && run(() => api('DELETE', `meters/${modal.meter.id}`), close, 'Sayaç silindi.')} />
    </>
  )
}

const Cell = ({ label, children }: { label: string; children: ReactNode }) => <div className="tabular-nums"><div className="text-xs text-muted-foreground">{label}</div><div>{children}</div></div>

export function Menu({ label, children }: { label: string; children: ReactNode }) {
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild><Button variant="ghost" size="icon" aria-label={label}><MoreHorizontal /></Button></DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-52">{children}</DropdownMenuContent>
    </DropdownMenu>
  )
}

export function FormDialog({ title, description, busy, submit = 'Kaydet', onClose, onSubmit, children }: { title: string; description?: string; busy: boolean; submit?: string; onClose: () => void; onSubmit: () => void; children: ReactNode }) {
  return (
    <Dialog open onOpenChange={(o) => !o && !busy && onClose()}>
      <DialogContent className="max-h-[90svh] overflow-y-auto sm:max-w-xl">
        <DialogHeader><DialogTitle>{title}</DialogTitle><DialogDescription className={description ? undefined : 'sr-only'}>{description ?? title}</DialogDescription></DialogHeader>
        <form noValidate className="grid gap-4 sm:grid-cols-2" onSubmit={(e) => { e.preventDefault(); onSubmit() }}>
          {children}
          <DialogFooter className="sm:col-span-2">
            <Button type="button" variant="outline" onClick={onClose} disabled={busy}>Vazgeç</Button>
            <SubmitButton busy={busy}>{submit}</SubmitButton>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export function Toggle({ label, hint, checked, onChange }: { label: string; hint?: string; checked: boolean; onChange: (v: boolean) => void }) {
  return (
    <Label className="justify-between gap-4 rounded-lg border p-3 sm:col-span-2">
      <span className="grid gap-1">{label}{hint && <span className="text-sm font-normal text-muted-foreground">{hint}</span>}</span>
      <Switch checked={checked} onCheckedChange={onChange} />
    </Label>
  )
}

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
          <ul className="divide-y text-sm">
            {data?.map((r, i) => (
              <li key={i} className="flex items-baseline justify-between gap-3 py-2">
                <span className="grid"><span>{formatDate(r.at, true)}</span><span className="text-muted-foreground">{readingSources[r.source]}{r.meterNumber !== m.number && `, sayaç ${r.meterNumber}`}{r.flowTemp !== null && `, gidiş ${formatNumber(r.flowTemp)}°, dönüş ${formatNumber(r.returnTemp)}°`}</span></span>
                <span className="font-medium tabular-nums">{formatNumber(r.index)}</span>
              </li>
            ))}
          </ul>
        </States>
      </DialogContent>
    </Dialog>
  )
}
