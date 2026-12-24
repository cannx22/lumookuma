import { useQuery } from '@tanstack/react-query'
import { ChevronRight, Plus, UserPlus } from 'lucide-react'
import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { Fact, Facts, Meterbar, PageHeader, States } from '@/components/app/common'
import { Button } from '@/components/ui/button'
import { api, type BuildingReport, type Dashboard, type Me, type Overview, type Totals } from '@/lib/api'
import { formatDate, formatMoney, formatNumber, formatRate } from '@/lib/hooks'
import { ReportFacts, ResellerUsage } from './monitor'
import { PackageCards } from './package'

const place = (x: { siteName: string | null; buildingName: string }) => (x.siteName ? `${x.siteName}, ${x.buildingName}` : x.buildingName)

/** Bütün sayaçların bu dönemki durumu tek çubukta. Bayide her parça kendi listesine götürür. */
function ReadingHealth({ t, links }: { t: Totals; links: boolean }) {
  const parts = [
    { label: 'Sorunsuz okunan', value: Math.max(t.metersRead - t.warnings, 0), bar: 'bg-primary', to: null },
    { label: 'Uyarı veren', value: t.warnings, bar: 'bg-heat/70', to: '/sorunlu-sayaclar?durum=warning' },
    { label: 'Okunamayan sayaç', value: t.defective, bar: 'bg-bad', to: '/sorunlu-sayaclar?durum=defective' },
    { label: 'Bu dönem okunmayan', value: t.unread, bar: 'bg-[oklch(0.82_0.02_260)]', to: '/sorunlu-sayaclar?durum=unread' },
  ]
  return (
    <section aria-label="Okuma durumu" className="grid gap-5 rounded-xl border p-5 sm:p-6">
      <p className="flex flex-wrap items-baseline gap-x-3">
        <span className="text-5xl font-semibold tracking-[-0.03em] tabular-nums">{formatRate(t.metersRead, t.meters)}</span>
        <span className="text-lg text-muted-foreground">okuma oranı: {formatNumber(t.meters)} sayacın {t.metersRead === t.meters ? 'hepsi' : `${formatNumber(t.metersRead)} tanesi`} bu dönem okundu</span>
      </p>
      <div aria-hidden className="flex h-3 gap-0.5 overflow-hidden rounded-full bg-secondary">
        {parts.filter((p) => p.value > 0).map((p) => <span key={p.label} className={`min-w-1.5 ${p.bar}`} style={{ flexGrow: p.value }} />)}
      </div>
      <ul className="-mx-2 grid grid-cols-2 gap-1 lg:grid-cols-4">
        {parts.map((p) => {
          const body = <><span className={`mt-1.5 size-2 shrink-0 rounded-full ${p.bar}`} /><span className="min-w-0"><span className="block text-sm text-muted-foreground">{p.label}</span><span className="block text-xl font-semibold tabular-nums">{formatNumber(p.value)}</span></span></>
          return <li key={p.label}>{links && p.to
            ? <Link to={p.to} className="group flex gap-2.5 rounded-lg px-2 py-1.5 hover:bg-muted">{body}<ChevronRight className="mt-1 ml-auto size-4 shrink-0 text-muted-foreground" /></Link>
            : <span className="flex gap-2.5 px-2 py-1.5">{body}</span>}</li>
        })}
      </ul>
    </section>
  )
}

/** Yönetici bütün bayilerin, bayi yalnız kendi toplamlarını görür; ikisi de aynı düzendedir. */
function Summary({ t, resellers }: { t: Totals; resellers?: number }) {
  const small = (text: string) => <span className="block text-sm font-normal tracking-normal text-muted-foreground">{text}</span>
  return (
    <Facts>
      {resellers !== undefined && <Fact label="Bayi" big>{formatNumber(resellers)}</Fact>}
      <Fact label="Site" big>{formatNumber(t.sites)}</Fact>
      <Fact label="Bina" big>{formatNumber(t.buildings)}</Fact>
      <Fact label="Daire" big>{formatNumber(t.flats)}</Fact>
      <Fact label="Sayaç" big>{formatNumber(t.meters)}</Fact>
      <Fact label="Modem" big>{formatNumber(t.modems)}</Fact>
      <Fact label="Aktif modem" big>{formatNumber(t.modemsOnline)}{t.modems > t.modemsOnline && small(`${formatNumber(t.modems - t.modemsOnline)} pasif`)}</Fact>
      <Fact label="Son 24 saatte okuma" big>{formatNumber(t.readingsLastDay)}</Fact>
      {resellers === undefined && <Fact label="Sorunlu sayaç" big>{formatNumber(t.defective + t.warnings)}</Fact>}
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
          {d.totals.meters > 0 && <ReadingHealth t={d.totals} links={false} />}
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
        {d.totals.meters > 0 ? <ReadingHealth t={d.totals} links /> : (
          <section className="grid justify-items-start gap-4 rounded-xl border p-6">
            <div><h2 className="text-lg font-semibold">Binanızı ekleyerek başlayın</h2><p className="mt-1 max-w-prose text-muted-foreground">Binayı ve dairelerini oluşturun, sayaçları girin, sonra binanın sayfasından modemini bağlayın. Okuma kendiliğinden başlar.</p></div>
            {can('buildings.create') && <Button asChild><Link to="/binalar/yeni"><Plus />Bina ekle</Link></Button>}
          </section>
        )}
        {d.active.length + d.waitingTerms.length === 0 ? d.totals.meters > 0 && <p className="text-muted-foreground">Şu anda süren okuma veya onay bekleyen dönem yok.</p> : <div className="grid items-start gap-6 lg:grid-cols-2">
          <Panel title="Süren okumalar" note={can('modems.view') && <Link to="/modemler" className="underline-offset-4 hover:underline">{d.totals.modemsOnline} / {d.totals.modems} modem aktif</Link>} empty={d.active.length === 0 && 'Şu anda okunan bina yok.'}>
            {d.active.map((a) => (
              <li key={a.buildingId}>
                <Link to={`/binalar/${a.buildingId}`} className="grid gap-2 px-5 py-3 hover:bg-muted">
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
                  <Link to={`/donemler/${t.id}`} className="flex items-center justify-between gap-3 px-5 py-3 hover:bg-muted">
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
    <section className="overflow-hidden rounded-xl border">
      <div className="flex items-baseline justify-between gap-3 px-5 pt-4 pb-2"><h2 className="font-semibold">{title}</h2>{note && <span className="text-sm text-muted-foreground">{note}</span>}</div>
      {empty ? <p className="px-5 pt-1 pb-5 text-muted-foreground">{empty}</p> : <ul className="divide-y border-t">{children}</ul>}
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
