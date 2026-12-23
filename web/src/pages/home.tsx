import { useQuery } from '@tanstack/react-query'
import { ArrowRight, Check, CircleAlert, Gauge, ReceiptText, Router, Users } from 'lucide-react'
import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { PageHeader, States } from '@/components/app/common'
import { api, type Dashboard, type Me } from '@/lib/api'
import { formatDate, formatMoney } from '@/lib/hooks'
import { ResellerUsage } from './monitor'
import { PackageCards } from './package'

function Stat({ to, label, icon: Icon, value, note, alert }: { to: string; label: string; icon: typeof Users; value: ReactNode; note: string; alert?: boolean }) {
  return (
    <Link to={to} className="group grid content-start gap-3 rounded-2xl border bg-card p-5 transition-colors hover:border-primary/50">
      <span className="flex items-center justify-between text-muted-foreground"><span className="flex items-center gap-2"><Icon className="size-4" />{label}</span><ArrowRight className="size-4 transition-transform group-hover:translate-x-0.5" /></span>
      <span className={`text-3xl font-semibold tracking-tight tabular-nums ${alert ? 'text-destructive' : ''}`}>{value}</span>
      <span className="text-sm text-muted-foreground">{note}</span>
    </Link>
  )
}

const place = (x: { siteName: string | null; buildingName: string }) => (x.siteName ? `${x.siteName}, ${x.buildingName}` : x.buildingName)

function ResellerHome({ me }: { me: Me }) {
  const { data: d, error } = useQuery({ queryKey: ['dashboard'], queryFn: () => api<Dashboard>('GET', 'dashboard'), refetchInterval: (q) => (q.state.data?.active.length ? 3_000 : 20_000) })
  const can = (p: string) => me.permissions.includes(p)
  const problems = d ? d.defective + d.warnings : 0
  return (
    <States error={error} loading={!d}>
      {d && <>
        <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          <Stat to="/sorunlu-sayaclar?durum=defective" icon={CircleAlert} label="Okunamayan sayaç" value={d.defective} alert={d.defective > 0} note={d.warnings ? `${d.warnings} sayaçta da uyarı var` : 'Uyarı veren sayaç yok'} />
          <Stat to="/sorunlu-sayaclar?durum=unread" icon={Gauge} label="Bu dönem okunmayan" value={d.unread} note={`${d.meters} sayaç içinde`} />
          {can('modems.view') && <Stat to="/modemler" icon={Router} label="Çevrimiçi modem" value={<>{d.modemsOnline}<span className="text-lg font-normal text-muted-foreground"> / {d.modems}</span></>} note={d.modemsWaiting ? `${d.modemsWaiting} modem ilk bağlantısını bekliyor` : `Son 24 saatte ${d.readingsLastDay} okuma`} />}
          {can('terms.view') && <Stat to="/donemler" icon={ReceiptText} label="Onay bekleyen dönem" value={d.waitingTermCount} note={d.waitingTermCount ? 'Kontrol edip onaylayın' : 'Bekleyen dönem yok'} />}
        </div>
        <div className="grid items-start gap-4 lg:grid-cols-2">
          <Panel title="Süren okumalar" empty={d.active.length === 0 && 'Şu anda okunan bina yok.'}>
            {d.active.map((a) => (
              <li key={a.buildingId}>
                <Link to={`/binalar/${a.buildingId}`} className="grid gap-2 px-5 py-3 hover:bg-muted/50">
                  <span className="flex justify-between gap-3"><span className="font-medium">{place(a)}</span><span className="tabular-nums">{a.done + a.failed} / {a.total}</span></span>
                  <span role="progressbar" aria-label={`${a.buildingName} okuması`} aria-valuenow={a.done + a.failed} aria-valuemin={0} aria-valuemax={a.total} className="h-2 overflow-hidden rounded-full bg-muted"><span className="block h-full rounded-full bg-primary transition-[width]" style={{ width: `${((a.done + a.failed) / a.total) * 100}%` }} /></span>
                  <span className="text-sm text-muted-foreground">{a.modemOnline ? (a.currentMeter ? `${a.currentMeter} okunuyor` : 'Sırada') : 'Modem çevrimdışı, bağlanınca devam eder'}{a.failed > 0 && `, ${a.failed} sayaç okunamadı`}</span>
                </Link>
              </li>
            ))}
          </Panel>
          {can('terms.view') && (
            <Panel title="Onay bekleyen dönemler" empty={d.waitingTerms.length === 0 && 'Onay bekleyen dönem yok.'}>
              {d.waitingTerms.map((t) => (
                <li key={t.id}>
                  <Link to={`/donemler/${t.id}`} className="flex items-center justify-between gap-3 px-5 py-3 hover:bg-muted/50">
                    <span><span className="font-medium">{t.name}</span><span className="block text-sm text-muted-foreground">{place(t)}, {formatDate(t.createdAt)}</span></span>
                    <span className="tabular-nums">{t.invoiceTotal ? formatMoney(t.invoiceTotal) : ''}</span>
                  </Link>
                </li>
              ))}
            </Panel>
          )}
        </div>
        {d.meters > 0 && problems + d.unread === 0 && <p className="flex items-center gap-2 text-muted-foreground"><Check className="size-4 text-primary" />Bütün sayaçlar bu dönem okundu.</p>}
      </>}
    </States>
  )
}

function Panel({ title, empty, children }: { title: string; empty: string | false; children: ReactNode }) {
  return (
    <section className="overflow-hidden rounded-2xl border bg-card">
      <h2 className="border-b px-5 py-3 font-semibold">{title}</h2>
      {empty ? <p className="px-5 py-6 text-muted-foreground">{empty}</p> : <ul className="divide-y">{children}</ul>}
    </section>
  )
}

export function HomePage({ me }: { me: Me }) {
  return (
    <>
      <PageHeader title={me.isActing ? me.resellerName! : `Merhaba, ${me.fullName}`} />
      {me.resellerId && me.permissions.includes('buildings.view') && <ResellerHome me={me} />}
      {me.resellerId && <section className="grid gap-3"><h2 className="text-lg font-semibold">Paketiniz</h2><PackageCards /></section>}
      {!me.resellerId && me.permissions.includes('resellers.view') && <ResellerUsage />}
    </>
  )
}
