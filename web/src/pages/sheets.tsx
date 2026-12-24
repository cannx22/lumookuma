import { Download, FileSpreadsheet, FileUp, LayoutTemplate, TriangleAlert } from 'lucide-react'
import { useState } from 'react'
import { FormDialog } from '@/components/app/dialogs'
import { SelectField, SubmitButton, TextField } from '@/components/app/form'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Label } from '@/components/ui/label'
import { api, download, type SheetResult } from '@/lib/api'
import { sendNumber, useCan, useSubmit } from '@/lib/hooks'

/** Sayaç listesini Excel ile indirme ve toplu aktarma. path: "buildings/{id}" veya "sites/{id}" */
export function ExcelMenu({ path }: { path: string }) {
  const can = useCan()
  const [modal, setModal] = useState<'import' | 'template' | null>(null)
  const { run } = useSubmit()
  return (
    <>
      <DropdownMenu>
        <DropdownMenuTrigger asChild><Button variant="outline"><FileSpreadsheet />Excel</Button></DropdownMenuTrigger>
        <DropdownMenuContent align="end" className="w-60">
          <DropdownMenuItem onSelect={() => run(() => download(`${path}/meters/excel`))}><Download />Daire ve sayaçları indir</DropdownMenuItem>
          {can('meters.import') && <DropdownMenuItem onSelect={() => setModal('import')}><FileUp />Excel'den aktar</DropdownMenuItem>}
          {can('meters.import') && path.startsWith('buildings') && <DropdownMenuItem onSelect={() => setModal('template')}><LayoutTemplate />Boş şablon hazırla</DropdownMenuItem>}
        </DropdownMenuContent>
      </DropdownMenu>
      {modal === 'import' && <ImportDialog path={path} onClose={() => setModal(null)} />}
      {modal === 'template' && <TemplateDialog path={path} onClose={() => setModal(null)} />}
    </>
  )
}

const Messages = ({ items, tone, title }: { items: SheetResult['errors']; tone: string; title: string }) => items.length === 0 ? null : (
  <div role="alert" className={`rounded-lg border p-3 text-sm ${tone}`}>
    <p className="flex items-center gap-2 font-medium"><TriangleAlert className="size-4 shrink-0" />{title}</p>
    <ul className="mt-2 grid max-h-52 gap-1 overflow-y-auto">
      {items.slice(0, 200).map((e, n) => <li key={n}>{e.row > 0 && <strong>{e.row}. satır: </strong>}{e.text}</li>)}
      {items.length > 200 && <li>ve {items.length - 200} satır daha</li>}
    </ul>
  </div>
)

function ImportDialog({ path, onClose }: { path: string; onClose: () => void }) {
  const [file, setFile] = useState<File | null>(null)
  const [preview, setPreview] = useState<SheetResult | null>(null)
  const check = useSubmit()
  const apply = useSubmit(['flats', 'building', 'properties', 'site', 'package', 'draft'])
  const busy = check.busy || apply.busy
  const send = (f: File, go: boolean) => api<SheetResult>('POST', `${path}/meters/excel?apply=${go}`, f)
  const ready = preview && preview.errors.length === 0
  const nothing = ready && preview.newFlats + preview.updatedFlats + preview.newMeters + preview.updatedMeters + preview.indexChanges === 0
  return (
    <Dialog open onOpenChange={(o) => !o && !busy && onClose()}>
      <DialogContent className="max-h-[90svh] overflow-y-auto sm:max-w-xl">
        <DialogHeader><DialogTitle>Excel'den aktar</DialogTitle><DialogDescription>Dosya önce kontrol edilir. Siz onaylamadan hiçbir kayıt değişmez.</DialogDescription></DialogHeader>
        <Label className="grid cursor-pointer justify-items-center gap-2 rounded-xl border border-dashed p-6 text-center hover:bg-muted/50 has-focus-visible:ring-2 has-focus-visible:ring-ring">
          <FileUp className="size-6 text-muted-foreground" />
          <span>{file ? file.name : 'Excel dosyası seçin (.xlsx)'}</span>
          <input type="file" className="sr-only" aria-label="Excel dosyası" disabled={busy} accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" onChange={(e) => {
            const f = e.target.files?.[0]
            e.target.value = ''
            if (!f) return
            setFile(f)
            setPreview(null)
            void check.run(() => send(f, false), setPreview)
          }} />
        </Label>
        {check.busy && <p className="text-sm text-muted-foreground">Dosya kontrol ediliyor…</p>}
        {preview && <>
          <Messages items={preview.errors} tone="border-transparent bg-bad-soft text-bad" title="Bunları düzeltip dosyayı yeniden seçin:" />
          {ready && <p>{nothing ? 'Dosyadaki bilgiler kayıtlarla aynı, değişecek bir şey yok.' : [
            preview.newFlats && `${preview.newFlats} yeni daire`, preview.newMeters && `${preview.newMeters} yeni sayaç`, preview.updatedFlats && `${preview.updatedFlats} daire güncellemesi`,
            preview.updatedMeters && `${preview.updatedMeters} sayaç güncellemesi`, preview.indexChanges && `${preview.indexChanges} endeks`].filter(Boolean).join(', ') + ' aktarılacak.'}</p>}
          <Messages items={preview.warnings} tone="border-transparent bg-warn-soft text-warn" title="Bilginiz olsun:" />
        </>}
        <DialogFooter>
          <Button variant="outline" onClick={onClose} disabled={busy}>Vazgeç</Button>
          <SubmitButton type="button" busy={apply.busy} disabled={busy || !ready || !!nothing} onClick={() => file && apply.run(async () => {
            const r = await send(file, true)
            // Ön izlemeden sonra kayıtlar değiştiyse sunucu uygulamaz, güncel sorunları gösterir.
            if (!r.applied) setPreview(r)
            return r
          }, (r) => r.applied && onClose())}>Aktar</SubmitButton>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function TemplateDialog({ path, onClose }: { path: string; onClose: () => void }) {
  const { busy, errors, run } = useSubmit()
  const [f, set] = useState({ floors: '5', flatsPerFloor: '2', flatArea: '100', method: 'modem', calorimeter: '1', hotWater: '1', coldWater: '0' })
  const field = (key: keyof typeof f, label: string, error?: string) => <TextField label={label} inputMode="numeric" value={f[key]} onChange={(v) => set({ ...f, [key]: v })} error={error} />
  const whole = (v: string) => Math.round(sendNumber(v) ?? 0)
  return (
    <FormDialog title="Boş şablon hazırla" description="Daireleri ve sayaç satırları hazır bir Excel indirir. Sayaç numaralarını doldurup geri aktarırsınız." submit="Şablonu indir" busy={busy} onClose={onClose}
      onSubmit={() => run(() => download(`${path}/meters/template`, { floors: whole(f.floors), flatsPerFloor: whole(f.flatsPerFloor), flatArea: sendNumber(f.flatArea) ?? 0, method: f.method, calorimeter: whole(f.calorimeter), hotWater: whole(f.hotWater), coldWater: whole(f.coldWater) }), onClose)}>
      {field('floors', 'Kat sayısı', errors.floors)}
      {field('flatsPerFloor', 'Kattaki daire sayısı', errors.flatsPerFloor)}
      {field('flatArea', 'Daire alanı (m²)', errors.flatArea)}
      <SelectField label="Okuma şekli" value={f.method} onChange={(method) => set({ ...f, method })} options={[{ value: 'modem', label: 'Modemle' }, { value: 'manual', label: 'Elle' }]} />
      {field('calorimeter', 'Dairede kalorimetre sayısı', errors.meters)}
      {field('hotWater', 'Dairede sıcak su sayacı')}
      {field('coldWater', 'Dairede soğuk su sayacı')}
    </FormDialog>
  )
}
