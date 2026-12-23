import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { KeyRound, MoreHorizontal, Pencil, Plus, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { ActiveBadge, ConfirmDialog, CredentialsDialog, DataList, PageHeader, SearchBox } from '@/components/app/common'
import { SelectField, SubmitButton, TextField } from '@/components/app/form'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import { api, type Paged, type Role, type User } from '@/lib/api'
import { formatDate, useCan, useDebounced, useMe, useSubmit } from '@/lib/hooks'

type Modal = { kind: 'edit'; user: User | null } | { kind: 'password' | 'delete'; user: User } | null

export function UsersPage() {
  const can = useCan()
  const { data: me } = useMe()
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const term = useDebounced(search)
  const [modal, setModal] = useState<Modal>(null)
  const [credentials, setCredentials] = useState<{ email: string; password: string } | null>(null)
  const { busy, run } = useSubmit(['users', 'roles'])
  const { data, error } = useQuery({
    queryKey: ['users', term, page],
    queryFn: () => api<Paged<User>>('GET', `users?page=${page}&search=${encodeURIComponent(term)}`),
    placeholderData: keepPreviousData,
  })
  const close = () => setModal(null)
  return (
    <>
      <PageHeader title="Kullanıcılar" description="Hesaba girebilen kişiler ve rolleri.">
        {can('users.create') && <Button onClick={() => setModal({ kind: 'edit', user: null })}><Plus />Kullanıcı ekle</Button>}
      </PageHeader>
      <SearchBox value={search} onChange={(v) => { setSearch(v); setPage(1) }} placeholder="Ad, e-posta veya telefon ara" />
      <DataList rows={data?.items} total={data?.total} page={page} onPage={setPage} error={error}
        empty={term ? 'Aramanıza uyan kullanıcı yok.' : 'Henüz kullanıcı yok.'}
        columns={[
          { header: 'Kullanıcı', cell: (u) => <><div className="font-medium">{u.fullName}</div><div className="break-all text-muted-foreground">{u.email}</div></> },
          { header: 'Rol', cell: (u) => u.roleName },
          { header: 'Telefon', cell: (u) => u.phone ?? '—' },
          { header: 'Son giriş', cell: (u) => u.lastLoginAt ? formatDate(u.lastLoginAt, true) : 'Hiç girmedi' },
          { header: 'Durum', cell: (u) => <ActiveBadge active={u.isActive} /> },
        ]}
        actions={(u) => (can('users.update') || can('users.set-password') || can('users.delete')) && (
          <DropdownMenu>
            <DropdownMenuTrigger asChild><Button variant="ghost" size="icon" aria-label={`${u.fullName} için işlemler`}><MoreHorizontal /></Button></DropdownMenuTrigger>
            <DropdownMenuContent align="end" className="w-44">
              {can('users.update') && <DropdownMenuItem onSelect={() => setModal({ kind: 'edit', user: u })}><Pencil />Düzenle</DropdownMenuItem>}
              {u.id !== me?.id && can('users.set-password') && <DropdownMenuItem onSelect={() => setModal({ kind: 'password', user: u })}><KeyRound />Şifre belirle</DropdownMenuItem>}
              {u.id !== me?.id && can('users.delete') && <DropdownMenuItem variant="destructive" onSelect={() => setModal({ kind: 'delete', user: u })}><Trash2 />Sil</DropdownMenuItem>}
            </DropdownMenuContent>
          </DropdownMenu>
        )} />
      {modal?.kind === 'edit' && <UserDialog user={modal.user} self={modal.user?.id === me?.id} onClose={close} onCreated={setCredentials} />}
      {modal?.kind === 'password' && <PasswordDialog user={modal.user} onClose={close} />}
      <ConfirmDialog open={modal?.kind === 'delete'} onClose={close} busy={busy} title="Kullanıcı silinsin mi?" confirm="Kullanıcıyı sil"
        description={<><strong>{modal?.user?.fullName}</strong> bir daha giriş yapamaz.</>}
        onConfirm={() => run(() => api('DELETE', `users/${modal!.user!.id}`), close, 'Kullanıcı silindi.')} />
      <CredentialsDialog value={credentials} onClose={() => setCredentials(null)} />
    </>
  )
}

function UserDialog({ user, self, onClose, onCreated }: { user: User | null; self: boolean; onClose: () => void; onCreated: (c: { email: string; password: string }) => void }) {
  const { data: roles } = useQuery({ queryKey: ['roles'], queryFn: () => api<Role[]>('GET', 'roles') })
  const { busy, errors, run } = useSubmit(['users', 'roles', 'me'])
  const [f, set] = useState({ fullName: user?.fullName ?? '', email: user?.email ?? '', phone: user?.phone ?? '', roleId: user?.roleId ?? '', isActive: user?.isActive ?? true })
  const patch = (p: Partial<typeof f>) => set({ ...f, ...p })
  const options = roles?.map((r) => ({ value: r.id, label: r.name })) ?? (user ? [{ value: user.roleId, label: user.roleName }] : [])
  return (
    <Dialog open onOpenChange={(o) => !o && !busy && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{user ? 'Kullanıcıyı düzenle' : 'Kullanıcı ekle'}</DialogTitle>
          <DialogDescription>{user ? user.email : 'Kaydettiğinizde geçici bir şifre oluşturulur.'}</DialogDescription>
        </DialogHeader>
        <form className="grid gap-4" onSubmit={(e) => {
          e.preventDefault()
          const body = { ...f, roleId: f.roleId || '00000000-0000-0000-0000-000000000000' }
          if (user) run(() => api('PUT', `users/${user.id}`, body), onClose, 'Kullanıcı kaydedildi.')
          else run(() => api<{ temporaryPassword: string }>('POST', 'users', body), (r) => { onClose(); onCreated({ email: f.email.trim().toLowerCase(), password: r.temporaryPassword }) })
        }}>
          <TextField label="Ad soyad" value={f.fullName} onChange={(fullName) => patch({ fullName })} error={errors.fullName} required />
          <TextField label="E-posta" type="email" value={f.email} onChange={(email) => patch({ email })} error={errors.email} required />
          <TextField label="Telefon" optional type="tel" value={f.phone} onChange={(phone) => patch({ phone })} error={errors.phone} />
          <SelectField label="Rol" value={f.roleId} onChange={(roleId) => patch({ roleId })} options={options} error={errors.roleId} disabled={self} hint={self ? 'Kendi rolünüzü değiştiremezsiniz.' : undefined} />
          {user && !self && <Label className="justify-between rounded-lg border p-3">Hesap aktif<Switch checked={f.isActive} onCheckedChange={(isActive) => patch({ isActive })} /></Label>}
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose} disabled={busy}>Vazgeç</Button>
            <SubmitButton busy={busy}>Kaydet</SubmitButton>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function PasswordDialog({ user, onClose }: { user: User; onClose: () => void }) {
  const { busy, errors, run } = useSubmit(['users'])
  const [password, setPassword] = useState('')
  return (
    <Dialog open onOpenChange={(o) => !o && !busy && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Şifre belirle</DialogTitle>
          <DialogDescription>{user.fullName} tüm cihazlardan çıkarılır ve ilk girişinde bu şifreyi değiştirir.</DialogDescription>
        </DialogHeader>
        <form className="grid gap-4" onSubmit={(e) => {
          e.preventDefault()
          run(() => api('PUT', `users/${user.id}/password`, { password }), onClose, 'Şifre belirlendi.')
        }}>
          <TextField label="Yeni şifre" type="password" autoComplete="new-password" hint="En az 8 karakter; büyük harf, küçük harf ve rakam." error={errors.password} value={password} onChange={setPassword} required autoFocus />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose} disabled={busy}>Vazgeç</Button>
            <SubmitButton busy={busy}>Şifreyi belirle</SubmitButton>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
