import type { ReactNode } from 'react'
import { Link, Route, Routes, useLocation } from 'react-router'
import { Layout } from '@/components/app/layout'
import { Button } from '@/components/ui/button'
import { useMe } from '@/lib/hooks'
import { ChangePasswordPage, ForgotPage, LoginPage, ResetPage, SignUpPage } from '@/pages/auth'
import { BuildingPage } from '@/pages/building'
import { HomePage } from '@/pages/home'
import { LogsPage, ProblemsPage, ReportsPage } from '@/pages/monitor'
import { ModemsPage } from '@/pages/modems'
import { BuildingFormPage, PropertiesPage, SiteFormPage, SitePage } from '@/pages/properties'
import { ResellerFormPage, ResellersPage } from '@/pages/resellers'
import { RolesPage } from '@/pages/roles'
import { TermFormPage, TermPage, TermsPage } from '@/pages/terms'
import { UsersPage } from '@/pages/users'

const Empty = ({ text }: { text: string }) => (
  <div className="grid justify-items-center gap-4 py-24 text-center">
    <p className="text-lg">{text}</p>
    <Button asChild variant="outline"><Link to="/">Ana sayfaya dön</Link></Button>
  </div>
)

export default function App() {
  const { pathname } = useLocation()
  const { data: me, error, isPending, refetch } = useMe()
  if (pathname === '/sifre-belirle') return <Routes><Route path="/sifre-belirle" element={<ResetPage />} /><Route path="*" element={null} /></Routes>
  if (error) return <div className="grid min-h-svh place-content-center gap-4 p-6 text-center"><p>{error.message}</p><Button onClick={() => refetch()}>Tekrar dene</Button></div>
  if (isPending) return null
  if (!me) return <Routes><Route path="/sifremi-unuttum" element={<ForgotPage />} /><Route path="/hesap-olustur" element={<SignUpPage />} /><Route path="*" element={<LoginPage />} /></Routes>
  if (me.mustChangePassword && !me.isActing) return <ChangePasswordPage me={me} forced />

  const guard = (permission: string, page: ReactNode) => (me.permissions.includes(permission) ? page : <Empty text="Bu sayfa için yetkiniz yok." />)
  return (
    <Routes>
      <Route path="/sifre-degistir" element={<ChangePasswordPage me={me} />} />
      <Route element={<Layout me={me} />}>
        <Route index element={<HomePage me={me} />} />
        <Route path="/binalar" element={guard('buildings.view', <PropertiesPage />)} />
        <Route path="/binalar/yeni" element={guard('buildings.create', <BuildingFormPage />)} />
        <Route path="/binalar/:id" element={guard('buildings.view', <BuildingPage />)} />
        <Route path="/binalar/:id/duzenle" element={guard('buildings.update', <BuildingFormPage />)} />
        <Route path="/siteler/yeni" element={guard('buildings.create', <SiteFormPage />)} />
        <Route path="/siteler/:id" element={guard('buildings.view', <SitePage />)} />
        <Route path="/siteler/:id/duzenle" element={guard('buildings.update', <SiteFormPage />)} />
        <Route path="/modemler" element={guard('modems.view', <ModemsPage />)} />
        <Route path="/donemler" element={guard('terms.view', <TermsPage />)} />
        <Route path="/donemler/yeni" element={guard('terms.create', <TermFormPage />)} />
        <Route path="/donemler/:id" element={guard('terms.view', <TermPage />)} />
        <Route path="/sorunlu-sayaclar" element={guard('buildings.view', <ProblemsPage />)} />
        <Route path="/raporlar" element={guard('reports.view', <ReportsPage />)} />
        <Route path="/kayitlar" element={me.permissions.includes('events.view') || me.permissions.includes('audit.view') ? <LogsPage /> : <Empty text="Bu sayfa için yetkiniz yok." />} />
        <Route path="/bayiler" element={guard('resellers.view', <ResellersPage />)} />
        <Route path="/bayiler/yeni" element={guard('resellers.create', <ResellerFormPage />)} />
        <Route path="/bayiler/:id" element={guard('resellers.update', <ResellerFormPage />)} />
        <Route path="/kullanicilar" element={guard('users.view', <UsersPage />)} />
        <Route path="/roller" element={guard('roles.view', <RolesPage />)} />
        <Route path="/bayi-bilgileri" element={guard('profile.view', <ResellerFormPage own />)} />
        <Route path="*" element={<Empty text="Sayfa bulunamadı." />} />
      </Route>
    </Routes>
  )
}
