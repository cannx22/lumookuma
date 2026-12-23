import { useQueryClient } from '@tanstack/react-query'
import { useState, type ReactNode } from 'react'
import { Link, useNavigate } from 'react-router'
import { SubmitButton, TextField } from '@/components/app/form'
import { Logo } from '@/components/app/layout'
import { Checkbox } from '@/components/ui/checkbox'
import { Label } from '@/components/ui/label'
import { api, type Me } from '@/lib/api'
import { useSubmit } from '@/lib/hooks'

function AuthCard({ title, description, children }: { title: string; description?: string; children: ReactNode }) {
  return (
    <main className="grid min-h-svh place-items-center p-4">
      <div className="grid w-full max-w-sm gap-6">
        <div className="justify-self-center"><Logo /></div>
        <div className="grid gap-5 rounded-2xl border bg-card p-6 shadow-sm">
          <div>
            <h1 className="text-xl font-semibold tracking-tight">{title}</h1>
            {description && <p className="mt-1 text-sm text-muted-foreground">{description}</p>}
          </div>
          {children}
        </div>
      </div>
    </main>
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
