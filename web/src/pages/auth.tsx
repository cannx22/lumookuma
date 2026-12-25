import { useQueryClient } from '@tanstack/react-query'
import { useState, type ReactNode } from 'react'
import { Link, useNavigate } from 'react-router'
import { SelectField, SubmitButton, TextField } from '@/components/app/form'
import { Logo } from '@/components/app/layout'
import { ThemeButton } from '@/components/app/theme-button'
import { Checkbox } from '@/components/ui/checkbox'
import { Label } from '@/components/ui/label'
import { api, type Me } from '@/lib/api'
import { useCities, useSubmit } from '@/lib/hooks'

/** Mekanik sayaç: her hane kendi değerine kadar bir kez döner. Süsleme olduğu için ekran okuyucudan gizlidir. */
function Counter() {
  const digits = [...'0274816']
  return (
    <div aria-hidden className="flex items-end gap-1.5 font-mono text-6xl font-medium xl:text-7xl">
      {digits.map((d, i) => {
        const last = i === digits.length - 1
        return (
          <span key={i} className={`h-[1.35em] w-[1.02em] overflow-hidden rounded-lg text-center leading-[1.35em] ${last ? 'bg-ink-red text-white' : 'bg-white/10 text-white'}`}>
            <span className="roll block" style={{ transform: `translateY(-${Number(d) * 1.35}em)`, animationDelay: `${i * 90}ms` }}>{Array.from({ length: 10 }, (_, n) => <span key={n} className="block">{n}</span>)}</span>
          </span>
        )
      })}
      <span className="ml-2 pb-2 font-sans text-2xl text-white/70">kWh</span>
    </div>
  )
}

function AuthCard({ title, description, wide, children }: { title: string; description?: string; wide?: boolean; children: ReactNode }) {
  return (
    <div className="grid min-h-svh lg:grid-cols-[minmax(26rem,1fr)_1.3fr]">
      <main className="grid content-between gap-10 p-6 sm:p-10">
        <div className="flex items-center justify-between"><Logo /><ThemeButton /></div>
        <div className={`grid w-full gap-6 justify-self-center ${wide ? 'max-w-lg' : 'max-w-sm'}`}>
          <div>
            <h1 className="text-3xl font-semibold tracking-[-0.02em]">{title}</h1>
            {description && <p className="mt-2 text-muted-foreground">{description}</p>}
          </div>
          {children}
        </div>
        <span />
      </main>
      <aside className="m-2 hidden content-center gap-12 rounded-2xl bg-ink p-14 text-white lg:grid">
        <Counter />
        <p className="max-w-md text-3xl leading-snug font-medium tracking-tight text-balance">Sayaçlar uzaktan okunur, giderler dairelere kendiliğinden paylaşılır.</p>
      </aside>
    </div>
  )
}

const rule = 'En az 8 karakter; büyük harf, küçük harf ve rakam.'

export function LoginPage() {
  const qc = useQueryClient()
  const { busy, run } = useSubmit()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [remember, setRemember] = useState(false)
  return (
    <AuthCard title="Giriş yap">
      <form className="grid gap-4" onSubmit={(e) => {
        e.preventDefault()
        run(() => api('POST', 'auth/login', { email, password, remember }), () => qc.resetQueries())
      }}>
        <TextField label="E-posta" type="email" autoComplete="username" value={email} onChange={setEmail} required autoFocus />
        <TextField label="Şifre" type="password" autoComplete="current-password" value={password} onChange={setPassword} required />
        <div className="flex items-center justify-between text-sm">
          <Label className="font-normal"><Checkbox checked={remember} onCheckedChange={(c) => setRemember(c === true)} />Beni hatırla</Label>
          <Link to="/sifremi-unuttum" className="text-primary hover:underline">Şifremi unuttum</Link>
        </div>
        <SubmitButton busy={busy} size="lg" className="h-10">Giriş yap</SubmitButton>
      </form>
      <p className="border-t pt-5 text-sm text-muted-foreground">Firmanızın hesabı yok mu? <Link to="/hesap-olustur" className="font-medium text-primary hover:underline">Hesap oluştur</Link></p>
    </AuthCard>
  )
}

/** Firma hesabını kendisi açar; yönetici onaylayınca aynı e-posta ve şifreyle girer. */
export function SignUpPage() {
  const { busy, errors, run } = useSubmit()
  const { data: cities } = useCities()
  const [sent, setSent] = useState(false)
  const [f, set] = useState({ name: '', address: '', cityId: '', districtId: '', contactName: '', contactPhone: '', contactEmail: '', password: '' })
  const text = (key: keyof typeof f, label: string, extra: object = {}) => <TextField label={label} value={f[key]} onChange={(v) => set({ ...f, [key]: v })} error={errors[key]} {...extra} />
  const wide = { className: 'sm:col-span-2' }
  if (sent) return (
    <AuthCard title="Başvurunuz alındı" description={`${f.name} hesabı incelenip onaylandıktan sonra ${f.contactEmail} adresi ve belirlediğiniz şifreyle giriş yapabilirsiniz.`}>
      <Link to="/" className="text-sm text-primary hover:underline">Girişe dön</Link>
    </AuthCard>
  )
  return (
    <AuthCard wide title="Hesap oluştur" description="Firmanızın bilgilerini yazın ve şifrenizi belirleyin. Başvurunuz onaylanınca giriş yapabilirsiniz.">
      <form noValidate className="grid gap-4 sm:grid-cols-2" onSubmit={(e) => {
        e.preventDefault()
        run(() => api('POST', 'auth/sign-up', { ...f, cityId: Number(f.cityId) || 0, districtId: f.districtId ? Number(f.districtId) : null }), () => { setSent(true); scrollTo(0, 0) })
      }}>
        {text('name', 'Firma adı', { ...wide, autoComplete: 'organization', autoFocus: true })}
        <SelectField label="İl" value={f.cityId} onChange={(cityId) => set({ ...f, cityId, districtId: '' })} error={errors.cityId} options={(cities ?? []).map((c) => ({ value: String(c.id), label: c.name }))} />
        <SelectField label="İlçe" value={f.districtId} onChange={(districtId) => set({ ...f, districtId })} error={errors.districtId} disabled={!f.cityId} options={(cities?.find((c) => String(c.id) === f.cityId)?.districts ?? []).map((d) => ({ value: String(d.id), label: d.name }))} />
        {text('address', 'Açık adres', { ...wide, autoComplete: 'street-address' })}
        {text('contactName', 'Yetkili ad soyad', { autoComplete: 'name' })}
        {text('contactPhone', 'Telefon', { type: 'tel', autoComplete: 'tel' })}
        {text('contactEmail', 'E-posta', { ...wide, type: 'email', autoComplete: 'username', hint: 'Giriş yaparken bu adresi kullanırsınız.' })}
        {text('password', 'Şifre', { ...wide, type: 'password', autoComplete: 'new-password', hint: rule })}
        <SubmitButton busy={busy} size="lg" className="h-10 sm:col-span-2">Başvuruyu gönder</SubmitButton>
      </form>
      <Link to="/" className="text-sm text-primary hover:underline">Zaten hesabım var, giriş yap</Link>
    </AuthCard>
  )
}

export function ForgotPage() {
  const { busy, run } = useSubmit()
  const [email, setEmail] = useState('')
  const [sent, setSent] = useState(false)
  return (
    <AuthCard title="Şifre yenileme" description={sent ? undefined : 'E-posta adresinizi yazın, size yeni şifre belirleme bağlantısı gönderelim.'}>
      {sent ? <p>Bu adresle bir hesap varsa bağlantı gönderildi. Birkaç dakika içinde gelmezse yöneticinizden şifre belirlemesini isteyin.</p> : (
        <form className="grid gap-4" onSubmit={(e) => {
          e.preventDefault()
          run(() => api('POST', 'auth/forgot-password', { email }), () => setSent(true))
        }}>
          <TextField label="E-posta" type="email" autoComplete="username" value={email} onChange={setEmail} required autoFocus />
          <SubmitButton busy={busy} className="h-10">Bağlantı gönder</SubmitButton>
        </form>
      )}
      <Link to="/" className="text-sm text-primary hover:underline">Girişe dön</Link>
    </AuthCard>
  )
}

export function ResetPage() {
  const navigate = useNavigate()
  const { busy, errors, run } = useSubmit()
  const [password, setPassword] = useState('')
  const [token] = useState(() => location.hash.slice(1))
  return (
    <AuthCard title="Yeni şifre belirle">
      <form className="grid gap-4" onSubmit={(e) => {
        e.preventDefault()
        run(() => api('POST', 'auth/reset-password', { token, newPassword: password }), () => navigate('/', { replace: true }), 'Şifreniz belirlendi. Giriş yapabilirsiniz.')
      }}>
        <TextField label="Yeni şifre" type="password" autoComplete="new-password" hint={rule} error={errors.newPassword} value={password} onChange={setPassword} required autoFocus />
        <SubmitButton busy={busy} className="h-10">Kaydet</SubmitButton>
      </form>
    </AuthCard>
  )
}

export function ChangePasswordPage({ me, forced = false }: { me: Me; forced?: boolean }) {
  const qc = useQueryClient()
  const navigate = useNavigate()
  const { busy, errors, run } = useSubmit()
  const [currentPassword, setCurrent] = useState('')
  const [newPassword, setNew] = useState('')
  const [again, setAgain] = useState('')
  const mismatch = again !== '' && again !== newPassword
  return (
    <AuthCard title="Şifre değiştir" description={forced ? `Merhaba ${me.fullName}, devam etmek için kendi şifrenizi belirleyin.` : 'Diğer cihazlardaki oturumlarınız kapatılır.'}>
      <form className="grid gap-4" onSubmit={(e) => {
        e.preventDefault()
        if (again !== newPassword) return
        run(() => api('POST', 'auth/change-password', { currentPassword, newPassword }), async () => {
          await qc.invalidateQueries({ queryKey: ['me'] })
          navigate('/')
        }, 'Şifreniz değiştirildi.')
      }}>
        <input type="hidden" autoComplete="username" value={me.email} readOnly />
        <TextField label={forced ? 'Geçici şifre' : 'Mevcut şifre'} type="password" autoComplete="current-password" error={errors.currentPassword} value={currentPassword} onChange={setCurrent} required autoFocus />
        <TextField label="Yeni şifre" type="password" autoComplete="new-password" hint={rule} error={errors.newPassword} value={newPassword} onChange={setNew} required />
        <TextField label="Yeni şifre (tekrar)" type="password" autoComplete="new-password" error={mismatch ? 'Şifreler aynı değil.' : undefined} value={again} onChange={setAgain} required />
        <SubmitButton busy={busy} className="h-10">Kaydet</SubmitButton>
      </form>
      {forced
        ? <button className="justify-self-start text-sm text-primary hover:underline" onClick={() => run(() => api('POST', 'auth/logout'), () => qc.resetQueries())}>Çıkış yap</button>
        : <Link to="/" className="text-sm text-primary hover:underline">Vazgeç</Link>}
    </AuthCard>
  )
}
