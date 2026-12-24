import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Meterbar } from '@/components/app/common'
import { SubmitButton, TextField } from '@/components/app/form'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { api, type Package, type ResellerListItem } from '@/lib/api'
import { formatDate, useSubmit } from '@/lib/hooks'

export const usePackage = (enabled = true) => useQuery({ queryKey: ['package'], queryFn: () => api<Package>('GET', 'package'), enabled, staleTime: 60_000 })

export function subscriptionText(p: Package) {
  if (p.state === 'notStarted') return `Aboneliğiniz ${formatDate(p.startsOn)} tarihinde başlıyor. O güne kadar kayıtlar yalnızca görüntülenir.`
  if (p.state === 'endingSoon') return p.daysLeft === 0 ? 'Aboneliğiniz bugün bitiyor.' : `Aboneliğinizin bitmesine ${p.daysLeft} gün kaldı (${formatDate(p.endsOn)}).`
  if (p.state === 'grace') return `Aboneliğiniz ${formatDate(p.endsOn)} tarihinde bitti. ${formatDate(p.readOnlyFrom)} gününden itibaren okuma durur ve kayıt değiştirilemez.`
  if (p.state === 'expired') return 'Aboneliğiniz bitti. Eski kayıtlarınızı görebilirsiniz; okuma durdu ve değişiklik yapılamaz.'
  return null
}

function Usage({ label, used, limit }: { label: string; used: number; limit: number | null }) {
  const ratio = limit ? used / limit : 0
  return (
    <div className="grid content-start gap-2 bg-card p-5">
      <span className="text-sm text-muted-foreground">{label}</span>
      <span className="text-2xl font-semibold tracking-tight tabular-nums">{used}<span className="text-base font-normal text-muted-foreground">{limit === null ? ' / sınırsız' : ` / ${limit}`}</span></span>
      {limit !== null && <Meterbar label={`${label} kullanımı`} value={used} max={limit} tone={ratio >= 1 ? 'bad' : ratio >= 0.8 ? 'warn' : undefined} />}
    </div>
  )
}

export function PackageCards() {
  const { data: p } = usePackage()
  if (!p) return null
  return (
    <div className="grid gap-px overflow-hidden rounded-xl border bg-border sm:grid-cols-3">
      <Usage label="Bina" used={p.buildings} limit={p.buildingLimit} />
      <Usage label="Sayaç" used={p.meters} limit={p.meterLimit} />
      <div className="grid content-start gap-2 bg-card p-5">
        <span className="text-sm text-muted-foreground">Abonelik</span>
        <span className="text-2xl font-semibold tracking-tight">{p.endsOn ? formatDate(p.endsOn) : 'Süresiz'}</span>
        {p.daysLeft !== null && p.daysLeft >= 0 && <span className="text-sm text-muted-foreground">{p.daysLeft} gün kaldı</span>}
      </div>
    </div>
  )
}

export function PackageDialog({ reseller, onClose }: { reseller: ResellerListItem; onClose: () => void }) {
  const { data } = useQuery({ queryKey: ['reseller-package', reseller.id], queryFn: () => api<Package>('GET', `resellers/${reseller.id}/package`), refetchOnWindowFocus: false })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Paket ve abonelik</DialogTitle>
          <DialogDescription>{reseller.name}{data && `: ${data.buildings} bina, ${data.meters} sayaç kullanıyor.`}</DialogDescription>
        </DialogHeader>
        {data && <PackageForm id={reseller.id} initial={data} onClose={onClose} />}
      </DialogContent>
    </Dialog>
  )
}

function PackageForm({ id, initial, onClose }: { id: string; initial: Package; onClose: () => void }) {
  const { busy, errors, run } = useSubmit(['reseller-package', 'resellers', 'package'])
  const [f, set] = useState({ buildingLimit: String(initial.buildingLimit ?? ''), meterLimit: String(initial.meterLimit ?? ''), startsOn: initial.startsOn ?? '', endsOn: initial.endsOn ?? '', note: '' })
  const field = (key: keyof typeof f, label: string, extra: object = {}) => <TextField label={label} value={f[key]} onChange={(v) => set({ ...f, [key]: v })} error={errors[key]} {...extra} />
  const count = (v: string) => (v === '' ? null : Math.trunc(Number(v)))
  return (
    <form noValidate className="grid gap-4 sm:grid-cols-2" onSubmit={(e) => {
      e.preventDefault()
      run(() => api('PUT', `resellers/${id}/package`, { buildingLimit: count(f.buildingLimit), meterLimit: count(f.meterLimit), startsOn: f.startsOn || null, endsOn: f.endsOn || null, note: f.note }), onClose, 'Paket kaydedildi.')
    }}>
      {field('buildingLimit', 'Bina sınırı', { type: 'number', min: 0, hint: 'Boş bırakılırsa sınırsız.' })}
      {field('meterLimit', 'Sayaç sınırı', { type: 'number', min: 0, hint: 'Boş bırakılırsa sınırsız.' })}
      {field('startsOn', 'Başlangıç', { type: 'date' })}
      {field('endsOn', 'Bitiş', { type: 'date', hint: 'Boş bırakılırsa süresiz.' })}
      {field('note', 'Not', { optional: true, className: 'sm:col-span-2' })}
      <DialogFooter className="sm:col-span-2">
        <Button type="button" variant="outline" onClick={onClose} disabled={busy}>Vazgeç</Button>
        <SubmitButton busy={busy}>Kaydet</SubmitButton>
      </DialogFooter>
    </form>
  )
}
