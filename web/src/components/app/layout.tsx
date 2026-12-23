import { useQueryClient } from '@tanstack/react-query'
import { Building2, ChartColumn, ChevronsUpDown, CircleAlert, IdCard, KeyRound, LayoutDashboard, LogOut, ReceiptText, Router, ScrollText, ShieldCheck, Store, Undo2, Users } from 'lucide-react'
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Sidebar, SidebarContent, SidebarFooter, SidebarGroup, SidebarGroupContent, SidebarGroupLabel, SidebarHeader, SidebarInset, SidebarMenu, SidebarMenuButton, SidebarMenuItem, SidebarProvider, SidebarTrigger, useSidebar } from '@/components/ui/sidebar'
import { api, type Me } from '@/lib/api'
import { useSubmit } from '@/lib/hooks'
import { subscriptionText, usePackage } from '@/pages/package'

type NavItem = { to: string; also?: string; label: string; icon: typeof Users; permission: string | string[] | null }
const groups: { label: string | null; items: NavItem[] }[] = [
  {
    label: null,
    items: [
      { to: '/', label: 'Ana sayfa', icon: LayoutDashboard, permission: null },
      { to: '/binalar', also: '/siteler', label: 'Binalar', icon: Building2, permission: 'buildings.view' },
      { to: '/donemler', label: 'Dönemler', icon: ReceiptText, permission: 'terms.view' },
      { to: '/modemler', label: 'Modemler', icon: Router, permission: 'modems.view' },
      { to: '/sorunlu-sayaclar', label: 'Sorunlu sayaçlar', icon: CircleAlert, permission: 'buildings.view' },
      { to: '/raporlar', label: 'Raporlar', icon: ChartColumn, permission: 'reports.view' },
      { to: '/kayitlar', label: 'Olay kayıtları', icon: ScrollText, permission: ['events.view', 'audit.view'] },
    ],
  },
  {
    label: 'Yönetim',
    items: [
      { to: '/bayiler', label: 'Bayiler', icon: Store, permission: 'resellers.view' },
      { to: '/kullanicilar', label: 'Kullanıcılar', icon: Users, permission: 'users.view' },
      { to: '/roller', label: 'Roller', icon: ShieldCheck, permission: 'roles.view' },
      { to: '/bayi-bilgileri', label: 'Bayi bilgileri', icon: IdCard, permission: 'profile.view' },
    ],
  },
]

export function Logo({ dark = false }: { dark?: boolean }) {
  return (
    <span className="flex items-center gap-2.5">
      <img src="/favicon.svg" alt="" className="size-8" />
      <span className={`text-lg font-semibold tracking-tight ${dark ? 'text-white' : ''}`}>Lumo Okuma</span>
    </span>
  )
}

function Nav({ me }: { me: Me }) {
  const { setOpenMobile } = useSidebar()
  const { pathname } = useLocation()
  return (
    <SidebarContent>
      {groups.map((g, i) => {
        const items = g.items.filter((x) => !x.permission || [x.permission].flat().some((p) => me.permissions.includes(p)))
        if (items.length === 0) return null
        return (
          <SidebarGroup key={i}>
            {g.label && <SidebarGroupLabel>{g.label}</SidebarGroupLabel>}
            <SidebarGroupContent>
              <SidebarMenu className="gap-1">
                {items.map((x) => {
                  const active = x.to === '/' ? pathname === '/' : pathname.startsWith(x.to) || (!!x.also && pathname.startsWith(x.also))
                  return (
                    <SidebarMenuItem key={x.to}>
                      <SidebarMenuButton asChild isActive={active} className="h-10 px-3 [&>svg]:data-[active=true]:text-sidebar-primary">
                        <NavLink to={x.to} onClick={() => setOpenMobile(false)}><x.icon /><span>{x.label}</span></NavLink>
                      </SidebarMenuButton>
                    </SidebarMenuItem>
                  )
                })}
              </SidebarMenu>
            </SidebarGroupContent>
          </SidebarGroup>
        )
      })}
    </SidebarContent>
  )
}

function SubscriptionBanner() {
  const { data } = usePackage()
  const text = data && subscriptionText(data)
  if (!text) return null
  return <p role="status" className={`px-4 py-2 text-sm sm:px-8 ${data.state === 'endingSoon' ? 'bg-amber-100 text-amber-950' : 'bg-red-100 text-red-950'}`}>{text}</p>
}

export function Layout({ me }: { me: Me }) {
  const qc = useQueryClient()
  const navigate = useNavigate()
  const { run, busy } = useSubmit()
  // Hesap değişince önceki bayinin önbellekteki verisi ekranda kalmamalı.
  const reset = async () => {
    navigate('/')
    await qc.resetQueries()
  }
  return (
    <SidebarProvider>
      <Sidebar>
        <SidebarHeader className="px-4 py-5"><Logo dark /></SidebarHeader>
        <Nav me={me} />
        <SidebarFooter className="p-3">
          <DropdownMenu>
            <DropdownMenuTrigger asChild>
              <button className="flex w-full items-center gap-3 rounded-lg p-2 text-left outline-none hover:bg-sidebar-accent focus-visible:ring-2 focus-visible:ring-sidebar-ring">
                <span className="min-w-0 flex-1">
                  <span className="block truncate text-sm font-medium text-white">{me.fullName}</span>
                  <span className="block truncate text-xs opacity-75">{me.resellerName ?? 'Sistem yöneticisi'}</span>
                </span>
                <ChevronsUpDown className="size-4 opacity-60" />
              </button>
            </DropdownMenuTrigger>
            <DropdownMenuContent align="start" className="w-56">
              <DropdownMenuItem onSelect={() => navigate('/sifre-degistir')}><KeyRound />Şifre değiştir</DropdownMenuItem>
              <DropdownMenuItem onSelect={() => run(() => api('POST', 'auth/logout'), reset)}><LogOut />Çıkış yap</DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
        </SidebarFooter>
      </Sidebar>
      <SidebarInset className="min-w-0">
        {me.isActing && (
          <div className="flex flex-wrap items-center justify-between gap-2 bg-amber-100 px-4 py-2 text-sm text-amber-950 sm:px-8">
            <span><strong>{me.resellerName}</strong> hesabını görüntülüyorsunuz.</span>
            <Button size="sm" variant="outline" disabled={busy} onClick={() => run(() => api('DELETE', 'auth/switch-reseller'), reset)}><Undo2 />Yönetici hesabına dön</Button>
          </div>
        )}
        {me.resellerId && <SubscriptionBanner />}
        <header className="flex items-center gap-2 border-b bg-card px-3 py-2 md:hidden"><SidebarTrigger aria-label="Menü" className="size-10" /><Logo /></header>
        <div className="mx-auto grid w-full max-w-6xl content-start gap-6 p-4 sm:p-8"><Outlet /></div>
      </SidebarInset>
    </SidebarProvider>
  )
}
