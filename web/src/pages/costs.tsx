import { useQuery } from '@tanstack/react-query'
import { Pencil, Plus, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { ConfirmDialog, DataList, States, Status } from '@/components/app/common'
import { FormDialog, Menu, Toggle } from '@/components/app/dialogs'
import { SelectField, TextField } from '@/components/app/form'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { DropdownMenuItem } from '@/components/ui/dropdown-menu'
import { Label } from '@/components/ui/label'
import { api, costSharings, flatTypes, options, type ExtraCost, type Flat } from '@/lib/api'
import { formatMoney, inputNumber, sendNumber, useCan, useSubmit } from '@/lib/hooks'

/** inForm: dönem formunun içindeki sade hali. */
export function BuildingCosts({ buildingId, inForm }: { buildingId: string; inForm?: boolean }) {
  const can = useCan()('costs.manage')
  const [modal, setModal] = useState<{ cost: ExtraCost | null } | null>(null)
  const [deleting, setDeleting] = useState<ExtraCost | null>(null)
  const { busy, run } = useSubmit(['costs'])
  const { data, error } = useQuery({ queryKey: ['costs', buildingId], queryFn: () => api<ExtraCost[]>('GET', `buildings/${buildingId}/costs`) })
  const menu = can ? (c: ExtraCost) => (
    <Menu label={`${c.description} için işlemler`}>
      <DropdownMenuItem onSelect={() => setModal({ cost: c })}><Pencil />Düzenle</DropdownMenuItem>
      <DropdownMenuItem variant="destructive" onSelect={() => setDeleting(c)}><Trash2 />Sil</DropdownMenuItem>
    </Menu>
  ) : undefined
  return (
    <>
      {!inForm && <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="max-w-prose text-muted-foreground">Asansör bakımı, temizlik gibi giderler. Açık olanlar bir sonraki dönemde faturalara eklenir.</p>
        {can && <Button onClick={() => setModal({ cost: null })}><Plus />Gider ekle</Button>}
      </div>}
      {inForm && <States error={error} loading={!data}>
        {data && data.length > 0 && (
          <ul className="striped divide-y overflow-hidden rounded-xl border bg-card">
            {data.map((c) => (
              <li key={c.id} aria-label={c.description} className="flex items-center gap-3 py-2 pr-2 pl-4">
                <span className="min-w-0 flex-1"><span className="font-medium">{c.description}</span><span className="block text-sm text-muted-foreground">{costSharings[c.sharing]}{c.flatIds.length > 0 && `, ${c.flatIds.length} daire`}{!c.isEnabled && ', kapalı: bu döneme eklenmez'}</span></span>
                <span className={c.isEnabled ? 'tabular-nums' : 'text-muted-foreground tabular-nums line-through'}>{formatMoney(c.amount)}</span>
                {menu?.(c)}
              </li>
            ))}
          </ul>
        )}
        {can && <Button type="button" variant="outline" className="justify-self-start" onClick={() => setModal({ cost: null })}><Plus />Gider ekle</Button>}
      </States>}
      {!inForm && <DataList rows={data} error={error} empty="Bu binada ek gider yok."
        columns={[
          { header: 'Gider', cell: (c) => <span className="font-medium">{c.description}</span> },
          { header: 'Tutar', numeric: true, cell: (c) => <span className="tabular-nums">{formatMoney(c.amount)}</span> },
          { header: 'Dağıtım', cell: (c) => costSharings[c.sharing] },
          { header: 'Daireler', cell: (c) => (c.flatIds.length ? `${c.flatIds.length} daire` : 'Tümü') },
          { header: 'Tekrar', cell: (c) => (c.isRecurring ? 'Her dönem' : 'Bir kez') },
          { header: 'Durum', cell: (c) => c.isEnabled ? <Status tone="ok">Açık</Status> : <Status tone="idle">Kapalı</Status> },
        ]}
        actions={menu} />}
      {modal && <CostDialog buildingId={buildingId} cost={modal.cost} onClose={() => setModal(null)} />}
      <ConfirmDialog open={!!deleting} onClose={() => setDeleting(null)} busy={busy} title="Gider silinsin mi?" confirm="Gideri sil"
        description={<><strong>{deleting?.description}</strong> sonraki dönemlere eklenmez. Oluşturulmuş faturalar değişmez.</>}
        onConfirm={() => deleting && run(() => api('DELETE', `costs/${deleting.id}`), () => setDeleting(null), 'Gider silindi.')} />
    </>
  )
}

function CostDialog({ buildingId, cost, onClose }: { buildingId: string; cost: ExtraCost | null; onClose: () => void }) {
  const { busy, errors, run } = useSubmit(['costs'])
  const { data: flats } = useQuery({ queryKey: ['flats', buildingId], queryFn: () => api<Flat[]>('GET', `buildings/${buildingId}/flats`) })
  const [f, set] = useState({ description: cost?.description ?? '', amount: inputNumber(cost?.amount), sharing: cost?.sharing as string ?? 'equal', isRecurring: cost?.isRecurring ?? false, isEnabled: cost?.isEnabled ?? true, some: !!cost?.flatIds.length, flatIds: cost?.flatIds ?? [] })
  const patch = (p: Partial<typeof f>) => set({ ...f, ...p })
  // Silinmiş daire kayıtlı seçimde kalmışsa kaydetmeyi engellemesin.
  const flatIds = f.flatIds.filter((id) => !flats || flats.some((x) => x.id === id))
  const [noFlats, setNoFlats] = useState(false)
  return (
    <FormDialog title={cost ? 'Gideri düzenle' : 'Gider ekle'} busy={busy} onClose={onClose} onSubmit={() => {
      if (f.some && flatIds.length === 0) return setNoFlats(true)
      const body = { description: f.description, amount: sendNumber(f.amount) ?? 0, sharing: f.sharing, isRecurring: f.isRecurring, isEnabled: f.isEnabled, flatIds: f.some ? flatIds : [] }
      void run(() => (cost ? api('PUT', `costs/${cost.id}`, body) : api('POST', `buildings/${buildingId}/costs`, body)), onClose, 'Gider kaydedildi.')
    }}>
      <TextField label="Açıklama" hint="Faturada bu adla görünür." value={f.description} onChange={(description) => patch({ description })} error={errors.description} />
      <TextField label="Tutar (TL)" inputMode="decimal" value={f.amount} onChange={(amount) => patch({ amount })} error={errors.amount} />
      <SelectField label="Dağıtım" className="sm:col-span-2" value={f.sharing} onChange={(sharing) => patch({ sharing })} options={options(costSharings)} error={errors.sharing} />
      <Toggle label="Her dönem tekrarlansın" hint="Kapalıysa ilk onaylanan dönemden sonra kendiliğinden kapanır." checked={f.isRecurring} onChange={(isRecurring) => patch({ isRecurring })} />
      <Toggle label="Sonraki döneme eklensin" checked={f.isEnabled} onChange={(isEnabled) => patch({ isEnabled })} />
      <Toggle label="Yalnız seçili daireler" checked={f.some} onChange={(some) => patch({ some })} />
      {f.some && (
        <fieldset className="grid max-h-52 grid-cols-2 gap-2 overflow-y-auto rounded-lg border p-3 sm:col-span-2 sm:grid-cols-3">
          <legend className="sr-only">Daireler</legend>
          {flats?.map((x) => <Label key={x.id} className="font-normal"><Checkbox checked={f.flatIds.includes(x.id)} onCheckedChange={(on) => { setNoFlats(false); patch({ flatIds: on ? [...f.flatIds, x.id] : f.flatIds.filter((y) => y !== x.id) }) }} />{flatTypes[x.type]} {x.number}</Label>)}
        </fieldset>
      )}
      {(errors.flatIds || noFlats) && <p role="alert" className="text-sm text-destructive sm:col-span-2">{errors.flatIds ?? 'En az bir daire seçin.'}</p>}
    </FormDialog>
  )
}
