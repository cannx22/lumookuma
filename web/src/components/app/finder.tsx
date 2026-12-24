import type { LucideIcon } from 'lucide-react'
import { Search } from 'lucide-react'
import { useEffect, useId, useRef, useState, type ReactNode } from 'react'
import { Dialog, DialogContent, DialogDescription, DialogTitle } from '@/components/ui/dialog'
import { fold } from '@/lib/hooks'

export type FinderItem = { id: string; label: string; hint?: string; icon: LucideIcon; badge?: ReactNode; onSelect: () => void }
export type FinderGroup = { label: string; items: FinderItem[] }

/** Yazdıkça süzülen, ok tuşları ve Enter ile de kullanılan seçim penceresi. */
export function Finder({ title, placeholder, groups, loading, empty, onClose }: { title: string; placeholder: string; groups: FinderGroup[]; loading?: boolean; empty: string; onClose: () => void }) {
  const id = useId()
  const [text, setText] = useState('')
  const [index, setIndex] = useState(0)
  const list = useRef<HTMLDivElement>(null)
  const words = fold(text).split(/\s+/).filter(Boolean)
  const shown = groups
    .map((g) => ({ ...g, items: g.items.filter((x) => { const t = fold(`${x.label} ${x.hint ?? ''}`); return words.every((w) => t.includes(w)) }).slice(0, 50) }))
    .filter((g) => g.items.length > 0)
  const flat = shown.flatMap((g) => g.items)
  const active = Math.min(index, flat.length - 1)
  useEffect(() => { list.current?.querySelector('[aria-selected=true]')?.scrollIntoView({ block: 'nearest' }) }, [active])
  const pick = (x: FinderItem | undefined) => {
    if (!x) return
    onClose()
    x.onSelect()
  }
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent showCloseButton={false} className="top-[12svh] translate-y-0 gap-0 overflow-hidden p-0 sm:max-w-xl">
        <DialogTitle className="sr-only">{title}</DialogTitle>
        <DialogDescription className="sr-only">{placeholder}</DialogDescription>
        <div className="flex items-center gap-3 border-b px-4">
          <Search className="size-4 shrink-0 text-muted-foreground" />
          <input autoFocus role="combobox" aria-expanded aria-controls={id} aria-activedescendant={flat[active] && `${id}-${active}`} aria-label={placeholder} placeholder={placeholder}
            value={text} onChange={(e) => { setText(e.target.value); setIndex(0) }} className="h-13 w-full bg-transparent text-base outline-none placeholder:text-muted-foreground"
            onKeyDown={(e) => {
              if (e.key === 'ArrowDown') { e.preventDefault(); setIndex(Math.min(active + 1, flat.length - 1)) }
              if (e.key === 'ArrowUp') { e.preventDefault(); setIndex(Math.max(active - 1, 0)) }
              if (e.key === 'Enter') { e.preventDefault(); pick(flat[active]) }
            }} />
        </div>
        <div ref={list} id={id} role="listbox" aria-label={title} className="max-h-[min(26rem,60svh)] overflow-y-auto p-2">
          {flat.length === 0 && <p className="px-3 py-8 text-center text-muted-foreground">{loading ? 'Yükleniyor' : empty}</p>}
          {shown.map((g) => (
            <div key={g.label} role="group" aria-label={g.label} className="not-first:mt-2">
              <p className="px-3 py-1.5 text-xs font-medium text-muted-foreground">{g.label}</p>
              {g.items.map((x) => {
                const i = flat.indexOf(x)
                return (
                  <button key={x.id} id={`${id}-${i}`} type="button" role="option" aria-selected={i === active} tabIndex={-1} onMouseMove={() => i !== active && setIndex(i)} onClick={() => pick(x)}
                    className="flex min-h-11 w-full items-center gap-3 rounded-lg px-3 py-2 text-left aria-selected:bg-accent">
                    <x.icon className="size-4 shrink-0 text-muted-foreground" />
                    <span className="min-w-0 flex-1 truncate"><span className="font-medium">{x.label}</span>{x.hint && <span className="ml-2 text-sm text-muted-foreground">{x.hint}</span>}</span>
                    {x.badge}
                  </button>
                )
              })}
            </div>
          ))}
        </div>
      </DialogContent>
    </Dialog>
  )
}
