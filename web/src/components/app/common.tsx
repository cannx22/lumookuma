import { useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, Check, ChevronLeft, ChevronRight, Copy, Droplet, Flame, Search, Thermometer, TriangleAlert, Zap, type LucideIcon } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import { toast } from 'sonner'
import { AlertDialog, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle } from '@/components/ui/alert-dialog'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Skeleton } from '@/components/ui/skeleton'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import type { MeterType } from '@/lib/api'
import { copyText, formatNumber, formatRate } from '@/lib/hooks'
import { cn } from '@/lib/utils'
import { SubmitButton } from './form'

export const BackLink = ({ to, children }: { to: string; children: string }) => (
  <Link to={to} className="flex items-center gap-1.5 justify-self-start text-sm text-muted-foreground hover:text-foreground"><ArrowLeft className="size-4" />{children}</Link>
)

export function PageHeader({ title, description, children }: { title: string; description?: string; children?: ReactNode }) {
  return (
    <div className="flex flex-wrap items-end justify-between gap-3">
      <div>
        <h1 className="text-[1.75rem] leading-tight font-semibold tracking-[-0.02em] text-balance">{title}</h1>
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

export type Tone = 'ok' | 'warn' | 'bad' | 'idle'
const tones: Record<Tone, string> = { ok: 'bg-ok-soft text-ok', warn: 'bg-warn-soft text-warn', bad: 'bg-bad-soft text-bad', idle: 'bg-muted text-muted-foreground' }
/** Uygulamadaki bütün durum etiketleri. Renk tek başına anlam taşımaz, yazı hep vardır. */
export const Status = ({ tone, className, children }: { tone: Tone; className?: string; children: ReactNode }) => (
  <span className={cn('inline-flex w-fit items-baseline gap-1.5 rounded-md px-2 py-0.5 text-left text-[0.8125rem] leading-5 font-medium', tones[tone], className)}>
    <span className="size-1.5 shrink-0 -translate-y-px rounded-full bg-current" />{children}
  </span>
)
export const ActiveBadge = ({ active }: { active: boolean }) => <Status tone={active ? 'ok' : 'idle'}>{active ? 'Aktif' : 'Pasif'}</Status>

const marks: Record<MeterType, { icon: typeof Flame; className: string }> = {
  calorimeter: { icon: Flame, className: 'text-heat' }, heatShare: { icon: Thermometer, className: 'text-heat' }, hotWater: { icon: Droplet, className: 'text-hot' }, coldWater: { icon: Droplet, className: 'text-cold' }, electric: { icon: Zap, className: 'text-warn' },
}
/** Sayacın ne ölçtüğünü gösterir: ısı turuncu, sıcak su gül, soğuk su mavi. */
export function MeterMark({ type }: { type: MeterType }) {
  const { icon: Icon, className } = marks[type]
  return <Icon aria-hidden className={cn('size-4 shrink-0 fill-current/15', className)} />
}

/** Sayaç göstergesindeki gibi: tam kısım koyu, ondalık kırmızı. */
export function Register({ value, className }: { value: number | null | undefined; className?: string }) {
  const [whole, decimals] = formatNumber(value).split(',')
  return <span className={cn('tabular-nums', className)}>{whole}{decimals && <span className="text-bad">,{decimals}</span>}</span>
}

export function Meterbar({ label, value, max, tone }: { label: string; value: number; max: number; tone?: 'warn' | 'bad' }) {
  return (
    <span role="progressbar" aria-label={label} aria-valuenow={value} aria-valuemin={0} aria-valuemax={max} className="block h-1.5 overflow-hidden rounded-full bg-secondary">
      <span className={cn('block h-full rounded-full transition-[width]', tone ? { warn: 'bg-warn', bad: 'bg-bad' }[tone] : 'bg-primary')} style={{ width: `${Math.min(value / Math.max(max, 1), 1) * 100}%` }} />
    </span>
  )
}

/** Yan yana özet sayılar; tek çerçeve, ince çizgilerle ayrılır. */
export const Facts = ({ className, children }: { className?: string; children: ReactNode }) => <dl className={cn('grid grid-cols-2 gap-px overflow-hidden rounded-xl border bg-card lg:grid-cols-4 [&>*]:outline [&>*]:outline-border', className)}>{children}</dl>
export const Fact = ({ label, big, icon: Icon, children }: { label: string; big?: boolean; icon?: LucideIcon; children: ReactNode }) => (
  <div className="bg-card px-4 py-3.5 sm:px-5"><dt className="flex items-center gap-2 text-sm text-muted-foreground">{Icon && <Icon aria-hidden className="size-4 shrink-0 text-primary" />}{label}</dt><dd className={`mt-0.5 tabular-nums ${big ? 'text-xl font-semibold tracking-tight sm:text-2xl' : ''}`}>{children}</dd></div>
)

export function ReadRate({ read, total }: { read: number; total: number }) {
  if (total === 0) return <span className="text-muted-foreground">Sayaç yok</span>
  return (
    <span className="grid w-24 gap-1 max-md:ml-auto">
      <span className="flex items-baseline justify-between gap-2 tabular-nums"><span className="font-medium">{formatRate(read, total)}</span><span className="text-xs text-muted-foreground">{read} / {total}</span></span>
      <Meterbar label="Okunma oranı" value={read} max={total} />
    </span>
  )
}

export type Column<T> = { header: string; cell: (row: T) => ReactNode; className?: string; numeric?: boolean }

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
  if (empty) return <div className="rounded-xl border border-dashed px-6 py-14 text-center text-muted-foreground">{empty}</div>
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
export function DataList<T extends { id: string }>({ rows, columns, compact, dense, actions, error, empty, total, page, pageSize = 25, onPage }: {
  rows: T[] | undefined
  columns: Column<T>[]
  /** Telefonda alan alan liste yerine bu kısa özet gösterilir. */
  compact?: (row: T) => ReactNode
  /** Çok sütunlu tabloda hücre boşlukları daralır. */
  dense?: boolean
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
  const pad = dense ? 'px-3' : 'px-4'
  return (
    <div className="grid gap-3">
      <div className="hidden overflow-hidden rounded-xl border bg-card md:block">
        <Table>
          <TableHeader>
            <TableRow className="bg-muted/70 hover:bg-muted/70">
              {columns.map((c) => <TableHead key={c.header} className={`${pad} ${c.numeric ? 'text-right' : ''}`}>{c.header}</TableHead>)}
              {actions && <TableHead><span className="sr-only">İşlemler</span></TableHead>}
            </TableRow>
          </TableHeader>
          <TableBody>
            {rows.map((r) => (
              <TableRow key={r.id} className="even:bg-stripe">
                {columns.map((c) => <TableCell key={c.header} className={`${pad} py-3 ${c.numeric ? 'text-right tabular-nums' : ''} ${c.className ?? ''}`}>{c.cell(r)}</TableCell>)}
                {actions && <TableCell className="w-0 pr-3 text-right">{actions(r)}</TableCell>}
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </div>
      <ul className="grid gap-3 md:hidden">
        {rows.map((r) => (
          <li key={r.id} className="rounded-xl border bg-card p-4 even:bg-stripe">
            <div className="flex items-start justify-between gap-2">
              <div className="min-w-0 wrap-anywhere">{first.cell(r)}</div>
              {actions?.(r)}
            </div>
            {compact ? <div className="mt-1.5 text-sm">{compact(r)}</div> : <dl className="mt-3 grid grid-cols-[auto_1fr] gap-x-4 gap-y-1.5 text-sm">
              {rest.map((c) => {
                const value = c.cell(r)
                // Bu kayıtta karşılığı olmayan alan telefonda boş satır bırakmaz.
                return value !== '' && (
                  <div key={c.header} className="contents">
                    <dt className="text-muted-foreground">{c.header}</dt>
                    <dd className="min-w-0 text-right break-words">{value}</dd>
                  </div>
                )
              })}
            </dl>}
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
            try {
              await copyText(`E-posta: ${value?.email}\nGeçici şifre: ${value?.password}`)
              setCopied(true)
            } catch {
              toast.error('Kopyalanamadı. Bilgileri seçip elle kopyalayın.')
            }
          }}>
            {copied ? <Check /> : <Copy />}{copied ? 'Kopyalandı' : 'Kopyala'}
          </Button>
          <Button onClick={close}>Tamam</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** Uzun formlarda kaydet düğmesi hep görünür kalır. */
export const FormBar = ({ children }: { children: ReactNode }) => <div className="sticky bottom-0 z-10 -mx-4 flex justify-end gap-2 border-t bg-background/95 px-4 py-3 backdrop-blur sm:mx-0 sm:px-0">{children}</div>

/** Çoğu kişinin değiştirmediği ayrıntılar kapalı durur. */
export function More({ title, open, children }: { title: string; open?: boolean; children: ReactNode }) {
  return (
    <details open={open || undefined} className="group border-t pt-2">
      <summary className="flex min-h-11 cursor-pointer list-none items-center gap-2 rounded-lg font-semibold outline-none focus-visible:ring-3 focus-visible:ring-ring/50 [&::-webkit-details-marker]:hidden"><ChevronRight className="size-4 text-muted-foreground transition-transform group-open:rotate-90" />{title}</summary>
      <div className="grid gap-4 pt-3">{children}</div>
    </details>
  )
}

export function Section({ title, description, children }: { title: string; description?: string; children: ReactNode }) {
  return (
    <section className="grid gap-4 border-t pt-6 lg:grid-cols-[16rem_1fr] lg:gap-10">
      <div><h2 className="font-semibold">{title}</h2>{description && <p className="mt-1 text-sm text-muted-foreground">{description}</p>}</div>
      <div className="grid gap-4 sm:grid-cols-2">{children}</div>
    </section>
  )
}
