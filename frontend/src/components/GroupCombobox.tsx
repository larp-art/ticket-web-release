import { useId, useMemo, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { groupKey } from '../utils/groupColors'

interface Props {
  value: string
  onChange: (v: string) => void
  groups: string[]
  placeholder?: string
  style?: React.CSSProperties
  invalid?: boolean
  maxLength?: number
  ariaLabel?: string
}

/**
 * Gruppe im Anmeldeformular: Auswahlfeld mit Autovervollständigung über die Gruppenliste, ein neuer Name bleibt möglich.
 * Eigenes Feld statt <datalist>, weil Browser (vor allem auf dem Handy) die Vorschläge dort unterschiedlich oder gar nicht zeigen.
 */
export default function GroupCombobox({ value, onChange, groups, placeholder, style, invalid, maxLength, ariaLabel }: Props) {
  const { t } = useTranslation()
  const listId = useId()
  const listRef = useRef<HTMLUListElement>(null)
  const [open, setOpen] = useState(false)
  // Solange nichts getippt wurde, zeigt das Öffnen alle Gruppen (auch wenn schon eine gewählt ist)
  const [typed, setTyped] = useState(false)
  const [active, setActive] = useState(-1)

  const query = typed ? groupKey(value) : ''
  const matches = useMemo(() => {
    if (!query) return groups
    const starts: string[] = [], contains: string[] = []
    for (const g of groups) {
      const i = groupKey(g).indexOf(query)
      if (i === 0) starts.push(g)
      else if (i > 0) contains.push(g)
    }
    return [...starts, ...contains]
  }, [groups, query])

  const known = groups.find(g => groupKey(g) === groupKey(value))
  const isNew = groupKey(value).length > 0 && !known
  const showList = open && matches.length > 0

  function close() { setOpen(false); setActive(-1); setTyped(false) }
  function choose(g: string) { onChange(g); close() }

  function move(to: number) {
    setActive(to)
    listRef.current?.children[to]?.scrollIntoView({ block: 'nearest' })
  }

  function onKeyDown(e: React.KeyboardEvent) {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      if (matches.length === 0) return
      e.preventDefault()
      if (!showList) { setOpen(true); return }
      move(e.key === 'ArrowDown' ? (active + 1) % matches.length : (active <= 0 ? matches.length : active) - 1)
    } else if (e.key === 'Enter' && showList && active >= 0) {
      e.preventDefault()   // Auswahl übernehmen statt das Formular abzuschicken
      choose(matches[active])
    } else if (e.key === 'Escape' && showList) {
      e.preventDefault()
      close()
    }
  }

  return (
    <>
    <div style={{ position: 'relative' }}>
      <input
        role="combobox"
        aria-autocomplete="list"
        aria-expanded={showList}
        aria-controls={listId}
        aria-activedescendant={showList && active >= 0 ? `${listId}-${active}` : undefined}
        aria-invalid={invalid || undefined}
        aria-label={ariaLabel}
        autoComplete="off"
        style={{ ...style, paddingRight: groups.length > 0 ? '2.2rem' : style?.paddingRight }}
        value={value}
        maxLength={maxLength}
        placeholder={placeholder}
        onFocus={() => setOpen(true)}
        onClick={() => setOpen(true)}
        onChange={e => { onChange(e.target.value); setTyped(true); setOpen(true); setActive(-1) }}
        onKeyDown={onKeyDown}
        // Gleicher Name in anderer Schreibweise: die aus der Liste übernehmen
        onBlur={() => { if (known && known !== value) onChange(known); close() }}
      />
      {groups.length > 0 && (
        <button type="button" tabIndex={-1} aria-hidden="true"
          // mousedown statt click: das Feld behält den Fokus, sonst schließt blur die Liste sofort wieder
          onMouseDown={e => {
            e.preventDefault()
            if (showList) close()
            else { (e.currentTarget.previousElementSibling as HTMLInputElement | null)?.focus(); setTyped(false); setOpen(true) }
          }}
          style={{ position: 'absolute', right: 0, top: 0, height: '100%', width: '2.2rem', background: 'none', border: 0, color: 'var(--muted)', cursor: 'pointer', fontSize: '0.7rem' }}>
          ▼
        </button>
      )}
      {showList && (
        <ul ref={listRef} id={listId} role="listbox"
          onMouseDown={e => e.preventDefault()}
          style={{
            position: 'absolute', left: 0, right: 0, top: 'calc(100% + 4px)', zIndex: 40, margin: 0, padding: 4, listStyle: 'none',
            maxHeight: 260, overflowY: 'auto', background: 'var(--color-surface2)', border: '1px solid var(--color-border)',
            borderRadius: 6, boxShadow: '0 8px 24px rgba(0,0,0,0.35)',
          }}>
          {matches.map((g, i) => (
            <li key={g} id={`${listId}-${i}`} role="option" aria-selected={g === known}
              onClick={() => choose(g)}
              onMouseEnter={() => setActive(i)}
              style={{
                padding: '0.5rem 0.65rem', borderRadius: 4, cursor: 'pointer', fontSize: '0.9rem', color: 'var(--color-content)',
                overflowWrap: 'anywhere', fontWeight: g === known ? 600 : 400,
                background: i === active ? 'color-mix(in srgb, var(--color-content) 12%, transparent)' : 'transparent',
              }}>
              {g}
            </li>
          ))}
        </ul>
      )}
    </div>
      <p style={{ margin: '0.3rem 0 0', fontSize: '0.78rem', color: 'var(--muted)' }}>
        {isNew && groups.length > 0
          ? t('public.registration.newGroupHint', { name: value.trim() })
          : t('public.registration.groupHint')}
      </p>
    </>
  )
}
