import { useQuery } from '@tanstack/react-query'
import { ArrowRight, Store, Users } from 'lucide-react'
import { Link } from 'react-router'
import { PageHeader } from '@/components/app/common'
import { api, type Me, type Paged } from '@/lib/api'
import { PackageCards } from './package'

function Stat({ to, label, path, icon: Icon }: { to: string; label: string; path: string; icon: typeof Users }) {
  const { data, error } = useQuery({ queryKey: [path, 'count'], queryFn: () => api<Paged<unknown>>('GET', `${path}?pageSize=1`) })
  return (
    <Link to={to} className="group grid gap-4 rounded-2xl border bg-card p-5 transition-colors hover:border-primary/50">
      <span className="flex items-center justify-between text-muted-foreground"><span className="flex items-center gap-2"><Icon className="size-4" />{label}</span><ArrowRight className="size-4 transition-transform group-hover:translate-x-0.5" /></span>
      <span className="text-4xl font-semibold tracking-tight tabular-nums">{error ? '—' : (data?.total ?? '…')}</span>
    </Link>
  )
}

export function HomePage({ me }: { me: Me }) {
  return (
    <>
      <PageHeader title={me.isActing ? me.resellerName! : `Merhaba, ${me.fullName}`} />
      {me.resellerId && <PackageCards />}
      <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
        {me.permissions.includes('resellers.view') && <Stat to="/bayiler" label="Bayi" path="resellers" icon={Store} />}
        {me.permissions.includes('users.view') && <Stat to="/kullanicilar" label="Kullanıcı" path="users" icon={Users} />}
      </div>
    </>
  )
}
