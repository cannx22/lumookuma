import { useQuery } from '@tanstack/react-query'
import { Check, ChevronDown, Download, FileSpreadsheet, FileText, List, Plus, Receipt, Trash2, TriangleAlert, Undo2 } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { BackLink, ConfirmDialog, DataList, PageHeader, Pager, SearchBox, Section, States } from '@/components/app/common'
import { FormDialog, Menu } from '@/components/app/dialogs'
import { SelectField, SubmitButton, TextField } from '@/components/app/form'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Label } from '@/components/ui/label'
import { api, download, flatTypes, meterTypes, termTypes, type Invoice, type Paged, type Term, type TermDraft, type TermListItem, type TermType } from '@/lib/api'
import { formatDate, formatMoney, formatNumber, inputNumber, sendNumber, useCan, useDebounced, useSubmit } from '@/lib/hooks'

const refresh = ['terms', 'term', 'draft', 'flats', 'costs', 'building']
type Owner = { buildingId?: string; siteId?: string }
const ownerQuery = (o: Owner) => (o.siteId ? `siteId=${o.siteId}` : `buildingId=${o.buildingId}`)

export function TermState({ approved }: { approved: boolean }) {
  return approved
    ? <Badge variant="outline" className="border-emerald-200 bg-emerald-50 text-emerald-800">Onaylı</Badge>
    : <Badge variant="outline" className="border-amber-300 bg-amber-50 text-amber-900">Onay bekliyor</Badge>
}

const files = [
  { kind: 'a5', label: 'Faturalar (A5)', icon: FileText },
  { kind: 'termal', label: 'Fişler (80 mm)', icon: Receipt },
  { kind: 'liste', label: 'Tüketim listesi (PDF)', icon: List },
  { kind: 'excel', label: 'Döküm (Excel)', icon: FileSpreadsheet },
]
function FileItems({ ids }: { ids: string[] }) {
  const { run } = useSubmit()
  return files.map((f) => <DropdownMenuItem key={f.kind} onSelect={() => run(() => download(`terms/file?ids=${ids.join(',')}&kind=${f.kind}`))}><f.icon />{f.label}</DropdownMenuItem>)
}

type Action = { kind: 'approve' | 'revert' | 'delete'; ids: string[]; name: string }
const actionTexts = {
  approve: { title: 'Dönem onaylansın mı?', confirm: 'Onayla', done: 'Dönem onaylandı.', text: 'Son endeksler yeni dönemin ilk endeksi olur. Tekrarlanmayan ek giderler kapanır.' },
  revert: { title: 'Onay geri alınsın mı?', confirm: 'Onayı geri al', done: 'Dönemin onayı geri alındı.', text: 'Endeksler, paylaşım tipleri ve ek giderler dönemden önceki haline döner.' },
  delete: { title: 'Dönem silinsin mi?', confirm: 'Dönemi sil', done: 'Dönem silindi.', text: 'Dönemin faturaları kaldırılır. Okumalar ve endeksler değişmez, dönemi yeniden oluşturabilirsiniz.' },
}
function ActionDialog({ action, onClose, onDone }: { action: Action | null; onClose: () => void; onDone?: (kind: Action['kind']) => void }) {
  const { busy, run } = useSubmit(refresh)
  const t = actionTexts[action?.kind ?? 'approve']
  return (
    <ConfirmDialog open={!!action} onClose={onClose} busy={busy} title={t.title} confirm={t.confirm}
      description={<><strong>{action?.name}</strong>{action && action.ids.length > 1 ? `, ${action.ids.length} blok` : ''}. {t.text}</>}
      onConfirm={() => action && run(() => api('POST', `terms/${action.kind}`, { ids: action.ids }), () => { onClose(); onDone?.(action.kind) }, t.done)} />
  )
}

function groupTerms(items: TermListItem[], bySite: boolean) {
  const map = new Map<string, TermListItem[]>()
  for (const t of items) {
    const key = (bySite && t.groupId) || t.id
    map.set(key, [...(map.get(key) ?? []), t])
  }
  return [...map.values()]
}

/** Binanın veya sitenin dönemleri. Sitede birlikte oluşturulan bloklar tek başlık altındadır ve birlikte onaylanır. */
export function OwnerTerms(owner: Owner) {
  const can = useCan()
  const [page, setPage] = useState(1)
  const [action, setAction] = useState<Action | null>(null)
  const [reset, setReset] = useState(false)
  const size = 100
  const { data, error } = useQuery({ queryKey: ['terms', owner, page], queryFn: () => api<Paged<TermListItem>>('GET', `terms?${ownerQuery(owner)}&page=${page}&pageSize=${size}`) })
  const groups = groupTerms(data?.items ?? [], !!owner.siteId)
  const target = owner.siteId ? `site=${owner.siteId}` : `bina=${owner.buildingId}`
  return (
    <>
      {can('terms.create') && (
        <div className="flex flex-wrap justify-end gap-2">
          <Button variant="outline" onClick={() => setReset(true)}>Devir dönemi</Button>
          <Button asChild><Link to={`/donemler/yeni?${target}`}><Plus />{owner.siteId ? 'Tüm bloklar için dönem oluştur' : 'Dönem oluştur'}</Link></Button>
        </div>
      )}
      <States error={error} loading={!data} empty={groups.length === 0 && 'Henüz dönem yok. Sayaçlar okunduktan sonra dönem oluşturabilirsiniz.'}>
        <ul className="grid gap-3">
          {groups.map((g, i) => {
            const t = g[0]
            // Sayfa sınırında bölünmüş olabilecek grupta toplu işlem yapılmaz; aksi halde bazı bloklar atlanırdı.
            const split = g.length > 1 && data!.total > size && (i === 0 && page > 1 || i === groups.length - 1 && page * size < data!.total)
            const [waiting, approved] = [g.filter((x) => !x.isApproved), g.filter((x) => x.isApproved)]
            const pick = (kind: Action['kind'], items: TermListItem[]) => () => setAction({ kind, ids: items.map((x) => x.id), name: t.name })
            return (
              <li key={t.id} aria-label={t.name} className="overflow-hidden rounded-xl border bg-card">
                <div className="flex items-center gap-3 px-4 py-3">
                  <div className="min-w-0 flex-1">
                    <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
                      {g.length === 1 ? <Link to={`/donemler/${t.id}`} className="font-semibold underline-offset-4 hover:underline">{t.name}</Link> : <span className="font-semibold">{t.name}</span>}
                      {(waiting.length === 0 || approved.length === 0) && <TermState approved={t.isApproved} />}
                    </div>
                    <p className="mt-1 text-sm text-muted-foreground">
                      {owner.siteId && g.length === 1 && `${t.buildingName}, `}{termTypes[t.type]} dönemi, {formatDate(t.startsAt)} – {formatDate(t.endsAt)}{t.dueDate && `, son ödeme ${formatDate(t.dueDate)}`}
                    </p>
                  </div>
                  <span className="font-semibold tabular-nums">{t.type === 'reset' ? '' : formatMoney(g.reduce((s, x) => s + x.invoiceTotal, 0))}</span>
                  {!split && (
                    <Menu label={`${t.name} dönemi için işlemler`}>
                      {can('terms.approve') && waiting.length > 0 && <DropdownMenuItem onSelect={pick('approve', waiting)}><Check />{waiting.length > 1 ? 'Tümünü onayla' : 'Onayla'}</DropdownMenuItem>}
                      {t.type !== 'reset' && <FileItems ids={g.map((x) => x.id)} />}
                      {can('terms.revert') && approved.length > 0 && <DropdownMenuItem onSelect={pick('revert', approved)}><Undo2 />Onayı geri al</DropdownMenuItem>}
                      {can('terms.delete') && waiting.length > 0 && <DropdownMenuItem variant="destructive" onSelect={pick('delete', waiting)}><Trash2 />Sil</DropdownMenuItem>}
                    </Menu>
                  )}
                </div>
                {g.length > 1 && (
                  <ul className="divide-y border-t">
                    {g.map((x) => (
                      <li key={x.id}>
                        <Link to={`/donemler/${x.id}`} className="flex items-center justify-between gap-3 px-4 py-2.5 text-sm hover:bg-muted/50">
                          <span className="flex flex-wrap items-center gap-2">{x.buildingName}{waiting.length > 0 && approved.length > 0 && <TermState approved={x.isApproved} />}</span>
                          <span className="tabular-nums">{x.type === 'reset' ? '' : formatMoney(x.invoiceTotal)}</span>
                        </Link>
                      </li>
                    ))}
                  </ul>
                )}
              </li>
            )
          })}
        </ul>
        <Pager total={data?.total} page={page} pageSize={size} onPage={setPage} />
      </States>
      <ActionDialog action={action} onClose={() => setAction(null)} />
      {reset && <ResetDialog owner={owner} onClose={() => setReset(false)} />}
    </>
  )
}

function ResetDialog({ owner, onClose }: { owner: Owner; onClose: () => void }) {
  const { busy, errors, run } = useSubmit(refresh)
  const [name, setName] = useState(`${monthName()} devir`)
  const { data } = useQuery({ queryKey: ['draft', owner, 'reset'], queryFn: () => api<TermDraft[]>('GET', `terms/draft?${ownerQuery(owner)}&type=reset`) })
  return (
    <FormDialog title="Devir dönemi" submit="Devir dönemi oluştur" busy={busy || !data} onClose={onClose}
      description="Fatura çıkarmadan bütün sayaçların son endeksini yeni dönemin başlangıcı yapar. Dönemi onayladığınızda geçerli olur."
      onSubmit={() => run(() => api('POST', 'terms/reset', { buildingIds: data!.map((x) => x.buildingId), name }), onClose, 'Devir dönemi oluşturuldu. Onaylayınca endeksler devreder.')}>
      <TextField label="Dönem adı" className="sm:col-span-2" value={name} onChange={setName} error={errors.name} />
      <div className="sm:col-span-2"><BuildingErrors drafts={data} errors={errors} /></div>
    </FormDialog>
  )
}

function BuildingErrors({ drafts, errors }: { drafts?: TermDraft[]; errors: Record<string, string> }) {
  const rows = drafts?.filter((d) => errors[d.buildingId]) ?? []
  if (rows.length === 0) return null
  return (
    <ul role="alert" className="grid gap-1 rounded-lg border border-red-200 bg-red-50 p-3 text-sm text-red-900">
      {rows.map((d) => <li key={d.buildingId}><strong>{d.buildingName}:</strong> {errors[d.buildingId]}</li>)}
    </ul>
  )
}

export function TermsPage() {
  const [search, setSearch] = useState('')
  const [state, setState] = useState('')
  const [page, setPage] = useState(1)
  const term = useDebounced(search)
  const { data, error } = useQuery({ queryKey: ['terms', term, state, page], queryFn: () => api<Paged<TermListItem>>('GET', `terms?search=${encodeURIComponent(term)}&page=${page}${state && `&approved=${state}`}`) })
  return (
    <>
      <PageHeader title="Dönemler" description="Bütün binaların dönemleri ve faturaları. Yeni dönem, binanın veya sitenin sayfasından oluşturulur." />
      <div className="flex flex-col gap-3 sm:flex-row sm:items-start">
        <SearchBox value={search} onChange={(v) => { setSearch(v); setPage(1) }} placeholder="Bina, site veya dönem ara" />
        <SelectField label="Durum" className="[&>label]:sr-only sm:w-48" value={state} onChange={(v) => { setState(v); setPage(1) }} emptyLabel="Tüm dönemler" options={[{ value: 'false', label: 'Onay bekleyenler' }, { value: 'true', label: 'Onaylılar' }]} />
      </div>
      <DataList rows={data?.items} error={error} total={data?.total} page={page} onPage={setPage} empty={search || state ? 'Aramanıza uyan dönem yok.' : 'Henüz dönem yok.'}
        columns={[
          { header: 'Dönem', cell: (t) => <Link to={`/donemler/${t.id}`} className="font-medium underline-offset-4 hover:underline">{t.name}</Link> },
          { header: 'Bina', cell: (t) => (t.siteName ? `${t.siteName}, ${t.buildingName}` : t.buildingName) },
          { header: 'Tür', cell: (t) => termTypes[t.type] },
          { header: 'Tarih', cell: (t) => `${formatDate(t.startsAt)} – ${formatDate(t.endsAt)}` },
          { header: 'Fatura', cell: (t) => t.invoiceCount || '—' },
          { header: 'Toplam', cell: (t) => <span className="tabular-nums">{t.type === 'reset' ? '—' : formatMoney(t.invoiceTotal)}</span> },
          { header: 'Durum', cell: (t) => <TermState approved={t.isApproved} /> },
        ]} />
    </>
  )
}

const monthName = () => new Date().toLocaleDateString('tr-TR', { month: 'long', year: 'numeric' })
const localDate = (days = 0) => { const d = new Date(); d.setDate(d.getDate() + days); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}` }

export function TermFormPage() {
  const [query] = useSearchParams()
  const owner: Owner = query.get('site') ? { siteId: query.get('site')! } : { buildingId: query.get('bina') ?? '' }
  const month = new Date().getMonth()
  const [type, setType] = useState<TermType>(month >= 4 && month <= 8 ? 'summer' : 'winter')
  const { data, error } = useQuery({ queryKey: ['draft', owner, type], queryFn: () => api<TermDraft[]>('GET', `terms/draft?${ownerQuery(owner)}&type=${type}`), placeholderData: (old) => old })
  return <States error={error} loading={!data}>{data && <TermForm owner={owner} drafts={data} type={type} setType={setType} />}</States>
}

function TermForm({ owner, drafts, type, setType }: { owner: Owner; drafts: TermDraft[]; type: TermType; setType: (t: TermType) => void }) {
  const navigate = useNavigate()
  const { busy, errors, run } = useSubmit(refresh)
  const first = drafts[0]
  const [f, set] = useState({
    name: monthName(), billDate: localDate(), dueDate: localDate(10), gasPriceType: 'invoiced', gasUnitPrice: inputNumber(first.gasUnitPrice || null), waterUnitPrice: inputNumber(first.waterUnitPrice), serviceFee: inputNumber(first.serviceFee),
    manipulationRate: inputNumber(first.manipulationRate), sharedRate: inputNumber(first.sharedRate), waterTemperature: inputNumber(first.waterTemperature), lowerCalorificValue: inputNumber(first.lowerCalorificValue), description: '', reminder: '',
  })
  const [gas, setGas] = useState<Record<string, string>>({})
  const [skipped, setSkipped] = useState<string[]>([])
  const patch = (p: Partial<typeof f>) => set({ ...f, ...p })
  const site = !!owner.siteId
  const chosen = drafts.filter((d) => !d.blocked && !skipped.includes(d.buildingId))
  const back = site ? `/siteler/${owner.siteId}?sekme=donemler` : `/binalar/${owner.buildingId}?sekme=donemler`
  const num = (key: 'gasUnitPrice' | 'waterUnitPrice' | 'serviceFee' | 'manipulationRate' | 'sharedRate' | 'waterTemperature' | 'lowerCalorificValue', label: string, hint?: string) => (
    <TextField label={label} hint={hint} inputMode="decimal" value={f[key]} onChange={(v) => patch({ [key]: v })} error={errors[key]} />
  )
  return (
    <form noValidate className="grid gap-5" onSubmit={(e) => {
      e.preventDefault()
      const body = {
        ...f, type, buildings: chosen.map((d) => ({ buildingId: d.buildingId, gasInvoiceAmount: sendNumber(gas[d.buildingId] ?? '') ?? 0 })), billDate: f.billDate || null, dueDate: f.dueDate || null,
        gasUnitPrice: sendNumber(f.gasUnitPrice) ?? 0, waterUnitPrice: sendNumber(f.waterUnitPrice) ?? 0, serviceFee: sendNumber(f.serviceFee) ?? 0, manipulationRate: Math.round(sendNumber(f.manipulationRate) ?? 0), sharedRate: Math.round(sendNumber(f.sharedRate) ?? 0),
        waterTemperature: Math.round(sendNumber(f.waterTemperature) ?? 0), lowerCalorificValue: Math.round(sendNumber(f.lowerCalorificValue) ?? 0),
      }
      run(() => api<{ ids: string[] }>('POST', 'terms', body), (r) => navigate(r.ids.length === 1 ? `/donemler/${r.ids[0]}` : back), 'Dönem oluşturuldu. Kontrol edip onaylayın.')
    }}>
      <BackLink to={back}>{site ? 'Site' : first.buildingName}</BackLink>
      <PageHeader title="Dönem oluştur" description={site ? 'Fiyatlar seçili blokların hepsinde geçerlidir. Gaz faturasını her blok için ayrı girersiniz.' : undefined} />
      <Section title="Dönem">
        <TextField label="Dönem adı" value={f.name} onChange={(name) => patch({ name })} error={errors.name} />
        <SelectField label="Dönem türü" value={type} onChange={(v) => setType(v as TermType)} error={errors.type} options={[{ value: 'winter', label: 'Kış (ısınma ve su)' }, { value: 'summer', label: 'Yaz (yalnız su)' }]} hint={type === 'summer' ? 'Kalorimetreler hesaba girmez, tüketimleri kış dönemine kalır.' : undefined} />
        <TextField label="Fatura tarihi" type="date" value={f.billDate} onChange={(billDate) => patch({ billDate })} error={errors.billDate} />
        <TextField label="Son ödeme tarihi" type="date" value={f.dueDate} onChange={(dueDate) => patch({ dueDate })} error={errors.dueDate} />
      </Section>
      <Section title="Gaz faturası">
        <SelectField label="Gaz birim fiyatı" value={f.gasPriceType} onChange={(gasPriceType) => patch({ gasPriceType })} error={errors.gasPriceType} options={[{ value: 'invoiced', label: 'Faturadaki fiyatı gireceğim' }, { value: 'inferred', label: 'Fatura tutarından hesaplansın' }]} />
        {f.gasPriceType === 'invoiced' ? num('gasUnitPrice', 'Gaz birim fiyatı (TL/m³)') : <p className="self-end pb-2 text-sm text-muted-foreground">Birim fiyat, fatura tutarı tahmini gaz tüketimine bölünerek bulunur.</p>}
        <div className="grid gap-3 sm:col-span-2">
          {drafts.map((d) => <GasRow key={d.buildingId} draft={d} site={site} value={gas[d.buildingId] ?? ''} onChange={(v) => setGas({ ...gas, [d.buildingId]: v })} error={errors[`gas:${d.buildingId}`]}
            included={chosen.includes(d)} onInclude={(on) => setSkipped(on ? skipped.filter((x) => x !== d.buildingId) : [...skipped, d.buildingId])} />)}
        </div>
      </Section>
      <Section title="Fiyatlar ve oranlar">
        {num('waterUnitPrice', 'Su birim fiyatı (TL/m³)')}
        {num('serviceFee', 'Daire başına hizmet bedeli (TL)')}
        {type === 'winter' && num('sharedRate', 'Ortak alan oranı (%)', 'Isınma giderinin alana göre bölünen kısmı.')}
        {type === 'winter' && num('manipulationRate', 'En az ısınma payı (%)', 'Bina ortalamasının bu oranından az tüketen daire bu pay üzerinden öder.')}
        {num('waterTemperature', 'Sıcak su sıcaklığı (°C)')}
        {num('lowerCalorificValue', 'Gazın alt ısıl değeri (kcal/m³)')}
      </Section>
      <Section title="Faturada görünecek notlar">
        <TextField label="Açıklama" optional value={f.description} onChange={(description) => patch({ description })} error={errors.description} />
        <TextField label="Hatırlatma" optional value={f.reminder} onChange={(reminder) => patch({ reminder })} error={errors.reminder} />
      </Section>
      <BuildingErrors drafts={drafts} errors={errors} />
      <SubmitButton busy={busy} disabled={busy || chosen.length === 0} className="justify-self-end">{chosen.length > 1 ? `${chosen.length} blok için dönem oluştur` : 'Dönemi oluştur'}</SubmitButton>
    </form>
  )
}

function GasRow({ draft: d, site, value, onChange, error, included, onInclude }: { draft: TermDraft; site: boolean; value: string; onChange: (v: string) => void; error?: string; included: boolean; onInclude: (on: boolean) => void }) {
  const label = site ? `${d.buildingName} gaz faturası (TL)` : 'Gaz faturası tutarı (TL)'
  return (
    <div className={site ? 'grid gap-3 rounded-lg border p-3' : 'grid gap-3'}>
      {site && <Label><Checkbox checked={included} disabled={!!d.blocked} onCheckedChange={(v) => onInclude(v === true)} />{d.buildingName}<span className="font-normal text-muted-foreground">{d.meterCount} sayaç</span></Label>}
      {d.blocked && <p className="flex gap-2 text-sm text-amber-900"><TriangleAlert className="size-4 shrink-0" />{d.blocked}</p>}
      {included && <TextField label={label} className={site ? '' : 'sm:max-w-[calc(50%-0.5rem)]'} inputMode="decimal" value={value} onChange={onChange} error={error} />}
      {included && d.missing.length > 0 && (
        <div role="status" className="grid gap-2 rounded-lg border border-amber-300 bg-amber-50 p-3 text-sm text-amber-950">
          <p><strong>{d.missing.length} sayacın güncel okuması yok.</strong> Dönemden önce sayacı okutun veya endeksini elle girin. Okunamayan kalorimetre için paylaşım tipi de seçebilirsiniz.</p>
          <ul className="grid gap-0.5">
            {d.missing.slice(0, 8).map((m) => <li key={m.number}>Daire {m.flat}, {meterTypes[m.type].toLocaleLowerCase('tr')} {m.number}: {m.reason}</li>)}
            {d.missing.length > 8 && <li>ve {d.missing.length - 8} sayaç daha</li>}
          </ul>
          <Link to={`/binalar/${d.buildingId}`} className="justify-self-start font-medium underline underline-offset-4">Sayaçlara git</Link>
        </div>
      )}
    </div>
  )
}

export function TermPage() {
  const { id } = useParams()
  const can = useCan()
  const navigate = useNavigate()
  const [action, setAction] = useState<Action | null>(null)
  const [search, setSearch] = useState('')
  const { data: t, error } = useQuery({ queryKey: ['term', id], queryFn: () => api<Term>('GET', `terms/${id}`) })
  const act = (kind: Action['kind']) => () => t && setAction({ kind, ids: [t.id], name: t.name })
  const q = search.trim().toLocaleLowerCase('tr')
  const invoices = t?.invoices.filter((i) => !q || [i.flatNumber, i.occupantName, String(i.subscriberNo), ...i.meters.map((m) => m.number)].some((x) => x?.toLocaleLowerCase('tr').includes(q)))
  return (
    <>
      <BackLink to={t ? (t.siteId ? `/siteler/${t.siteId}?sekme=donemler` : `/binalar/${t.buildingId}?sekme=donemler`) : '/donemler'}>{t ? (t.siteName ? `${t.siteName}, ${t.buildingName}` : t.buildingName) : 'Dönemler'}</BackLink>
      <States error={error} loading={!t}>
        {t && <>
          <PageHeader title={t.name} description={`${termTypes[t.type]} dönemi, ${formatDate(t.startsAt)} – ${formatDate(t.endsAt)}`}>
            {!t.approvedAt && can('terms.delete') && <Button variant="outline" onClick={act('delete')}><Trash2 />Sil</Button>}
            {t.canRevert && can('terms.revert') && <Button variant="outline" onClick={act('revert')}><Undo2 />Onayı geri al</Button>}
            {t.type !== 'reset' && (
              <DropdownMenu>
                <DropdownMenuTrigger asChild><Button variant="outline"><Download />İndir<ChevronDown /></Button></DropdownMenuTrigger>
                <DropdownMenuContent align="end" className="w-56"><FileItems ids={[t.id]} /></DropdownMenuContent>
              </DropdownMenu>
            )}
            {!t.approvedAt && can('terms.approve') && <Button onClick={act('approve')}><Check />Onayla</Button>}
          </PageHeader>
          <p className="flex flex-wrap items-center gap-2 text-sm text-muted-foreground"><TermState approved={!!t.approvedAt} />{t.approvedAt ? `${formatDate(t.approvedAt, true)}${t.approvedBy ? `, ${t.approvedBy}` : ''}` : 'Faturaları kontrol edin. Yanlışlık varsa dönemi silip yeniden oluşturabilirsiniz.'}</p>
          {t.type === 'reset' ? <p className="rounded-xl border bg-card p-6">Bu dönemde fatura yok. {t.approvedAt ? 'Endeksler yeni döneme devredildi.' : 'Onayladığınızda bütün sayaçların son endeksi yeni dönemin ilk endeksi olur.'}</p> : <>
            {t.type === 'winter' && t.parameters.gasInvoiceAmount < t.summary.waterHeatingCost && <Warning>Gaz faturası, yalnız suyu ısıtmanın hesaplanan giderinden (<strong>{formatMoney(t.summary.waterHeatingCost)}</strong>) düşük. Bu yüzden ısınma tutarları eksi çıktı. Fatura tutarını ve gaz birim fiyatını kontrol edin.</Warning>}
            {t.uninvoicedExtraCosts > 0 && <Warning>Ek giderlerin <strong>{formatMoney(t.uninvoicedExtraCosts)}</strong> tutarındaki kısmı hiçbir faturaya yazılamadı.</Warning>}
            {t.undistributedExemptions > 0 && <Warning>Muaf dairelerin <strong>{formatMoney(t.undistributedExemptions)}</strong> tutarındaki payı, üstlenecek başka daire olmadığı için dağıtılamadı.</Warning>}
            <dl className="grid grid-cols-2 gap-px overflow-hidden rounded-2xl border bg-border lg:grid-cols-4">
              <Fact label="Faturaların toplamı" big>{formatMoney(t.invoiceTotal)}</Fact>
              <Fact label="Gaz faturası" big>{formatMoney(t.parameters.gasInvoiceAmount)}</Fact>
              <Fact label="Son ödeme" big>{formatDate(t.dueDate)}</Fact>
              <Fact label="Fatura sayısı" big>{t.invoices.length}</Fact>
              <Fact label="Gaz birim fiyatı">{formatMoney(t.gasUnitPrice)}/m³{t.gasPriceType === 'inferred' && ' (hesaplanan)'}</Fact>
              <Fact label="Su birim fiyatı">{formatMoney(t.parameters.waterUnitPrice)}/m³</Fact>
              <Fact label="Hizmet bedeli">{formatMoney(t.parameters.serviceFee)}</Fact>
              <Fact label="Sıcak su">{formatNumber(t.summary.hotWaterUsage)} m³, {t.parameters.waterTemperature} °C</Fact>
              {t.type === 'winter' && <>
                <Fact label="Ortak alan oranı">%{t.parameters.sharedRate}</Fact>
                <Fact label="En az ısınma payı">%{t.parameters.manipulationRate}</Fact>
                <Fact label="Ortalama ısınma">{formatNumber(Math.round(t.summary.averageUsagePerM2 * 100) / 100)} kWh/m²</Fact>
                <Fact label="Suyu ısıtma gideri">{formatMoney(t.summary.waterHeatingCost)}</Fact>
              </>}
            </dl>
            <div className="flex flex-wrap items-center justify-between gap-3">
              <h2 className="text-lg font-semibold">Faturalar</h2>
              <SearchBox value={search} onChange={setSearch} placeholder="Daire, sakin veya sayaç no ara" />
            </div>
            <States empty={invoices?.length === 0 && 'Aramanıza uyan fatura yok.'}>
              <ul className="divide-y overflow-hidden rounded-xl border bg-card">{invoices?.map((i) => <InvoiceRow key={i.id} termId={t.id} invoice={i} />)}</ul>
            </States>
          </>}
          <ActionDialog action={action} onClose={() => setAction(null)} onDone={(kind) => kind === 'delete' && navigate(t.siteId ? `/siteler/${t.siteId}?sekme=donemler` : `/binalar/${t.buildingId}?sekme=donemler`)} />
        </>}
      </States>
    </>
  )
}

const Warning = ({ children }: { children: ReactNode }) => <p role="status" className="flex gap-3 rounded-xl border border-amber-300 bg-amber-50 p-4 text-amber-950"><TriangleAlert className="size-5 shrink-0" /><span>{children}</span></p>
const Fact = ({ label, big, children }: { label: string; big?: boolean; children: ReactNode }) => (
  <div className="bg-card p-4"><dt className="text-sm text-muted-foreground">{label}</dt><dd className={`mt-0.5 tabular-nums ${big ? 'text-lg font-semibold sm:text-xl' : ''}`}>{children}</dd></div>
)

function InvoiceRow({ termId, invoice: i }: { termId: string; invoice: Invoice }) {
  const { busy, run } = useSubmit()
  const name = `${flatTypes[i.flatType]} ${i.flatNumber}`
  return (
    <li aria-label={`${name} faturası`}>
      <details className="group">
        <summary className="flex cursor-pointer list-none items-center gap-3 px-4 py-3 hover:bg-muted/50 [&::-webkit-details-marker]:hidden">
          <ChevronDown className="size-4 shrink-0 text-muted-foreground transition-transform group-open:rotate-180" />
          <span className="flex min-w-0 flex-1 flex-wrap gap-x-3"><span className="font-medium">{name}</span><span className="truncate text-muted-foreground">{i.occupantName}</span></span>
          <span className="font-semibold tabular-nums">{formatMoney(i.total)}</span>
        </summary>
        <div className="grid gap-5 border-t bg-muted/30 p-4 lg:grid-cols-2">
          <div className="grid content-start gap-2 text-sm">
            {i.lines.map((l, n) => (
              <div key={n} className="contents">
                {l.group !== i.lines[n - 1]?.group && <p className="mt-2 font-semibold first:mt-0">{l.group}</p>}
                <p className="flex justify-between gap-4"><span>{l.label}</span><span className="tabular-nums">{formatMoney(l.amount)}</span></p>
              </div>
            ))}
            <p className="mt-2 flex justify-between gap-4 border-t pt-2 text-base font-semibold"><span>Toplam</span><span className="tabular-nums">{formatMoney(i.total)}</span></p>
          </div>
          <div className="grid content-start gap-3 text-sm">
            <p className="text-muted-foreground">Abone no {i.subscriberNo}, {formatNumber(i.floorArea)} m²</p>
            {i.meters.map((m) => (
              <p key={m.number} className="flex justify-between gap-4">
                <span>{meterTypes[m.type]} <span className="tabular-nums">{m.number}</span>{m.isDefective && ', okunamadı'}{m.isExempt && ', muaf'}<span className="block text-muted-foreground">{formatNumber(m.firstIndex)} → {formatNumber(m.lastIndex)}{m.carriedUsage > 0 && `, eski sayaçtan ${formatNumber(m.carriedUsage)}`}</span></span>
                <span className="font-medium tabular-nums">{formatNumber(m.usage)}</span>
              </p>
            ))}
            {i.notes.map((n) => <p key={n} className="text-muted-foreground">{n}</p>)}
            <SubmitButton type="button" size="sm" variant="outline" className="justify-self-start" busy={busy} onClick={() => run(() => download(`terms/file?ids=${termId}&kind=a5&invoiceId=${i.id}`))}><FileText />Faturayı indir</SubmitButton>
          </div>
        </div>
      </details>
    </li>
  )
}

