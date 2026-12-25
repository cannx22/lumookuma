import { useQuery } from '@tanstack/react-query'
import { Activity, Building2, ChevronRight, CircleAlert, DoorOpen, Gauge, Plus, RadioTower, Router, Store, UserPlus, Warehouse } from 'lucide-react'
import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { HomeCharts } from '@/components/app/charts'
import { Fact, Facts, Meterbar, PageHeader, States } from '@/components/app/common'
import { Button } from '@/components/ui/button'
import { api, type BuildingReport, type Dashboard, type Me, type Overview, type Totals } from '@/lib/api'
import { formatDate, formatMoney, formatNumber } from '@/lib/hooks'
import { ReportFacts, ResellerUsage } from './monitor'
import { PackageCards } from './package'

const place = (x: { siteName: string | null; buildingName: string }) => (x.siteName ? `${x.siteName}, ${x.buildingName}` : x.buildingName)

/** Yönetici bütün bayilerin, bayi yalnız kendi toplamlarını görür; ikisi de aynı düzendedir. */
function Summary({ t, resellers }: { t: Totals; resellers?: number }) {
  const small = (text: string) => <span className="block text-sm font-normal tracking-normal text-muted-foreground">{text}</span>
  return (
    <Facts>
      {resellers !== undefined && <Fact label="Bayi" icon={Store} big>{formatNumber(resellers)}</Fact>}
      <Fact label="Site" icon={Warehouse} big>{formatNumber(t.sites)}</Fact>
      <Fact label="Bina" icon={Building2} big>{formatNumber(t.buildings)}</Fact>
      <Fact label="Daire" icon={DoorOpen} big>{formatNumber(t.flats)}</Fact>
      <Fact label="Sayaç" icon={Gauge} big>{formatNumber(t.meters)}</Fact>
      <Fact label="Modem" icon={Router} big>{formatNumber(t.modems)}</Fact>
      <Fact label="Aktif modem" icon={RadioTower} big>{formatNumber(t.modemsOnline)}{t.modems > t.modemsOnline && small(`${formatNumber(t.modems - t.modemsOnline)} pasif`)}</Fact>
      <Fact label="Son 24 saatte okuma" icon={Activity} big>{formatNumber(t.readingsLastDay)}</Fact>
      {resellers === undefined && <Fact label="Sorunlu sayaç" icon={CircleAlert} big>{formatNumber(t.defective + t.warnings)}</Fact>}
    </Facts>
  )
}

function AdminHome({ me }: { me: Me }) {
  const { data: d, error } = useQuery({ queryKey: ['overview'], queryFn: () => api<Overview>('GET', 'overview'), refetchInterval: 20_000 })
  return (
    <>
      <States error={error} loading={!d}>
        {d && <>
          {d.pendingResellers > 0 && (
            <Link to="/bayiler" className="flex items-center gap-3 rounded-xl bg-warn-soft px-5 py-4 font-medium hover:underline"><UserPlus className="size-5 shrink-0 text-warn" />{d.pendingResellers} firma hesap onayı bekliyor<ChevronRight className="ml-auto size-4" /></Link>
          )}
          <Summary t={d.totals} resellers={d.resellers} />
          {d.totals.meters > 0 && <HomeCharts t={d.totals} admin />}
        </>}
      </States>
      <ResellerUsage me={me} />
    </>
  )
}

/** Bu yılın onaylı dönemleri. */
function YearSummary() {
  const year = new Date().getFullYear()
  const { data } = useQuery({ queryKey: ['report', 'year', year], queryFn: () => api<BuildingReport[]>('GET', `reports/buildings?from=${year}-01-01&to=${year}-12-31`) })
  if (!data?.length) return null
  return (
    <section className="grid gap-3">
      <div className="flex items-baseline justify-between gap-3"><h2 className="font-semibold">{year} faturaları</h2><Link to="/raporlar" className="text-sm text-muted-foreground underline-offset-4 hover:underline">Raporu aç</Link></div>
      <ReportFacts rows={data} />
    </section>
  )
}

function ResellerHome({ me }: { me: Me }) {
  const { data: d, error } = useQuery({ queryKey: ['dashboard'], queryFn: () => api<Dashboard>('GET', 'dashboard'), refetchInterval: (q) => (q.state.data?.active.length ? 3_000 : 20_000) })
  const can = (p: string) => me.permissions.includes(p)
  return (
    <States error={error} loading={!d}>
      {d && <>
        {d.totals.buildings > 0 && <Summary t={d.totals} />}
        {d.totals.meters > 0 ? <HomeCharts t={d.totals} admin={false} /> : (
          <section className="grid justify-items-start gap-4 rounded-xl border p-6">
            <div><h2 className="text-lg font-semibold">Binanızı ekleyerek başlayın</h2><p className="mt-1 max-w-prose text-muted-foreground">Binayı ve dairelerini oluşturun, sayaçları girin, sonra binanın sayfasından modemini bağlayın. Okuma kendiliğinden başlar.</p></div>
            {can('buildings.create') && <Button asChild><Link to="/binalar/yeni"><Plus />Bina ekle</Link></Button>}
          </section>
        )}
        {d.active.length + d.waitingTerms.length === 0 ? d.totals.meters > 0 && <p className="text-muted-foreground">Şu anda süren okuma veya onay bekleyen dönem yok.</p> : <div className="grid items-start gap-6 lg:grid-cols-2">
          <Panel title="Süren okumalar" note={can('modems.view') && <Link to="/modemler" className="underline-offset-4 hover:underline">{d.totals.modemsOnline} / {d.totals.modems} modem aktif</Link>} empty={d.active.length === 0 && 'Şu anda okunan bina yok.'}>
            {d.active.map((a) => (
              <li key={a.buildingId}>
                <Link to={`/binalar/${a.buildingId}`} className="grid gap-2 px-5 py-3 hover:bg-accent/70">
                  <span className="flex justify-between gap-3"><span className="font-medium">{place(a)}</span><span className="tabular-nums">{a.done + a.failed} / {a.total}</span></span>
                  <Meterbar label={`${a.buildingName} okuması`} value={a.done + a.failed} max={a.total} />
                  <span className="text-sm text-muted-foreground">{a.modemOnline ? (a.currentMeter ? `${a.currentMeter} okunuyor` : 'Sırada') : 'Modem pasif, bağlanınca devam eder'}{a.failed > 0 && `, ${a.failed} sayaç okunamadı`}</span>
                </Link>
              </li>
            ))}
          </Panel>
          {can('terms.view') && (
            <Panel title="Onay bekleyen dönemler" note={d.waitingTermCount > d.waitingTerms.length && <Link to="/donemler" className="underline-offset-4 hover:underline">Tümü ({d.waitingTermCount})</Link>} empty={d.waitingTerms.length === 0 && 'Onay bekleyen dönem yok.'}>
              {d.waitingTerms.map((t) => (
                <li key={t.id}>
                  <Link to={`/donemler/${t.id}`} className="flex items-center justify-between gap-3 px-5 py-3 hover:bg-accent/70">
                    <span><span className="font-medium">{t.name}</span><span className="block text-sm text-muted-foreground">{place(t)}, {formatDate(t.createdAt)}</span></span>
                    <span className="tabular-nums">{t.invoiceTotal ? formatMoney(t.invoiceTotal) : ''}</span>
                  </Link>
                </li>
              ))}
            </Panel>
          )}
        </div>}
        {can('reports.view') && <YearSummary />}
      </>}
    </States>
  )
}

function Panel({ title, note, empty, children }: { title: string; note?: ReactNode; empty: string | false; children: ReactNode }) {
  return (
    <section className="overflow-hidden rounded-xl border bg-card">
      <div className="flex items-baseline justify-between gap-3 px-5 pt-4 pb-2"><h2 className="font-semibold">{title}</h2>{note && <span className="text-sm text-muted-foreground">{note}</span>}</div>
      {empty ? <p className="px-5 pt-1 pb-5 text-muted-foreground">{empty}</p> : <ul className="striped divide-y border-t">{children}</ul>}
    </section>
  )
}

export function HomePage({ me }: { me: Me }) {
  return (
    <>
      <PageHeader title={me.isActing ? me.resellerName! : `Merhaba, ${me.fullName}`} />
      {me.resellerId && me.permissions.includes('buildings.view') && <ResellerHome me={me} />}
      {me.resellerId && <section className="grid gap-3"><h2 className="font-semibold">Paketiniz</h2><PackageCards /></section>}
      {!me.resellerId && me.permissions.includes('resellers.view') && <AdminHome me={me} />}
    </>
  )
}
