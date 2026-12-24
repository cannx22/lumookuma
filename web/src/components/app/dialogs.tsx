import { MoreHorizontal } from 'lucide-react'
import type { ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { DropdownMenu, DropdownMenuContent, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import { SubmitButton } from './form'

export function Menu({ label, children }: { label: string; children: ReactNode }) {
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild><Button variant="ghost" size="icon" aria-label={label}><MoreHorizontal /></Button></DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-52">{children}</DropdownMenuContent>
    </DropdownMenu>
  )
}

export function FormDialog({ title, description, busy, submit = 'Kaydet', disabled, onClose, onSubmit, children }: { title: string; description?: string; busy: boolean; submit?: string; disabled?: boolean; onClose: () => void; onSubmit: () => void; children: ReactNode }) {
  return (
    <Dialog open onOpenChange={(o) => !o && !busy && onClose()}>
      <DialogContent className="max-h-[90svh] overflow-y-auto sm:max-w-xl">
        <DialogHeader><DialogTitle>{title}</DialogTitle><DialogDescription className={description ? undefined : 'sr-only'}>{description ?? title}</DialogDescription></DialogHeader>
        <form noValidate className="grid gap-4 sm:grid-cols-2" onSubmit={(e) => { e.preventDefault(); /* Dönem formunun içinden açılınca dıştaki form gönderilmesin. */ e.stopPropagation(); onSubmit() }}>
          {children}
          <DialogFooter className="sm:col-span-2">
            <Button type="button" variant="outline" onClick={onClose} disabled={busy}>Vazgeç</Button>
            <SubmitButton busy={busy} disabled={busy || disabled}>{submit}</SubmitButton>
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
