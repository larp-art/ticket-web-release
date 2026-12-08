import { useState } from 'react'
import { formatNumber } from '../../utils/format'

// Bausteine der Seitenleisten im Plan-Editor

export const panelInput: React.CSSProperties = {
  background: 'var(--ac-111111,#111111)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 6, padding: '6px 8px',
  fontSize: 13, color: 'var(--acf-eeeeee,#eeeeee)', outline: 'none', minWidth: 0, width: '100%', boxSizing: 'border-box', fontFamily: 'inherit',
}
export const panelBtn: React.CSSProperties = {
  padding: '7px 10px', background: 'var(--ac-232323,#232323)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 7,
  color: 'var(--acf-e0e0e0,#e0e0e0)', cursor: 'pointer', fontSize: 13, fontFamily: 'inherit',
}
// Ganzes border statt borderColor: React lässt beim Wechsel zurück sonst den Rahmen in der Schriftfarbe stehen
export const activeBtn: React.CSSProperties = {
  ...panelBtn, background: 'var(--ac-2a3a5a,#2a3a5a)', border: '1px solid var(--ac-4d7cff,#4d7cff)', color: 'var(--acf-88aaff,#88aaff)',
}
export const primaryBtn: React.CSSProperties = { ...panelBtn, background: '#4466ff', border: '1px solid #4466ff', color: '#ffffff' }
export const mutedText: React.CSSProperties = { margin: 0, fontSize: 12, lineHeight: 1.45, color: 'var(--acf-888888,#888888)' }
export const warnText: React.CSSProperties = { ...mutedText, color: 'var(--acf-ffaa66,#ffaa66)' }
export const errorText: React.CSSProperties = { ...mutedText, color: 'var(--acf-ff8888,#ff8888)' }

export function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section style={{ display: 'flex', flexDirection: 'column', gap: 8, padding: '12px 14px', borderBottom: '1px solid var(--ac-222222,#222222)' }}>
      <h3 style={{ margin: 0, fontSize: 11, fontWeight: 600, textTransform: 'uppercase', letterSpacing: '0.07em', color: 'var(--acf-888888,#888888)' }}>{title}</h3>
      {children}
    </section>
  )
}

export function Labeled({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label style={{ display: 'flex', flexDirection: 'column', gap: 4, fontSize: 12, color: 'var(--acf-999999,#999999)', minWidth: 0, flex: 1 }}>
      {label}
      {children}
    </label>
  )
}

export function Toggle({ label, checked, onChange }: { label: string; checked: boolean; onChange: (v: boolean) => void }) {
  return (
    <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13, color: 'var(--acf-cccccc,#cccccc)', cursor: 'pointer' }}>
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
