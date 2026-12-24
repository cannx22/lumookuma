import { useQuery } from '@tanstack/react-query'
import { ChevronRight, Plus } from 'lucide-react'
import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { Meterbar, PageHeader, States } from '@/components/app/common'
import { Button } from '@/components/ui/button'
import { api, type Dashboard, type Me } from '@/lib/api'
import { formatDate, formatMoney, formatNumber } from '@/lib/hooks'
import { ResellerUsage } from './monitor'
import { PackageCards } from './package'

const place = (x: { siteName: string | null; buildingName: string }) => (x.siteName ? `${x.siteName}, ${x.buildingName}` : x.buildingName)

/** Bütün sayaçların bu dönemki durumu tek çubukta; her parça kendi listesine götürür. */
function ReadingHealth({ d }: { d: Dashboard }) {
  const read = Math.max(d.meters - d.defective - d.warnings - d.unread, 0)
  const parts = [
    { label: 'Okundu', value: read, bar: 'bg-primary', to: null },
    { label: 'Uyarı veren', value: d.warnings, bar: 'bg-heat/70', to: '/sorunlu-sayaclar?durum=warning' },
    { label: 'Okunamayan sayaç', value: d.defective, bar: 'bg-bad', to: '/sorunlu-sayaclar?durum=defective' },
    { label: 'Bu dönem okunmayan', value: d.unread, bar: 'bg-[oklch(0.82_0.02_260)]', to: '/sorunlu-sayaclar?durum=unread' },
  ]
  return (
    <section aria-label="Okuma durumu" className="grid gap-5 rounded-xl border p-5 sm:p-6">
      <p className="flex flex-wrap items-baseline gap-x-3">
        <span className="text-5xl font-semibold tracking-[-0.03em] tabular-nums">{formatNumber(read)}<span className="text-muted-foreground/60">/{formatNumber(d.meters)}</span></span>
        <span className="text-lg text-muted-foreground">{read === d.meters ? 'sayacın hepsi bu dönem okundu' : 'sayaç bu dönem sorunsuz okundu'}</span>
      </p>
      <div aria-hidden className="flex h-3 gap-0.5 overflow-hidden rounded-full bg-secondary">
        {parts.filter((p) => p.value > 0).map((p) => <span key={p.label} className={`min-w-1.5 ${p.bar}`} style={{ flexGrow: p.value }} />)}
      </div>
      <ul className="-mx-2 grid grid-cols-2 gap-1 lg:grid-cols-4">
        {parts.map((p) => {
          const body = <><span className={`mt-1.5 size-2 shrink-0 rounded-full ${p.bar}`} /><span className="min-w-0"><span className="block text-sm text-muted-foreground">{p.label}</span><span className="block text-xl font-semibold tabular-nums">{formatNumber(p.value)}</span></span></>
          return <li key={p.label}>{p.to
            ? <Link to={p.to} className="group flex gap-2.5 rounded-lg px-2 py-1.5 hover:bg-muted">{body}<ChevronRight className="mt-1 ml-auto size-4 shrink-0 text-muted-foreground" /></Link>
            : <span className="flex gap-2.5 px-2 py-1.5">{body}</span>}</li>
        })}
      </ul>
    </section>
  )
}

function ResellerHome({ me }: { me: Me }) {
  const { data: d, error } = useQuery({ queryKey: ['dashboard'], queryFn: () => api<Dashboard>('GET', 'dashboard'), refetchInterval: (q) => (q.state.data?.active.length ? 3_000 : 20_000) })
  const can = (p: string) => me.permissions.includes(p)
  return (
    <States error={error} loading={!d}>
      {d && <>
        {d.meters > 0 ? <ReadingHealth d={d} /> : (
          <section className="grid justify-items-start gap-4 rounded-xl border p-6">
            <div><h2 className="text-lg font-semibold">Binanızı ekleyerek başlayın</h2><p className="mt-1 max-w-prose text-muted-foreground">Binayı ve dairelerini oluşturun, sayaçları girin, sonra binanın sayfasından modemini bağlayın. Okuma kendiliğinden başlar.</p></div>
            {can('buildings.create') && <Button asChild><Link to="/binalar/yeni"><Plus />Bina ekle</Link></Button>}
          </section>
        )}
        {d.active.length + d.waitingTerms.length === 0 ? d.meters > 0 && <p className="text-muted-foreground">Şu anda süren okuma veya onay bekleyen dönem yok. Son 24 saatte {formatNumber(d.readingsLastDay)} okuma yapıldı.</p> : <div className="grid items-start gap-6 lg:grid-cols-2">
          <Panel title="Süren okumalar" note={can('modems.view') && <Link to="/modemler" className="underline-offset-4 hover:underline">{d.modemsOnline} / {d.modems} modem çevrimiçi</Link>} empty={d.active.length === 0 && `Şu anda okunan bina yok. Son 24 saatte ${formatNumber(d.readingsLastDay)} okuma yapıldı.`}>
            {d.active.map((a) => (
              <li key={a.buildingId}>
                <Link to={`/binalar/${a.buildingId}`} className="grid gap-2 px-5 py-3 hover:bg-muted">
                  <span className="flex justify-between gap-3"><span className="font-medium">{place(a)}</span><span className="tabular-nums">{a.done + a.failed} / {a.total}</span></span>
                  <Meterbar label={`${a.buildingName} okuması`} value={a.done + a.failed} max={a.total} />
                  <span className="text-sm text-muted-foreground">{a.modemOnline ? (a.currentMeter ? `${a.currentMeter} okunuyor` : 'Sırada') : 'Modem çevrimdışı, bağlanınca devam eder'}{a.failed > 0 && `, ${a.failed} sayaç okunamadı`}</span>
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
      {!me.resellerId && me.permissions.includes('resellers.view') && <ResellerUsage me={me} />}
    </>
  )
}
