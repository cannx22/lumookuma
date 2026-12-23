import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, LogIn, MoreHorizontal, Pencil, Plus, Trash2, Upload } from 'lucide-react'
import { useRef, useState, type ReactNode } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { ActiveBadge, ConfirmDialog, CredentialsDialog, DataList, PageHeader, SearchBox } from '@/components/app/common'
import { SelectField, SubmitButton, TextField } from '@/components/app/form'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Label } from '@/components/ui/label'
import { Skeleton } from '@/components/ui/skeleton'
import { Switch } from '@/components/ui/switch'
import { accountTypes, api, resellerTypes, type Paged, type Reseller, type ResellerListItem } from '@/lib/api'
import { useCan, useCities, useDebounced, useSubmit } from '@/lib/hooks'

export function ResellersPage() {
  const can = useCan()
  const qc = useQueryClient()
  const navigate = useNavigate()
  const { data: cities } = useCities()
  const [search, setSearch] = useState('')
  const [cityId, setCityId] = useState('')
  const [page, setPage] = useState(1)
  const term = useDebounced(search)
  const [deleting, setDeleting] = useState<ResellerListItem | null>(null)
  const { busy, run } = useSubmit(['resellers'])
  const { data, error } = useQuery({
    queryKey: ['resellers', term, cityId, page],
    queryFn: () => api<Paged<ResellerListItem>>('GET', `resellers?page=${page}&search=${encodeURIComponent(term)}${cityId ? `&cityId=${cityId}` : ''}`),
    placeholderData: keepPreviousData,
  })
  return (
    <>
      <PageHeader title="Bayiler">{can('resellers.create') && <Button asChild><Link to="/bayiler/yeni"><Plus />Bayi ekle</Link></Button>}</PageHeader>
      <div className="flex flex-col gap-3 sm:flex-row">
        <SearchBox value={search} onChange={(v) => { setSearch(v); setPage(1) }} placeholder="Bayi, yetkili veya il ara" />
        <CityFilter value={cityId} onChange={(v) => { setCityId(v); setPage(1) }} cities={cities ?? []} />
      </div>
      <DataList rows={data?.items} total={data?.total} page={page} onPage={setPage} error={error}
        empty={term || cityId ? 'Aramanıza uyan bayi yok.' : 'Henüz bayi yok. "Bayi ekle" ile ilk bayiyi oluşturun.'}
        columns={[
          { header: 'Bayi', cell: (r) => <><div className="font-medium">{r.name}</div><div className="text-muted-foreground">{resellerTypes[r.type]}</div></> },
          { header: 'İl', cell: (r) => cities?.find((c) => c.id === r.cityId)?.name ?? '' },
          { header: 'Yetkili', cell: (r) => <><div>{r.contactName}</div><div className="text-muted-foreground">{r.contactPhone}</div></> },
          { header: 'Kullanıcı', cell: (r) => r.userCount },
          { header: 'Durum', cell: (r) => <ActiveBadge active={r.isActive} /> },
        ]}
        actions={(r) => (
          <DropdownMenu>
            <DropdownMenuTrigger asChild><Button variant="ghost" size="icon" aria-label={`${r.name} için işlemler`}><MoreHorizontal /></Button></DropdownMenuTrigger>
            <DropdownMenuContent align="end" className="w-48">
              {can('resellers.switch') && <DropdownMenuItem onSelect={() => run(() => api('POST', 'auth/switch-reseller', { resellerId: r.id }), async () => { navigate('/'); await qc.resetQueries() })}><LogIn />Bayi hesabına geç</DropdownMenuItem>}
              {can('resellers.update') && <DropdownMenuItem onSelect={() => navigate(`/bayiler/${r.id}`)}><Pencil />Düzenle</DropdownMenuItem>}
              {can('resellers.delete') && <DropdownMenuItem variant="destructive" onSelect={() => setDeleting(r)}><Trash2 />Sil</DropdownMenuItem>}
            </DropdownMenuContent>
          </DropdownMenu>
        )} />
      <ConfirmDialog open={!!deleting} onClose={() => setDeleting(null)} busy={busy} title="Bayi silinsin mi?" confirm="Bayiyi sil"
        description={<><strong>{deleting?.name}</strong> ve {deleting?.userCount} kullanıcısı bir daha giriş yapamaz.</>}
        onConfirm={() => run(() => api('DELETE', `resellers/${deleting!.id}`), () => setDeleting(null), 'Bayi silindi.')} />
    </>
  )
}

function CityFilter({ value, onChange, cities }: { value: string; onChange: (v: string) => void; cities: { id: number; name: string }[] }) {
  return <SelectField label="İl" className="[&>label]:sr-only sm:w-48" value={value} onChange={onChange} emptyLabel="Tüm iller" options={cities.map((c) => ({ value: String(c.id), label: c.name }))} />
}

function Section({ title, description, children }: { title: string; description?: string; children: ReactNode }) {
  return (
    <section className="grid gap-4 rounded-2xl border bg-card p-5 lg:grid-cols-[15rem_1fr] lg:gap-8">
      <div><h2 className="font-medium">{title}</h2>{description && <p className="mt-1 text-sm text-muted-foreground">{description}</p>}</div>
      <div className="grid gap-4 sm:grid-cols-2">{children}</div>
    </section>
  )
}

export function ResellerFormPage({ own = false }: { own?: boolean }) {
  const { id } = useParams()
  const path = own ? 'profile' : `resellers/${id}`
  const { data, error } = useQuery({ queryKey: ['reseller', path], queryFn: () => api<Reseller>('GET', path), enabled: own || !!id, refetchOnWindowFocus: false })
  if (error) return <p>{error.message}</p>
  if ((own || id) && !data) return <div className="grid gap-4">{[0, 1, 2].map((i) => <Skeleton key={i} className="h-48 rounded-2xl" />)}</div>
  return <ResellerForm key={data?.id ?? 'new'} initial={data ?? null} own={own} path={path} />
}

const s = (v: string | number | null | undefined) => (v == null ? '' : String(v))

function ResellerForm({ initial: r, own, path }: { initial: Reseller | null; own: boolean; path: string }) {
  const navigate = useNavigate()
  const can = useCan()
  const { data: cities } = useCities()
  const { data: parents } = useQuery({ queryKey: ['resellers', 'all'], queryFn: () => api<Paged<ResellerListItem>>('GET', 'resellers?pageSize=200'), enabled: !own })
  const { busy, errors, run } = useSubmit(['resellers', 'reseller', 'me'])
  const [credentials, setCredentials] = useState<{ email: string; password: string } | null>(null)
  const [f, set] = useState({
    name: s(r?.name), type: r?.type ?? 'main', accountType: r?.accountType ?? 'limitedCompany', parentId: s(r?.parentId), isActive: r?.isActive ?? true,
    cityId: s(r?.cityId), districtId: s(r?.districtId), address: s(r?.address), website: s(r?.website), ministryDocumentNo: s(r?.ministryDocumentNo),
    contactName: s(r?.contactName), contactEmail: s(r?.contactEmail), contactPhone: s(r?.contactPhone),
    smtpHost: s(r?.smtp.host), smtpPort: s(r?.smtp.port ?? 587), smtpUser: s(r?.smtp.userName), smtpPassword: '', smtpSsl: r?.smtp.useSsl ?? true, smtpFrom: s(r?.smtp.fromAddress),
    smsHeader: s(r?.sms.header), smsCode: s(r?.sms.userCode), smsPassword: '',
  })
  const patch = (p: Partial<typeof f>) => set((x) => ({ ...x, ...p }))
  const text = (key: keyof typeof f, label: string, errorKey: string = key, extra: object = {}) =>
    <TextField label={label} value={f[key] as string} onChange={(v) => patch({ [key]: v })} error={errors[errorKey]} {...extra} />
  const readOnly = own && !can('profile.update')
  const districts = cities?.find((c) => String(c.id) === f.cityId)?.districts ?? []

  function save() {
    const body = {
      name: f.name, type: f.type, accountType: f.accountType, parentId: f.parentId || null, isActive: f.isActive,
      cityId: Number(f.cityId) || 0, districtId: f.districtId ? Number(f.districtId) : null, address: f.address, website: f.website, ministryDocumentNo: f.ministryDocumentNo,
      contactName: f.contactName, contactEmail: f.contactEmail, contactPhone: f.contactPhone,
      smtp: { host: f.smtpHost, port: f.smtpPort ? Number(f.smtpPort) || 0 : null, userName: f.smtpUser, password: f.smtpPassword, useSsl: f.smtpSsl, fromAddress: f.smtpFrom },
      sms: { header: f.smsHeader, userCode: f.smsCode, password: f.smsPassword },
    }
    if (r) run(() => api('PUT', path, body), () => { patch({ smtpPassword: '', smsPassword: '' }); if (!own) navigate('/bayiler') }, 'Bilgiler kaydedildi.')
    else run(() => api<{ adminEmail: string; temporaryPassword: string }>('POST', 'resellers', body), (x) => setCredentials({ email: x.adminEmail, password: x.temporaryPassword }), 'Bayi oluşturuldu.')
  }

  return (
    <form className="grid gap-5" noValidate onSubmit={(e) => { e.preventDefault(); save() }}>
      {!own && <Link to="/bayiler" className="flex items-center gap-1.5 justify-self-start text-sm text-muted-foreground hover:text-foreground"><ArrowLeft className="size-4" />Bayiler</Link>}
      <PageHeader title={own ? 'Bayi bilgileri' : r ? r.name : 'Bayi ekle'} description={own ? r!.name : undefined} />
      <fieldset disabled={readOnly} className="contents">
        {!own && (
          <Section title="Bayi">
            {text('name', 'Bayi adı')}
            <SelectField label="Bayi tipi" value={f.type} onChange={(v) => patch({ type: v as typeof f.type })} options={Object.entries(resellerTypes).map(([value, label]) => ({ value, label }))} error={errors.type} />
            <SelectField label="Hesap tipi" value={f.accountType} onChange={(v) => patch({ accountType: v as typeof f.accountType })} options={Object.entries(accountTypes).map(([value, label]) => ({ value, label }))} error={errors.accountType} />
            <SelectField label="Bağlı olduğu bayi" optional emptyLabel="Yok" value={f.parentId} onChange={(parentId) => patch({ parentId })} error={errors.parentId}
              options={(parents?.items ?? []).filter((p) => p.id !== r?.id).map((p) => ({ value: p.id, label: p.name }))} hint="Yalnızca bilgi amaçlıdır; verileri paylaştırmaz." />
            {r && <Label className="justify-between rounded-lg border p-3 sm:col-span-2">Bayi aktif<Switch checked={f.isActive} onCheckedChange={(isActive) => patch({ isActive })} /></Label>}
          </Section>
        )}
        <Section title="Yetkili kişi" description={r ? undefined : 'Bu e-posta ile bayinin ilk yönetici hesabı açılır.'}>
          {text('contactName', 'Ad soyad')}
          {text('contactPhone', 'Telefon', undefined, { type: 'tel' })}
          {text('contactEmail', 'E-posta', undefined, { type: 'email', className: 'sm:col-span-2' })}
        </Section>
        <Section title="Adres ve belgeler">
          <SelectField label="İl" value={f.cityId} onChange={(cityId) => patch({ cityId, districtId: '' })} options={(cities ?? []).map((c) => ({ value: String(c.id), label: c.name }))} error={errors.cityId} disabled={readOnly} />
          <SelectField label="İlçe" optional emptyLabel="Seçilmedi" value={f.districtId} onChange={(districtId) => patch({ districtId })} options={districts.map((d) => ({ value: String(d.id), label: d.name }))} disabled={!f.cityId || readOnly} error={errors.districtId} />
          {text('address', 'Açık adres', undefined, { className: 'sm:col-span-2' })}
          {text('ministryDocumentNo', 'Bakanlık belge no', undefined, { optional: true })}
          {text('website', 'Web sitesi', undefined, { optional: true, placeholder: 'https://' })}
        </Section>
        {r && <LogoSection path={path} hasLogo={r.hasLogo} readOnly={readOnly} />}
        <Section title="E-posta sunucusu" description="Bayinin kendi adresinden e-posta göndermek için. Boş bırakılabilir.">
          {text('smtpHost', 'Sunucu', 'smtp.host', { optional: true })}
          {text('smtpPort', 'Port', 'smtp.port', { inputMode: 'numeric' })}
          {text('smtpUser', 'Kullanıcı adı', 'smtp.userName', { autoComplete: 'off' })}
          {text('smtpPassword', 'Şifre', 'smtp.password', { type: 'password', autoComplete: 'new-password', hint: r?.smtp.hasPassword ? 'Kayıtlı şifre var. Değiştirmeyecekseniz boş bırakın; sunucu değişirse yeniden girin.' : undefined })}
          {text('smtpFrom', 'Gönderen adresi', 'smtp.fromAddress')}
          <Label className="mt-auto h-10 justify-between rounded-lg border px-3">Güvenli bağlantı (SSL)<Switch checked={f.smtpSsl} onCheckedChange={(smtpSsl) => patch({ smtpSsl })} /></Label>
        </Section>
        <Section title="SMS ayarları" description="SMS sağlayıcınızın verdiği bilgiler. Boş bırakılabilir.">
          {text('smsHeader', 'Mesaj başlığı', 'sms.header', { optional: true })}
          {text('smsCode', 'Kullanıcı kodu', 'sms.userCode', { autoComplete: 'off' })}
          {text('smsPassword', 'Şifre', 'sms.password', { type: 'password', autoComplete: 'new-password', hint: r?.sms.hasPassword ? 'Kayıtlı şifre var. Değiştirmeyecekseniz boş bırakın.' : undefined })}
        </Section>
      </fieldset>
      {!readOnly && (
        <div className="sticky bottom-0 -mx-4 flex justify-end gap-2 border-t bg-background/95 px-4 py-3 backdrop-blur sm:mx-0 sm:px-0">
          {!own && <Button type="button" variant="outline" asChild><Link to="/bayiler">Vazgeç</Link></Button>}
          <SubmitButton busy={busy}>{r ? 'Kaydet' : 'Bayiyi oluştur'}</SubmitButton>
        </div>
      )}
      <CredentialsDialog value={credentials} onClose={() => navigate('/bayiler')} />
    </form>
  )
}

function LogoSection({ path, hasLogo, readOnly }: { path: string; hasLogo: boolean; readOnly: boolean }) {
  const input = useRef<HTMLInputElement>(null)
  const { busy, run } = useSubmit(['reseller', 'resellers'])
  const [version, setVersion] = useState(0)
  const done = () => setVersion((v) => v + 1)
  return (
    <Section title="Logo" description="Faturalarda kullanılır. PNG veya JPEG, en fazla 1 MB.">
      <div className="flex flex-wrap items-center gap-4 sm:col-span-2">
        {hasLogo ? <img src={`/api/v1/${path}/logo?v=${version}`} alt="Bayi logosu" className="h-16 max-w-48 rounded-lg border object-contain p-1" /> : <span className="grid h-16 w-32 place-items-center rounded-lg border border-dashed text-sm text-muted-foreground">Logo yok</span>}
        {!readOnly && <>
          <input ref={input} type="file" accept="image/png,image/jpeg" className="hidden" aria-label="Logo dosyası" onChange={(e) => {
            const file = e.target.files?.[0]
            e.target.value = ''
            if (file) run(() => api('PUT', `${path}/logo`, file), done, 'Logo yüklendi.')
          }} />
          <Button type="button" variant="outline" disabled={busy} onClick={() => input.current?.click()}><Upload />{hasLogo ? 'Değiştir' : 'Logo yükle'}</Button>
          {hasLogo && <Button type="button" variant="ghost" disabled={busy} onClick={() => run(() => api('DELETE', `${path}/logo`), done, 'Logo kaldırıldı.')}>Kaldır</Button>}
        </>}
      </div>
    </Section>
  )
}
