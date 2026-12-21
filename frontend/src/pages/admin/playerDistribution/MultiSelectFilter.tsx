import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'

/** Spaltenfilter der Tabelle: mehrere Werte ankreuzen, mit Suche im Ausklapper */
export function MultiSelectFilter({ options, selected, onChange, alignRight, large }: {
  options: string[]
  selected: string[]
  onChange: (v: string[]) => void
  /** Ausklapper am rechten Rand ausrichten (Handy, rechte Spalte: sonst ragt er über den Bildschirm) */
  alignRight?: boolean
  /** Größere Schaltfläche (Handy) */
  large?: boolean
}) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const [search, setSearch] = useState('')
  const ref = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (!open) return
    const handler = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false)
    }
    document.addEventListener('mousedown', handler)
    return () => document.removeEventListener('mousedown', handler)
  }, [open])

  const visible = search ? options.filter(o => o.toLowerCase().includes(search.toLowerCase())) : options
  const active = selected.length > 0

  const toggle = (v: string) =>
    onChange(selected.includes(v) ? selected.filter(s => s !== v) : [...selected, v])

  const label = selected.length === 0 ? t('admin.playerDistribution.all') : selected.length === 1 ? selected[0] : `${selected.length} ×`

  return (
    <div ref={ref} className="relative w-full">
      <button onClick={() => setOpen(v => !v)} className="w-full rounded-[4px] cursor-pointer text-left overflow-hidden text-ellipsis whitespace-nowrap" style={{ background: active ? 'var(--ac-info-bg)' : 'var(--ac-sunken)', border: `1px solid ${active ? 'var(--ac-accent)' : 'var(--ac-line-soft)'}`, padding: large ? '8px 10px' : '2px 6px', color: active ? 'var(--ac-fg-info)' : large ? 'var(--ac-fg-soft)' : 'var(--ac-fg-faint)', fontSize: large ? 13 : 11 }}>
        {label}
      </button>
      {open && (
        <div style={{
          position: 'absolute', top: '100%', ...(alignRight ? { right: 0 } : { left: 0 }), marginTop: 2, zIndex: 300,
          background: 'var(--ac-raised)', border: '1px solid var(--ac-line)', borderRadius: 6,
          minWidth: 160, maxWidth: 240, maxHeight: 220, display: 'flex', flexDirection: 'column',
          boxShadow: '0 4px 16px rgba(0,0,0,0.7)',
        }}>
          <input autoFocus value={search} onChange={e => setSearch(e.target.value)}
            placeholder={t('admin.playerDistribution.search')}
            className="py-[5px] px-[8px] bg-ac-sunken! border-0 border-b! border-b-ac-overlay! text-fg-normal! [outline:none]" style={{ fontSize: large ? 16 : 11 }} />
          <div className="overflow-y-auto flex-1">
            <label className="flex gap-[6px] items-center py-[4px] px-[8px] cursor-pointer border-b border-b-ac-raised">
              <input type="checkbox" checked={selected.length === 0} onChange={() => onChange([])}
                className="accent-ac-accent shrink-0" />
              <span className="text-[11px] text-fg-subtle">{t('admin.playerDistribution.all')}</span>
            </label>
            {visible.map(o => (
              <label key={o} className="flex gap-[6px] items-center py-[4px] px-[8px] cursor-pointer" style={{ background: selected.includes(o) ? 'var(--ac-info-bg)' : 'transparent' }}>
                <input type="checkbox" checked={selected.includes(o)} onChange={() => toggle(o)}
                  className="accent-ac-accent shrink-0" />
                <span className="text-[11px] overflow-hidden text-ellipsis whitespace-nowrap" style={{ color: selected.includes(o) ? 'var(--ac-fg-info)' : 'var(--ac-fg-soft)' }}>{o}</span>
              </label>
            ))}
            {visible.length === 0 && <p className="text-[11px] text-fg-dim py-[6px] px-[8px] m-0">{t('admin.playerDistribution.noMatches')}</p>}
          </div>
          {active && (
            <button onClick={() => onChange([])}
              className="py-[4px] px-[8px] [background:none] border-0 border-t border-t-ac-overlay text-fg-faint text-[11px] cursor-pointer text-left">
              ✕ {t('admin.playerDistribution.clearSelection')}
            </button>
          )}
        </div>
      )}
    </div>
  )
}
