import { Building2, ChartColumn, ChevronsUpDown, CircleAlert, IdCard, KeyRound, LayoutDashboard, LogOut, ReceiptText, Router, ScrollText, Search, ShieldCheck, Store, Undo2, Users } from 'lucide-react'
import { useEffect, useState } from 'react'
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Sidebar, SidebarContent, SidebarFooter, SidebarGroup, SidebarGroupContent, SidebarGroupLabel, SidebarHeader, SidebarInset, SidebarMenu, SidebarMenuButton, SidebarMenuItem, SidebarProvider, SidebarTrigger, useSidebar } from '@/components/ui/sidebar'
import { api, type Me } from '@/lib/api'
import { useBuildings, useCities, useReset, useSubmit, useSwitch, useSwitchTargets } from '@/lib/hooks'
import { subscriptionText, usePackage } from '@/pages/package'
import { Status } from './common'
import { Finder, type FinderItem } from './finder'
import { ThemeButton } from './theme-button'

type NavItem = { to: string; also?: string; label: string; icon: typeof Users; permission: string | string[] | null }
const groups: { label: string | null; items: NavItem[] }[] = [
  {
    label: null,
    items: [
      { to: '/', label: 'Ana sayfa', icon: LayoutDashboard, permission: null },
      { to: '/bayiler', label: 'Bayiler', icon: Store, permission: 'resellers.view' },
      { to: '/binalar', also: '/siteler', label: 'Binalar', icon: Building2, permission: 'buildings.view' },
      { to: '/donemler', label: 'Dönemler', icon: ReceiptText, permission: 'terms.view' },
      { to: '/modemler', label: 'Modemler', icon: Router, permission: 'modems.view' },
    ],
  },
  {
    label: 'İzleme',
    items: [
      { to: '/sorunlu-sayaclar', label: 'Sorunlu sayaçlar', icon: CircleAlert, permission: 'buildings.view' },
      { to: '/raporlar', label: 'Raporlar', icon: ChartColumn, permission: 'reports.view' },
      { to: '/kayitlar', label: 'Olay kayıtları', icon: ScrollText, permission: ['events.view', 'audit.view'] },
    ],
  },
  {
    label: 'Yönetim',
    items: [
      { to: '/kullanicilar', label: 'Kullanıcılar', icon: Users, permission: 'users.view' },
      { to: '/roller', label: 'Roller', icon: ShieldCheck, permission: 'roles.view' },
      { to: '/bayi-bilgileri', label: 'Bayi bilgileri', icon: IdCard, permission: 'profile.view' },
    ],
  },
]
const allowed = (me: Me, x: NavItem) => !x.permission || [x.permission].flat().some((p) => me.permissions.includes(p))

const productName = 'FNF Sayaç Okuma Sistemi'

export function Logo() {
  return (
    <span className="flex min-w-0 items-center gap-2.5">
      <img src="/favicon.svg" alt="" className="size-8 shrink-0" />
      <span className="min-w-0 text-[1.0625rem] leading-tight font-semibold tracking-tight text-balance text-foreground">{productName}</span>
    </span>
  )
}

/** Bayi hesabında ürünün değil bayinin adı ve logosu görünür. */
function Brand({ me }: { me: Me }) {
  if (!me.resellerName) return <Logo />
  return (
    <span className="flex min-w-0 items-center gap-2.5">
      {me.logoVersion
        ? <img src={`/api/v1/auth/logo?r=${me.resellerId}&v=${me.logoVersion}`} alt="" className="h-10 max-w-24 shrink-0 object-contain dark:rounded-md dark:bg-white dark:p-1" />
        : <span aria-hidden className="grid size-9 shrink-0 place-items-center rounded-lg bg-primary text-base font-semibold text-primary-foreground">{me.resellerName.trim().charAt(0).toLocaleUpperCase('tr')}</span>}
      <span className="line-clamp-2 min-w-0 text-[1.0625rem] leading-tight font-semibold tracking-tight break-words text-foreground" title={me.resellerName}>{me.resellerName}</span>
    </span>
  )
}

function Nav({ me }: { me: Me }) {
  const { setOpenMobile } = useSidebar()
  const { pathname } = useLocation()
  return groups.map((g, i) => {
    const items = g.items.filter((x) => allowed(me, x))
    if (items.length === 0) return null
    return (
      <SidebarGroup key={i}>
        {g.label && <SidebarGroupLabel>{g.label}</SidebarGroupLabel>}
        <SidebarGroupContent>
          <SidebarMenu className="gap-0.5">
            {items.map((x) => {
              const active = x.to === '/' ? pathname === '/' : pathname.startsWith(x.to) || (!!x.also && pathname.startsWith(x.also))
              return (
                <SidebarMenuItem key={x.to}>
                  <SidebarMenuButton asChild isActive={active} className="h-9 px-2.5 max-md:h-11 data-[active=true]:bg-card data-[active=true]:font-semibold data-[active=true]:shadow-xs data-[active=true]:ring-1 data-[active=true]:ring-border [&>svg]:text-muted-foreground [&>svg]:data-[active=true]:text-primary">
                    <NavLink to={x.to} onClick={() => setOpenMobile(false)}><x.icon /><span>{x.label}</span></NavLink>
                  </SidebarMenuButton>
                </SidebarMenuItem>
              )
            })}
          </SidebarMenu>
        </SidebarGroupContent>
      </SidebarGroup>
    )
  })
}

function SubscriptionBanner() {
  const { data } = usePackage()
  const text = data && subscriptionText(data)
  if (!text) return null
  return <p role="status" className={`px-4 py-2 text-sm font-medium sm:px-8 ${data.state === 'endingSoon' ? 'bg-warn-soft text-warn' : 'bg-bad-soft text-bad'}`}>{text}</p>
}

function useSwitchItems(me: Me): FinderItem[] {
  const { to } = useSwitch()
  const { data } = useSwitchTargets(me.canSwitch)
  const { data: cities } = useCities()
  return (data ?? []).map((r) => ({
    id: r.id, label: r.name, hint: cities?.find((c) => c.id === r.cityId)?.name, icon: Store, onSelect: () => { if (r.id !== me.resellerId) to(r.id) },
    badge: r.id === me.resellerId ? <Status tone="ok">Şu an buradasınız</Status> : r.isActive ? undefined : <Status tone="idle">Pasif</Status>,
  }))
}

/** Bayiler arasında sayfa değiştirmeden geçiş; yalnızca sistem yöneticisinde görünür. */
function AccountFinder({ me, onClose }: { me: Me; onClose: () => void }) {
  const { to } = useSwitch()
  const { isPending } = useSwitchTargets(me.canSwitch)
  const items = useSwitchItems(me)
  const admin: FinderItem = { id: 'admin', label: 'Yönetici hesabı', hint: 'Tüm sistem', icon: ShieldCheck, onSelect: () => { if (me.isActing) to(null) }, badge: me.isActing ? undefined : <Status tone="ok">Şu an buradasınız</Status> }
  return <Finder title="Hesap değiştir" placeholder="Bayi adı veya il yazın" loading={isPending} empty="Bu adla bayi yok." onClose={onClose} groups={[{ label: 'Bayiler', items }, { label: 'Sistem', items: [admin] }]} />
}

function QuickFinder({ me, onClose }: { me: Me; onClose: () => void }) {
  const navigate = useNavigate()
  const inReseller = !!me.resellerId && me.permissions.includes('buildings.view')
  const { data: buildings, isLoading } = useBuildings(inReseller)
  const resellers = useSwitchItems(me)
  return (
    <Finder title="Hızlı arama" placeholder={me.canSwitch ? 'Bina, bayi veya sayfa ara' : 'Bina veya sayfa ara'} loading={isLoading} empty="Eşleşen bir şey yok." onClose={onClose} groups={[
      { label: 'Binalar', items: (inReseller ? buildings ?? [] : []).map((b) => ({ id: b.id, label: b.name, hint: b.siteName ?? undefined, icon: Building2, onSelect: () => navigate(`/binalar/${b.id}`) })) },
      { label: 'Sayfalar', items: groups.flatMap((g) => g.items).filter((x) => allowed(me, x)).map((x) => ({ id: x.to, label: x.label, icon: x.icon, onSelect: () => navigate(x.to) })) },
      ...(me.canSwitch ? [{ label: 'Bayi hesabına geç', items: resellers }] : []),
    ]} />
  )
}

export function Layout({ me }: { me: Me }) {
  const navigate = useNavigate()
  const { run } = useSubmit()
  const reset = useReset()
  const account = useSwitch()
  const [open, setOpen] = useState<'search' | 'account' | null>(null)
  useEffect(() => { document.title = me.resellerName ?? productName }, [me.resellerName])
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault()
        // Açık bir form penceresinin üstüne açılıp yarım kalan işi örtmesin.
        if (!document.querySelector('[role=dialog],[role=alertdialog]')) setOpen('search')
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [])
  return (
    <SidebarProvider className="bg-sidebar">
      <Sidebar className="border-r-0! *:data-[slot=sidebar-inner]:bg-sidebar">
        <SidebarHeader className="gap-3 p-3 pt-5">
          <div className="px-2 pb-1"><Brand me={me} /></div>
          {me.canSwitch && (
            <button type="button" onClick={() => setOpen('account')} aria-label="Hesap değiştir"
              className="flex min-h-12 w-full items-center gap-2.5 rounded-lg border bg-card px-3 py-1.5 text-left shadow-xs outline-none hover:border-primary/40 focus-visible:ring-3 focus-visible:ring-ring/50">
              {me.isActing ? <Store className="size-4 shrink-0 text-primary" /> : <ShieldCheck className="size-4 shrink-0 text-primary" />}
              <span className="min-w-0 flex-1 leading-tight">
                <span className="block truncate text-sm font-semibold text-foreground">{me.isActing ? 'Hesap değiştir' : 'Yönetici hesabı'}</span>
                <span className="block truncate text-xs text-muted-foreground">{me.isActing ? 'Yönetici olarak girdiniz' : 'Bayi hesabına geç'}</span>
              </span>
              <ChevronsUpDown className="size-4 shrink-0 text-muted-foreground" />
            </button>
          )}
          <button type="button" onClick={() => setOpen('search')} aria-label="Hızlı arama"
            className="flex h-9 w-full items-center gap-2.5 rounded-lg px-2.5 text-sm text-muted-foreground outline-none hover:bg-sidebar-accent hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/50 max-md:h-11">
            <Search className="size-4" /><span className="flex-1 text-left">Hızlı arama</span><kbd className="font-sans text-xs max-md:hidden">Ctrl K</kbd>
          </button>
        </SidebarHeader>
        <SidebarContent className="gap-0"><Nav me={me} /></SidebarContent>
        <SidebarFooter className="flex-row items-center gap-1 p-3">
          <DropdownMenu>
            <DropdownMenuTrigger asChild>
              <button className="flex min-w-0 flex-1 items-center gap-3 rounded-lg px-2.5 py-2 text-left outline-none hover:bg-sidebar-accent focus-visible:ring-3 focus-visible:ring-ring/50">
                <span className="min-w-0 flex-1 leading-tight">
                  <span className="block truncate text-sm font-semibold text-foreground">{me.fullName}</span>
                  <span className="block truncate text-xs text-muted-foreground">{me.kind === 'admin' ? 'Sistem yöneticisi' : me.email}</span>
                </span>
                <ChevronsUpDown className="size-4 text-muted-foreground" />
              </button>
            </DropdownMenuTrigger>
            <DropdownMenuContent align="start" className="w-56">
              <DropdownMenuItem onSelect={() => navigate('/sifre-degistir')}><KeyRound />Şifre değiştir</DropdownMenuItem>
              <DropdownMenuItem onSelect={() => run(() => api('POST', 'auth/logout'), reset)}><LogOut />Çıkış yap</DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
          <ThemeButton />
        </SidebarFooter>
      </Sidebar>
      <SidebarInset className="min-w-0 md:my-2 md:mr-2 md:min-h-[calc(100svh-1rem)] md:rounded-2xl md:border">
        <div className="overflow-hidden md:rounded-t-2xl">
          {me.isActing && (
            <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 bg-ink px-4 py-2 text-sm text-white sm:px-8">
              <span><strong>{me.resellerName}</strong> hesabını görüntülüyorsunuz.</span>
              <Button size="sm" variant="secondary" disabled={account.busy} onClick={() => account.to(null)}><Undo2 />Yönetici hesabına dön</Button>
            </div>
          )}
          {me.resellerId && <SubscriptionBanner />}
        </div>
        <header className="sticky top-0 z-20 flex items-center gap-1 border-b bg-background/95 px-2 py-1.5 backdrop-blur md:hidden">
          <SidebarTrigger aria-label="Menü" className="size-11 shrink-0" /><Brand me={me} />
          <Button variant="ghost" size="icon" aria-label="Hızlı arama" className="ml-auto size-11 shrink-0" onClick={() => setOpen('search')}><Search /></Button>
        </header>
        <div className="mx-auto grid w-full max-w-7xl content-start gap-6 p-4 pb-12 sm:p-8 sm:pb-16"><Outlet /></div>
      </SidebarInset>
      {open === 'search' && <QuickFinder me={me} onClose={() => setOpen(null)} />}
      {open === 'account' && <AccountFinder me={me} onClose={() => setOpen(null)} />}
    </SidebarProvider>
  )
}
