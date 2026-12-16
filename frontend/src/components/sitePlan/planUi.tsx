import { useState } from 'react'
import { formatNumber } from '../../utils/format'

// Bausteine der Seitenleisten im Plan-Editor

export const panelInput: React.CSSProperties = {
  background: 'var(--ac-sunken)', border: '1px solid var(--ac-line)', borderRadius: 6, padding: '6px 8px',
  fontSize: 13, color: 'var(--ac-fg-strong)', outline: 'none', minWidth: 0, width: '100%', boxSizing: 'border-box', fontFamily: 'inherit',
}
export const panelBtn: React.CSSProperties = {
  padding: '7px 10px', background: 'var(--ac-overlay)', border: '1px solid var(--ac-line-strong)', borderRadius: 7,
  color: 'var(--ac-fg-strong)', cursor: 'pointer', fontSize: 13, fontFamily: 'inherit',
}
// Ganzes border statt borderColor: React lässt beim Wechsel zurück sonst den Rahmen in der Schriftfarbe stehen
export const activeBtn: React.CSSProperties = {
  ...panelBtn, background: 'var(--ac-info-line)', border: '1px solid var(--ac-accent)', color: 'var(--ac-fg-info)',
}
export const primaryBtn: React.CSSProperties = { ...panelBtn, background: '#4466ff', border: '1px solid #4466ff', color: '#ffffff' }
export const mutedText: React.CSSProperties = { margin: 0, fontSize: 12, lineHeight: 1.45, color: 'var(--ac-fg-muted)' }
export const warnText: React.CSSProperties = { ...mutedText, color: 'var(--ac-fg-caution)' }
export const errorText: React.CSSProperties = { ...mutedText, color: 'var(--ac-fg-danger)' }

export function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section className="flex flex-col gap-[8px] py-[12px] px-[14px] border-b border-b-ac-overlay">
      <h3 className="m-0 text-[11px] font-semibold uppercase tracking-[0.07em] text-fg-muted">{title}</h3>
      {children}
    </section>
  )
}

export function Labeled({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className="flex flex-col gap-[4px] text-[12px] text-fg-soft min-w-0 flex-1">
      {label}
      {children}
    </label>
  )
}

export function Toggle({ label, checked, onChange }: { label: string; checked: boolean; onChange: (v: boolean) => void }) {
  return (
    <label className="flex items-center gap-[8px] text-[13px] text-fg-normal cursor-pointer">
      <input type="checkbox" checked={checked} onChange={e => onChange(e.target.checked)} />
      {label}
    </label>
  )
}

/** Zahl mit Komma oder Punkt; null = keine gültige Zahl */
export function parseNumber(text: string): number | null {
  const v = Number(text.trim().replace(/\s/g, '').replace(',', '.'))
  return text.trim() !== '' && Number.isFinite(v) ? v : null
}

/** Zahlenfeld: übernimmt beim Verlassen oder mit Enter. Ungültiges und Werte außerhalb der Grenzen setzen den alten Wert zurück. */
export function NumberField({ value, onCommit, min, max, digits = 2, optional, placeholder, ariaLabel }: {
  value: number | null | undefined
  onCommit: (v: number | null) => void
  min: number
  max: number
  digits?: number
  /** Leer erlaubt (ergibt null) */
  optional?: boolean
  placeholder?: string
  ariaLabel: string
}) {
  const [text, setText] = useState<string | null>(null)
  const shown = value == null ? '' : formatNumber(value, { maximumFractionDigits: digits, useGrouping: false })

  const commit = () => {
    if (text === null || text === shown) { setText(null); return }
    const v = parseNumber(text)
    if (text.trim() === '' && optional) onCommit(null)
    else if (v !== null && v >= min && v <= max) onCommit(digits === 0 ? Math.round(v) : v)
    setText(null)
  }

  return (
    <input inputMode="decimal" value={text ?? shown} placeholder={placeholder} aria-label={ariaLabel} style={panelInput}
      onChange={e => setText(e.target.value)} onBlur={commit}
      onKeyDown={e => {
        if (e.key === 'Enter') e.currentTarget.blur()
        if (e.key === 'Escape') { e.stopPropagation(); setText(null) }
      }} />
  )
}

/** Textfeld, übernimmt beim Verlassen oder mit Enter (ein Schritt zum Rückgängigmachen statt einer je Zeichen) */
export function TextField({ value, onCommit, maxLength, ariaLabel }: {
  value: string
  onCommit: (v: string) => void
  maxLength: number
  ariaLabel: string
}) {
  const [text, setText] = useState<string | null>(null)
  return (
    <input value={text ?? value} maxLength={maxLength} aria-label={ariaLabel} style={panelInput}
      onChange={e => setText(e.target.value)}
      onBlur={() => { if (text !== null && text.trim() !== value) onCommit(text.trim()); setText(null) }}
      onKeyDown={e => { if (e.key === 'Enter') e.currentTarget.blur() }} />
  )
}
