import { Eye, EyeOff, LoaderCircle } from 'lucide-react'
import { useId, useState, type ComponentProps, type ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { cn } from '@/lib/utils'

type Common = { label: string; error?: string; hint?: string; optional?: boolean; className?: string }

/** Kullanıcı alanı değiştirince eski hata hemen kaybolur; sonraki kayıtta gerekirse yeniden çıkar. */
function useFreshError(error: string | undefined, value: string) {
  const [seen, setSeen] = useState({ error, value })
  if (seen.error !== error) {
    setSeen({ error, value })
    return error
  }
  return seen.value === value ? error : undefined
}

function Shell({ id, label, error, hint, optional, className, children }: Common & { id: string; children: ReactNode }) {
  return (
    <div className={cn('grid content-start gap-1.5', className)}>
      <Label htmlFor={id}>
        {label}
        {optional && <span className="font-normal text-muted-foreground">(isteğe bağlı)</span>}
      </Label>
      {children}
      {error ? (
        <p id={`${id}-m`} role="alert" className="text-sm text-destructive">{error}</p>
      ) : (
        hint && <p id={`${id}-m`} className="text-sm text-muted-foreground">{hint}</p>
      )}
    </div>
  )
}

export function TextField({ label, error: serverError, hint, optional, className, value, onChange, type, ...rest }: Common & Omit<ComponentProps<typeof Input>, 'onChange' | 'value'> & { value: string; onChange: (v: string) => void }) {
  const id = useId()
  const error = useFreshError(serverError, value)
  const [show, setShow] = useState(false)
  const input = (
    <Input id={id} type={show ? 'text' : type} value={value} onChange={(e) => onChange(e.target.value)} aria-invalid={!!error}
      aria-describedby={error || hint ? `${id}-m` : undefined} className={type === 'password' ? 'pr-10' : undefined} {...rest} />
  )
  return (
    <Shell {...{ id, label, error, hint, optional, className }}>
      {type === 'password' ? (
        <div className="relative">
          {input}
          <button type="button" onClick={() => setShow(!show)} aria-label={show ? 'Şifreyi gizle' : 'Şifreyi göster'}
            className="absolute inset-y-0 right-0 grid w-10 place-items-center text-muted-foreground hover:text-foreground">
            {show ? <EyeOff className="size-4" /> : <Eye className="size-4" />}
          </button>
        </div>
      ) : input}
    </Shell>
  )
}

const NONE = '__yok__'
export function SelectField({ label, error: serverError, hint, optional, className, value, onChange, options, placeholder = 'Seçin', disabled, emptyLabel }: Common & {
  value: string
  onChange: (v: string) => void
  options: { value: string; label: string }[]
  placeholder?: string
  disabled?: boolean
  emptyLabel?: string
}) {
  const id = useId()
  const error = useFreshError(serverError, value)
  return (
    <Shell {...{ id, label, error, hint, optional, className }}>
      <Select value={value || (emptyLabel ? NONE : '')} onValueChange={(v) => onChange(v === NONE ? '' : v)} disabled={disabled}>
        <SelectTrigger id={id} className="w-full" aria-invalid={!!error}><SelectValue placeholder={placeholder} /></SelectTrigger>
        <SelectContent position="popper" className="max-h-72">
          {emptyLabel && <SelectItem value={NONE}>{emptyLabel}</SelectItem>}
          {options.map((o) => <SelectItem key={o.value} value={o.value}>{o.label}</SelectItem>)}
        </SelectContent>
      </Select>
    </Shell>
  )
}

export function SubmitButton({ busy, children, ...rest }: ComponentProps<typeof Button> & { busy: boolean }) {
  return (
    <Button type="submit" disabled={busy} {...rest}>
      {busy && <LoaderCircle className="animate-spin" />}
      {children}
    </Button>
  )
}
