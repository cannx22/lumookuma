import { useQuery } from '@tanstack/react-query'
import { Eye, Pencil, Plus, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { ConfirmDialog, DataList, PageHeader } from '@/components/app/common'
import { SubmitButton, TextField } from '@/components/app/form'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Label } from '@/components/ui/label'
import { Sheet, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from '@/components/ui/sheet'
import { api, type PermissionInfo, type Role } from '@/lib/api'
import { useCan, useSubmit } from '@/lib/hooks'

export function RolesPage() {
  const can = useCan()
  const { data, error } = useQuery({ queryKey: ['roles'], queryFn: () => api<Role[]>('GET', 'roles') })
  const [editing, setEditing] = useState<Role | 'new' | null>(null)
  const [deleting, setDeleting] = useState<Role | null>(null)
  const { busy, run } = useSubmit(['roles'])
  return (
    <>
      <PageHeader title="Roller" description="Bir rol, kullanıcının hangi işlemleri yapabileceğini belirler.">
        {can('roles.create') && <Button onClick={() => setEditing('new')}><Plus />Rol ekle</Button>}
      </PageHeader>
      <DataList rows={data} error={error} empty="Henüz rol yok."
        columns={[
          { header: 'Rol', cell: (r) => <span className="font-medium">{r.name}</span> },
          { header: 'Yetki', cell: (r) => r.isSystem ? 'Tüm yetkiler' : `${r.permissions.length} yetki` },
          { header: 'Kullanıcı', numeric: true, cell: (r) => r.userCount },
        ]}
        actions={(r) => (
          <div className="flex justify-end gap-1">
            <Button variant="ghost" size="icon" aria-label={`${r.name} rolünü ${r.isSystem || !can('roles.update') ? 'görüntüle' : 'düzenle'}`} onClick={() => setEditing(r)}>{r.isSystem || !can('roles.update') ? <Eye /> : <Pencil />}</Button>
            {!r.isSystem && can('roles.delete') && <Button variant="ghost" size="icon" aria-label={`${r.name} rolünü sil`} onClick={() => setDeleting(r)}><Trash2 /></Button>}
          </div>
        )} />
      {editing && <RoleSheet role={editing === 'new' ? null : editing} readOnly={editing !== 'new' && (editing.isSystem || !can('roles.update'))} onClose={() => setEditing(null)} />}
      <ConfirmDialog open={!!deleting} onClose={() => setDeleting(null)} busy={busy} title="Rol silinsin mi?" confirm="Rolü sil"
        description={<><strong>{deleting?.name}</strong> rolü kalıcı olarak silinir.</>}
        onConfirm={() => run(() => api('DELETE', `roles/${deleting!.id}`), () => setDeleting(null), 'Rol silindi.')} />
    </>
  )
}

function RoleSheet({ role, readOnly, onClose }: { role: Role | null; readOnly: boolean; onClose: () => void }) {
  const can = useCan()
  const { data: catalog } = useQuery({ queryKey: ['permission-catalog'], queryFn: () => api<PermissionInfo[]>('GET', 'roles/permissions') })
  const { busy, errors, run } = useSubmit(['roles', 'me'])
  const [name, setName] = useState(role?.name ?? '')
  const [selected, setSelected] = useState(new Set(role?.permissions))
  const groups = [...new Set(catalog?.map((p) => p.group))]
  const toggle = (names: string[], on: boolean) => {
    const next = new Set(selected)
    for (const n of names) {
      if (on) next.add(n)
      else next.delete(n)
    }
    setSelected(next)
  }
  return (
    <Sheet open onOpenChange={(o) => !o && !busy && onClose()}>
      <SheetContent className="w-full gap-0 data-[side=right]:sm:max-w-lg">
        <SheetHeader>
          <SheetTitle>{readOnly ? role!.name : role ? 'Rolü düzenle' : 'Rol ekle'}</SheetTitle>
          <SheetDescription>{role?.isSystem ? 'Yönetici rolü her zaman tüm yetkilere sahiptir ve değiştirilemez.' : 'Değişiklikler bu roldeki kullanıcılar için hemen geçerli olur.'}</SheetDescription>
        </SheetHeader>
        <form className="flex min-h-0 flex-1 flex-col" onSubmit={(e) => {
          e.preventDefault()
          const body = { name, permissions: [...selected] }
          run(() => role ? api('PUT', `roles/${role.id}`, body) : api('POST', 'roles', body), onClose, 'Rol kaydedildi.')
        }}>
          <div className="grid min-h-0 flex-1 content-start gap-5 overflow-y-auto px-4 pb-4">
            {!readOnly && <TextField label="Rol adı" value={name} onChange={setName} error={errors.name} required />}
            {groups.map((g) => {
              const items = catalog!.filter((p) => p.group === g)
              const allowed = items.filter((p) => can(p.name)).map((p) => p.name)
              const all = allowed.length > 0 && allowed.every((n) => selected.has(n))
              return (
                <fieldset key={g} disabled={readOnly} className="grid gap-1">
                  <div className="flex items-center justify-between border-b pb-2">
                    <legend className="font-medium">{g}</legend>
                    {!readOnly && <Button type="button" variant="link" size="sm" onClick={() => toggle(allowed, !all)}>{all ? 'Hiçbirini seçme' : 'Hepsini seç'}</Button>}
                  </div>
                  {items.map((p) => (
                    <Label key={p.name} className="min-h-10 font-normal">
                      <Checkbox checked={selected.has(p.name)} disabled={readOnly || !can(p.name)} onCheckedChange={(c) => toggle([p.name], c === true)} />{p.label}
                    </Label>
                  ))}
                </fieldset>
              )
            })}
          </div>
          {!readOnly && <SheetFooter className="flex-row justify-end border-t"><Button type="button" variant="outline" onClick={onClose} disabled={busy}>Vazgeç</Button><SubmitButton busy={busy}>Kaydet</SubmitButton></SheetFooter>}
        </form>
      </SheetContent>
    </Sheet>
  )
}
