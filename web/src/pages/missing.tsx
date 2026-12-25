import { useState, type RefObject } from 'react'
import { toast } from 'sonner'
import { ConfirmDialog, MeterMark, SearchBox, Status } from '@/components/app/common'
import { FormDialog } from '@/components/app/dialogs'
import { SelectField, TextField } from '@/components/app/form'
import { api, flatTypes, meterTypes, options, sharings, type MissingMeter, type Sharing, type TermDraft } from '@/lib/api'
import { fold, formatNumber, inputNumber, sendNumber, useCan, useSubmit } from '@/lib/hooks'

/** Dönem oluşturulurken henüz kaydı bitmemiş veya kaydedilememiş endeksler; dönem bunları beklemeden oluşturulmaz. */
export type PendingIndexes = RefObject<Map<string, Promise<boolean>>>

const refresh = ['draft', 'flats', 'building']
const { none: _, ...choices } = sharings
const saveSharing = (id: string, sharing: Sharing, manipulationRate: number | null = null) => api('PUT', `meters/${id}/sharing`, { sharing, manipulationRate, isPersistent: false })

/** Okunamayan sayaçlar: son endeks elle girilir veya kalorimetrenin nasıl faturalanacağı seçilir. */
export function MissingMeters({ draft: d, title, pending, tried }: { draft: TermDraft; title?: string; pending: PendingIndexes; tried: boolean }) {
  const can = useCan()('meters.update')
  const { busy, run } = useSubmit(refresh)
  const [search, setSearch] = useState('')
  const [bulk, setBulk] = useState<Sharing | null>(null)
  const heat = d.missing.filter((m) => m.type === 'calorimeter')
  const open = d.missing.filter((m) => !m.isResolved).length
  const rows = d.missing.filter((m) => fold(`${m.flat} ${m.occupantName ?? ''} ${m.number} ${meterTypes[m.type]}`).includes(fold(search.trim())))
  if (d.missing.length === 0) return null
  return (
    <div className="grid gap-3 sm:col-span-2">
      <p>{title && <strong>{title}: </strong>}<strong>{d.missing.length} sayacın güncel okuması yok.</strong>{' '}
        {open / d.meterCount >= 0.3 && <span className="text-warn">Sayaçların en az %30’u çözülmeden kaldığı için dönem bu haliyle oluşturulamaz.</span>}</p>
      {can && heat.length > 1 && (
        <SelectField label="Okunamayan bütün kalorimetreler için" className="sm:max-w-xs" value="" placeholder="Toplu seçim yapın" onChange={(v) => setBulk(v as Sharing)} options={options(choices)} />
      )}
      {d.missing.length > 8 && <SearchBox value={search} onChange={setSearch} placeholder="Daire, sayaç no veya tür ara" />}
      <ul className="striped divide-y overflow-hidden lg:max-h-[32rem] lg:overflow-y-auto rounded-xl border bg-card">
        {rows.map((m) => <Row key={m.id} meter={m} pending={pending} tried={tried} />)}
        {rows.length === 0 && <li className="p-4 text-muted-foreground">Aramanıza uyan sayaç yok.</li>}
      </ul>
      <ConfirmDialog open={!!bulk} onClose={() => setBulk(null)} busy={busy} title="Hepsine uygulansın mı?" confirm="Hepsine uygula"
        description={<>Okunamayan <strong>{heat.length} kalorimetre</strong> bu dönemde <strong>{bulk && sharings[bulk].toLocaleLowerCase('tr')}</strong> değeriyle faturalanır. Daha önce tek tek yaptığınız seçimler de değişir.</>}
        onConfirm={() => run(async () => {
          const results = await Promise.allSettled(heat.map((m) => saveSharing(m.id, bulk!)))
          return results.filter((r) => r.status === 'rejected').length
        }, (failed) => {
          setBulk(null)
          if (failed) toast.error(`${failed} sayaç güncellenemedi. Yeniden deneyin.`)
          else toast.success(`${heat.length} sayaç güncellendi.`)
        })} />
    </div>
  )
}

function Row({ meter: m, pending, tried }: { meter: MissingMeter; pending: PendingIndexes; tried: boolean }) {
  const can = useCan()
  const { busy, run } = useSubmit(refresh)
  const [lowest, setLowest] = useState(false)
  const flat = `${flatTypes[m.flatType]} ${m.flat}`
  return (
    <li aria-label={`${flat}, ${meterTypes[m.type].toLocaleLowerCase('tr')} ${m.number}`} className="grid gap-3 p-4 lg:grid-cols-[1fr_9rem_13rem] lg:items-start">
      <div className="min-w-0">
        <p className="font-medium">{flat}{m.occupantName && <span className="font-normal text-muted-foreground">, {m.occupantName}</span>}</p>
        <p className="mt-0.5 text-sm"><span className="mr-1.5 inline-block translate-y-0.5"><MeterMark type={m.type} /></span>{meterTypes[m.type]} <span className="tabular-nums">{m.number}</span></p>
        <p className="mt-1 text-sm">{m.isResolved ? <Status tone="ok">{sharings[m.sharing]}{m.manipulationRate !== null && `, en az %${m.manipulationRate}`}</Status> : <Status tone="warn">{m.reason}</Status>}</p>
      </div>
      {can('meters.set-index') && <IndexField meter={m} pending={pending} />}
      {m.type === 'calorimeter' && can('meters.update') && (
        <SelectField label="Nasıl faturalansın?" value={m.sharing === 'none' ? '' : m.sharing} emptyLabel="Seçilmedi" options={options(choices)} disabled={busy}
          error={tried && m.needsSharing ? 'Seçim yapın veya endeks girin.' : undefined}
          onChange={(v) => (v === 'buildingLowest' ? setLowest(true) : void run(() => saveSharing(m.id, (v || 'none') as Sharing), undefined, 'Seçim kaydedildi.'))} />
      )}
      {lowest && <LowestDialog meter={m} onClose={() => setLowest(false)} />}
    </li>
  )
}

/** Alandan çıkınca veya Enter'a basınca kaydeder. */
function IndexField({ meter: m, pending }: { meter: MissingMeter; pending: PendingIndexes }) {
  const { busy, errors, run } = useSubmit(refresh)
  const [value, setValue] = useState('')
  const save = () => {
    if (busy) return
    const n = sendNumber(value)
    if (n === null) return void pending.current.delete(m.id)
    let ok = false
    const work = run(() => api('PUT', `meters/${m.id}/index`, { index: Math.round(n * 100) / 100 }).then(() => { ok = true; pending.current.delete(m.id) }), undefined, 'Endeks kaydedildi.')
    pending.current.set(m.id, work.then(() => ok))
  }
  return (
    <TextField label="Son endeks" inputMode="decimal" value={value} onChange={setValue} readOnly={busy} error={errors.index} hint={m.firstIndex === null ? 'Hiç okunmadı; bu değer ilk endeksi de olur.' : `Kayıtlı: ${formatNumber(m.firstIndex)} → ${formatNumber(m.lastIndex)}`}
      onBlur={save} onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); save() } }} />
  )
}

function LowestDialog({ meter: m, onClose }: { meter: MissingMeter; onClose: () => void }) {
  const { busy, errors, run } = useSubmit(refresh)
  const [rate, setRate] = useState(inputNumber(m.manipulationRate))
  return (
    <FormDialog title="Binadaki en düşük" description={`Daire ${m.flat}, kalorimetre ${m.number} binadaki en düşük tüketime göre faturalanır.`} busy={busy} onClose={onClose}
      onSubmit={() => run(() => saveSharing(m.id, 'buildingLowest', sendNumber(rate)), onClose, 'Seçim kaydedildi.')}>
      <TextField label="Sayaca özel en az pay (%)" optional autoFocus inputMode="numeric" className="sm:col-span-2" value={rate} onChange={setRate} error={errors.manipulationRate} hint="Boşsa dönemin en az ısınma payı geçerlidir." />
    </FormDialog>
  )
}
