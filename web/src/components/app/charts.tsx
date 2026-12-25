import { useQuery } from '@tanstack/react-query'
import { ChevronRight } from 'lucide-react'
import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { api, meterTypes, type Charts, type Totals } from '@/lib/api'
import { formatNumber, formatRate } from '@/lib/hooks'
import { MeterMark } from './common'

function Card({ title, note, className = '', children }: { title: string; note?: string; className?: string; children: ReactNode }) {
  return (
    <section aria-label={title} className={`grid min-w-0 content-start gap-5 rounded-xl border bg-card p-5 sm:p-6 ${className}`}>
      <div className="flex flex-wrap items-baseline justify-between gap-x-3"><h2 className="font-semibold">{title}</h2>{note && <span className="text-sm text-muted-foreground">{note}</span>}</div>
      {children}
    </section>
  )
}

/** Bütün sayaçların bu dönemki durumu. Bayide her parça kendi listesine götürür. */
function HealthCard({ t, links }: { t: Totals; links: boolean }) {
  const parts = [
    { label: 'Sorunsuz okunan', value: Math.max(t.metersRead - t.warnings, 0), dot: 'bg-chart-ok', arc: 'stroke-chart-ok', to: null },
    { label: 'Uyarı veren', value: t.warnings, dot: 'bg-chart-warn', arc: 'stroke-chart-warn', to: '/sorunlu-sayaclar?durum=warning' },
    { label: 'Okunamayan', value: t.defective, dot: 'bg-chart-bad', arc: 'stroke-chart-bad', to: '/sorunlu-sayaclar?durum=defective' },
    { label: 'Bu dönem okunmayan', value: t.unread, dot: 'bg-unread', arc: 'stroke-unread', to: '/sorunlu-sayaclar?durum=unread' },
  ]
  const shown = parts.filter((p) => p.value > 0)
  const all = shown.reduce((s, p) => s + p.value, 0)
  // Çember 100 birimdir; parçaların arasında zemin renginde ince boşluk kalır.
  const gap = shown.length > 1 ? 1 : 0
  const arcs = shown.map((p, i) => ({ ...p, from: (shown.slice(0, i).reduce((s, x) => s + x.value, 0) / all) * 100, size: Math.max((p.value / all) * 100 - gap, 0.6) }))
  return (
    <Card title="Okuma durumu" note={`Bu dönem, ${formatNumber(t.meters)} sayaç`}>
      <div className="flex flex-wrap items-center justify-center gap-x-5 gap-y-5">
        <div className="relative size-40 shrink-0">
          <svg viewBox="0 0 36 36" aria-hidden className="size-full -rotate-90">
            {arcs.map((p) => <circle key={p.label} cx="18" cy="18" r="15.9155" fill="none" strokeWidth="3.4" className={p.arc} strokeDasharray={`${p.size} ${100 - p.size}`} strokeDashoffset={-p.from} />)}
          </svg>
          <p className="absolute inset-0 grid place-content-center text-center"><span className="text-[2.5rem] leading-none font-semibold tracking-[-0.03em]">{formatRate(t.metersRead, t.meters)}</span><span className="mt-1.5 text-sm text-muted-foreground">okuma oranı</span></p>
        </div>
        <ul className="grid min-w-52 flex-1 gap-0.5">
          {parts.map((p) => {
            const body = <><span className={`size-2.5 shrink-0 rounded-full ${p.dot}`} /><span className="flex-1">{p.label}</span><span className="font-semibold tabular-nums">{formatNumber(p.value)}</span></>
            return <li key={p.label}>{links && p.to
              ? <Link to={p.to} className="flex min-h-10 items-center gap-3 rounded-lg px-2 hover:bg-accent/70">{body}<ChevronRight aria-hidden className="size-4 shrink-0 text-muted-foreground" /></Link>
              : <span className={`flex min-h-10 items-center gap-3 px-2 ${links ? 'pr-9' : ''}`}>{body}</span>}</li>
          })}
        </ul>
      </div>
    </Card>
  )
}

/** Eksenin tepesi: veriyi kapsayan ilk yuvarlak sayı. */
function top(max: number) {
  const unit = 10 ** Math.floor(Math.log10(Math.max(max, 1)))
  return Math.max([1, 1.5, 2, 3, 4, 5, 6, 8, 10].find((k) => k * unit >= max)! * unit, 2)
}
const dayName = (iso: string, style: Intl.DateTimeFormatOptions) => new Date(`${iso}T12:00:00`).toLocaleDateString('tr-TR', style)

function DaysCard({ days }: { days: Charts['days'] }) {
  const max = top(Math.max(...days.map((d) => d.done + d.failed)))
  const sum = (k: 'done' | 'failed') => days.reduce((s, d) => s + d[k], 0)
  const [done, failed] = [sum('done'), sum('failed')]
  return (
    <Card title="Son 14 günün okumaları" note={done + failed > 0 ? 'Modemle yapılan okumalar' : undefined}>
      {done + failed === 0 ? <p className="grid min-h-44 place-content-center text-center text-muted-foreground">Son 14 günde modemle okuma yapılmadı.</p> : <>
        <div aria-hidden className="grid grid-cols-[auto_1fr] gap-x-2.5">
          <div className="relative h-40 text-right text-xs text-muted-foreground tabular-nums">
            <span className="invisible">{formatNumber(max)}</span>
            {[1, 0.5, 0].map((k) => (Number.isInteger(max * k) ? <span key={k} className="absolute right-0 translate-y-1/2" style={{ bottom: `${k * 100}%` }}>{formatNumber(max * k)}</span> : null))}
          </div>
          <div className="relative flex h-40">
            {[1, 0.5, 0].map((k) => <span key={k} className="absolute inset-x-0 border-t" style={{ bottom: `${k * 100}%` }} />)}
            {days.map((d) => (
              <Tooltip key={d.day}>
                <TooltipTrigger asChild>
                  <span className="group/day relative flex h-full flex-1 flex-col items-center justify-end">
                    <span className="rise flex w-3/5 max-w-6 flex-col gap-0.5 group-hover/day:opacity-75" style={{ height: `${((d.done + d.failed) / max) * 100}%` }}>
                      {d.failed > 0 && <span className="min-h-0.5 rounded-t bg-chart-bad" style={{ flexGrow: d.failed }} />}
                      {d.done > 0 && <span className={`min-h-0.5 bg-chart-ok ${d.failed ? '' : 'rounded-t'}`} style={{ flexGrow: d.done }} />}
                    </span>
                  </span>
                </TooltipTrigger>
                <TooltipContent><span className="grid gap-0.5"><span>{dayName(d.day, { day: 'numeric', month: 'long', weekday: 'long' })}</span><strong>{formatNumber(d.done)} okundu</strong>{d.failed > 0 && <strong>{formatNumber(d.failed)} okunamadı</strong>}</span></TooltipContent>
              </Tooltip>
            ))}
          </div>
          <span />
          <div className="mt-2 flex text-xs text-muted-foreground">
            {days.map((d, i) => <span key={d.day} className="flex flex-1 justify-center whitespace-nowrap"><span className="w-0 overflow-visible"><span className="inline-block -translate-x-1/2">{(days.length - 1 - i) % 3 === 0 && (i === days.length - 1 ? 'Bugün' : dayName(d.day, { day: 'numeric', month: 'short' }))}</span></span></span>)}
          </div>
        </div>
        <ul className="flex flex-wrap gap-x-5 gap-y-1 text-sm">
          <li className="flex items-center gap-2"><span className="size-2.5 rounded-sm bg-chart-ok" /><span className="text-muted-foreground">Okundu</span><strong className="font-semibold">{formatNumber(done)}</strong></li>
          <li className="flex items-center gap-2"><span className="size-2.5 rounded-sm bg-chart-bad" /><span className="text-muted-foreground">Okunamadı</span><strong className="font-semibold">{formatNumber(failed)}</strong></li>
        </ul>
        <table className="sr-only"><caption>Gün gün okumalar</caption><thead><tr><th>Gün</th><th>Okundu</th><th>Okunamadı</th></tr></thead><tbody>{days.map((d) => <tr key={d.day}><td>{dayName(d.day, { dateStyle: 'long' })}</td><td>{d.done}</td><td>{d.failed}</td></tr>)}</tbody></table>
      </>}
    </Card>
  )
}

function RateList({ rows }: { rows: { id: string; label: ReactNode; to?: string; read: number; total: number }[] }) {
  return (
    <ul className="grid gap-4">
      {rows.map((r) => (
        <li key={r.id} className="grid gap-1.5">
          <span className="flex items-baseline justify-between gap-3">
            {r.to ? <Link to={r.to} className="min-w-0 truncate underline-offset-4 hover:underline">{r.label}</Link> : <span className="min-w-0 truncate">{r.label}</span>}
            <span className="shrink-0 tabular-nums"><span className="mr-2 text-sm text-muted-foreground">{formatNumber(r.read)} / {formatNumber(r.total)}</span><strong className="font-semibold">{formatRate(r.read, r.total)}</strong></span>
          </span>
          <span aria-hidden className="block h-2 overflow-hidden rounded-full bg-chart-ok/15"><span className="block h-full rounded-full bg-chart-ok transition-[width] duration-500" style={{ width: `${(r.read / r.total) * 100}%` }} /></span>
        </li>
      ))}
    </ul>
  )
}

/** Ana sayfa grafikleri; yönetici bütün sistemi, bayi yalnız kendi hesabını görür. */
export function HomeCharts({ t, admin }: { t: Totals; admin: boolean }) {
  const { data: c } = useQuery({ queryKey: [admin ? 'overview' : 'dashboard', 'charts'], queryFn: () => api<Charts>('GET', `${admin ? 'overview' : 'dashboard'}/charts`), refetchInterval: 60_000 })
  return (
    <div className="grid gap-4 lg:grid-cols-2">
      <HealthCard t={t} links={!admin} />
      {c && <>
        <DaysCard days={c.days} />
        <Card title="Sayaç türüne göre okuma"><RateList rows={c.types.map((x) => ({ id: x.type, label: <span className="flex items-center gap-2"><MeterMark type={x.type} />{meterTypes[x.type]}</span>, read: x.read, total: x.total }))} /></Card>
        <Card title={admin ? 'Bayilere göre okuma' : 'Binalara göre okuma'} note="En düşük orandan başlar">
          <RateList rows={c.lowest.map((x) => ({ id: x.id, label: x.siteName ? `${x.siteName}, ${x.name}` : x.name, to: admin ? undefined : `/binalar/${x.id}`, read: x.read, total: x.total }))} />
        </Card>
      </>}
    </div>
  )
}
