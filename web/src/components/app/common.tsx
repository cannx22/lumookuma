import { useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, Check, ChevronLeft, ChevronRight, Copy, Search, TriangleAlert } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import { AlertDialog, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle } from '@/components/ui/alert-dialog'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Skeleton } from '@/components/ui/skeleton'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { SubmitButton } from './form'

export const BackLink = ({ to, children }: { to: string; children: string }) => (
  <Link to={to} className="flex items-center gap-1.5 justify-self-start text-sm text-muted-foreground hover:text-foreground"><ArrowLeft className="size-4" />{children}</Link>
)

export function PageHeader({ title, description, children }: { title: string; description?: string; children?: ReactNode }) {
  return (
    <div className="flex flex-wrap items-end justify-between gap-3">
      <div>
        <h1 className="text-2xl font-semibold tracking-tight">{title}</h1>
        {description && <p className="mt-1 max-w-prose text-muted-foreground">{description}</p>}
      </div>
      <div className="flex flex-wrap gap-2">{children}</div>
    </div>
  )
}

export function SearchBox({ value, onChange, placeholder }: { value: string; onChange: (v: string) => void; placeholder: string }) {
  return (
    <div className="relative w-full sm:max-w-xs">
      <Search className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted-foreground" />
      <Input type="search" value={value} onChange={(e) => onChange(e.target.value)} placeholder={placeholder} aria-label={placeholder} className="pl-9" />
    </div>
  )
}

export function ActiveBadge({ active }: { active: boolean }) {
  return (
    <Badge variant="outline" className={active ? 'border-emerald-200 bg-emerald-50 text-emerald-800' : 'bg-muted text-muted-foreground'}>
      {active ? 'Aktif' : 'Pasif'}
    </Badge>
  )
}

export type Column<T> = { header: string; cell: (row: T) => ReactNode; className?: string }

/** Yükleniyor, hata ve boş durumlarının tek görünümü. */
export function States({ error, loading, empty, children }: { error?: Error | null; loading?: boolean; empty?: ReactNode; children: ReactNode }) {
  const qc = useQueryClient()
  if (error)
    return (
      <div className="grid justify-items-center gap-3 rounded-xl border bg-card p-10 text-center">
        <TriangleAlert className="size-6 text-destructive" />
        <p>{error.message}</p>
        <Button variant="outline" onClick={() => qc.refetchQueries({ type: 'active' })}>Tekrar dene</Button>
      </div>
    )
  if (loading) return <div className="grid gap-2">{[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-14 rounded-xl" />)}</div>
  if (empty) return <div className="rounded-xl border border-dashed bg-card p-10 text-center text-muted-foreground">{empty}</div>
  return children
}

export function Pager({ total, page, pageSize = 25, onPage }: { total?: number; page: number; pageSize?: number; onPage: (p: number) => void }) {
  const pages = Math.ceil((total ?? 0) / pageSize)
  if (pages <= 1) return null
  return (
    <div className="flex items-center justify-between text-sm text-muted-foreground">
      <span>{total} kayıt, sayfa {page} / {pages}</span>
      <div className="flex gap-2">
        <Button variant="outline" size="icon" aria-label="Önceki sayfa" disabled={page <= 1} onClick={() => onPage(page - 1)}><ChevronLeft /></Button>
        <Button variant="outline" size="icon" aria-label="Sonraki sayfa" disabled={page >= pages} onClick={() => onPage(page + 1)}><ChevronRight /></Button>
      </div>
    </div>
  )
}

/** Masaüstünde tablo, telefonda kart. İlk sütun kartın başlığıdır. */
export function DataList<T extends { id: string }>({ rows, columns, actions, error, empty, total, page, pageSize = 25, onPage }: {
  rows: T[] | undefined
  columns: Column<T>[]
  actions?: (row: T) => ReactNode
  error?: Error | null
  empty: ReactNode
  total?: number
  page?: number
  pageSize?: number
  onPage?: (p: number) => void
}) {
  if (error || !rows || rows.length === 0) return <States error={error} loading={!rows} empty={empty}>{null}</States>
  const [first, ...rest] = columns
  return (
    <div className="grid gap-3">
      <div className="hidden overflow-hidden rounded-xl border bg-card md:block">
        <Table>
          <TableHeader>
            <TableRow className="bg-muted/60 hover:bg-muted/60">
              {columns.map((c) => <TableHead key={c.header} className="px-4">{c.header}</TableHead>)}
              {actions && <TableHead><span className="sr-only">İşlemler</span></TableHead>}
            </TableRow>
          </TableHeader>
          <TableBody>
            {rows.map((r) => (
              <TableRow key={r.id}>
                {columns.map((c) => <TableCell key={c.header} className={`px-4 py-3 ${c.className ?? ''}`}>{c.cell(r)}</TableCell>)}
                {actions && <TableCell className="w-0 pr-3 text-right">{actions(r)}</TableCell>}
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </div>
      <ul className="grid gap-3 md:hidden">
        {rows.map((r) => (
          <li key={r.id} className="rounded-xl border bg-card p-4">
            <div className="flex items-start justify-between gap-2">
              <div className="min-w-0">{first.cell(r)}</div>
              {actions?.(r)}
            </div>
            <dl className="mt-3 grid grid-cols-[auto_1fr] gap-x-4 gap-y-1.5 text-sm">
              {rest.map((c) => (
                <div key={c.header} className="contents">
                  <dt className="text-muted-foreground">{c.header}</dt>
                  <dd className="min-w-0 text-right break-words">{c.cell(r)}</dd>
                </div>
              ))}
            </dl>
          </li>
        ))}
      </ul>
      {page && onPage && <Pager total={total} page={page} pageSize={pageSize} onPage={onPage} />}
    </div>
  )
}

export function ConfirmDialog({ open, onClose, title, description, confirm, busy, onConfirm }: {
  open: boolean
  onClose: () => void
  title: string
  description: ReactNode
  confirm: string
  busy: boolean
  onConfirm: () => void
}) {
  return (
    <AlertDialog open={open} onOpenChange={(o) => !o && !busy && onClose()}>
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>{title}</AlertDialogTitle>
          <AlertDialogDescription>{description}</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel disabled={busy}>Vazgeç</AlertDialogCancel>
          <SubmitButton type="button" variant="destructive" busy={busy} onClick={onConfirm}>{confirm}</SubmitButton>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  )
}

/** Geçici şifre yalnızca bir kez gösterilir; sunucuda düz hali saklanmaz. */
export function CredentialsDialog({ value, onClose }: { value: { email: string; password: string } | null; onClose: () => void }) {
  const [copied, setCopied] = useState(false)
  const close = () => {
    setCopied(false)
    onClose()
  }
  return (
    <Dialog open={!!value} onOpenChange={(o) => !o && close()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Giriş bilgileri</DialogTitle>
          <DialogDescription>Bu şifre bir daha gösterilmez. Kullanıcı ilk girişinde kendi şifresini belirler.</DialogDescription>
        </DialogHeader>
        <dl className="grid gap-3 rounded-lg bg-muted p-4">
          <div><dt className="text-sm text-muted-foreground">E-posta</dt><dd className="font-medium break-all">{value?.email}</dd></div>
          <div><dt className="text-sm text-muted-foreground">Geçici şifre</dt><dd className="font-mono text-lg">{value?.password}</dd></div>
        </dl>
        <DialogFooter>
          <Button variant="outline" onClick={async () => {
            await navigator.clipboard.writeText(`E-posta: ${value?.email}\nGeçici şifre: ${value?.password}`)
            setCopied(true)
          }}>
            {copied ? <Check /> : <Copy />}{copied ? 'Kopyalandı' : 'Kopyala'}
          </Button>
          <Button onClick={close}>Tamam</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

export function Section({ title, description, children }: { title: string; description?: string; children: ReactNode }) {
  return (
    <section className="grid gap-4 rounded-2xl border bg-card p-5 lg:grid-cols-[15rem_1fr] lg:gap-8">
      <div><h2 className="font-medium">{title}</h2>{description && <p className="mt-1 text-sm text-muted-foreground">{description}</p>}</div>
      <div className="grid gap-4 sm:grid-cols-2">{children}</div>
    </section>
  )
}
