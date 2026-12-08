import { useEffect } from 'react'
import { useTranslation } from 'react-i18next'

// Bausteine der beiden Fenster zum Abgleich mit der Location

export const textMuted: React.CSSProperties = { margin: 0, fontSize: 12, lineHeight: 1.45, color: 'var(--acf-888888,#888888)' }
export const textWarn: React.CSSProperties = {
  margin: 0, fontSize: 13, lineHeight: 1.45, padding: '8px 12px', borderRadius: 6,
  color: 'var(--acf-ffcc44,#ffcc44)', background: 'var(--ac-1a1500,#1a1500)', border: '1px solid var(--ac-3a3000,#3a3000)',
}
export const textError: React.CSSProperties = {
  ...textWarn, color: 'var(--acf-ff8888,#ff8888)', background: 'var(--ac-1a0a0a,#1a0a0a)', border: '1px solid var(--ac-3a1a1a,#3a1a1a)',
}
export const primary: React.CSSProperties = {
  padding: '8px 16px', background: '#4466ff', border: 0, borderRadius: 8, color: '#ffffff', cursor: 'pointer', fontSize: 13,
}
export const secondary: React.CSSProperties = {
  padding: '8px 16px', background: 'var(--ac-2a2a2a,#2a2a2a)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 8,
  color: 'var(--acf-aaaaaa,#aaaaaa)', cursor: 'pointer', fontSize: 13,
}

export type ApiError = { response?: { status?: number; data?: { code?: string; error?: string } } }

export function SyncDialog({ title, onClose, busy, children, footer }: {
  title: string
  onClose: () => void
  /** Während des Speicherns nicht schließen */
  busy: boolean
  children: React.ReactNode
  footer: React.ReactNode
}) {
  const { t } = useTranslation()
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && !busy) onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose, busy])
  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.75)', zIndex: 1010, display: 'flex', alignItems: 'center', justifyContent: 'center', padding: 12 }}>
      <div role="dialog" aria-modal="true" aria-label={title} className="p-4 md:p-6"
        style={{ background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 12, width: 580, maxWidth: '100%', maxHeight: '90dvh', boxSizing: 'border-box', display: 'flex', flexDirection: 'column', gap: 14 }}>
        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 12 }}>
          <h2 style={{ margin: 0, fontSize: 17, color: 'var(--acf-eeeeee,#eeeeee)' }}>{title}</h2>
          <button type="button" onClick={onClose} disabled={busy} aria-label={t('admin.locationSync.close')}
            style={{ background: 'none', border: 0, color: 'var(--acf-888888,#888888)', fontSize: 22, lineHeight: 1, cursor: 'pointer', padding: 6 }}>×</button>
        </div>
        <div style={{ overflowY: 'auto', display: 'flex', flexDirection: 'column', gap: 14, minHeight: 0 }}>{children}</div>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', justifyContent: 'flex-end' }}>{footer}</div>
      </div>
    </div>
  )
}

export function Group({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
      <h3 style={{ margin: 0, fontSize: 12, fontWeight: 600, textTransform: 'uppercase', letterSpacing: '0.06em', color: 'var(--acf-888888,#888888)' }}>{title}</h3>
      {children}
    </section>
  )
}

/** Zeile mit Haken: Überschrift, darunter was sich ändert */
export function CheckRow({ checked, disabled, onChange, title, children, dataKey }: {
  checked: boolean
  disabled?: boolean
  onChange: (on: boolean) => void
  title: React.ReactNode
  children?: React.ReactNode
  dataKey?: string
}) {
  return (
    <label data-sync-key={dataKey} style={{ display: 'flex', alignItems: 'flex-start', gap: 10, padding: '8px 10px', borderRadius: 8, background: 'var(--ac-111111,#111111)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', cursor: disabled ? 'default' : 'pointer' }}>
      <input type="checkbox" checked={checked} disabled={disabled} onChange={e => onChange(e.target.checked)} style={{ marginTop: 2, flexShrink: 0 }} />
      <span style={{ minWidth: 0, display: 'flex', flexDirection: 'column', gap: 2, overflowWrap: 'anywhere' }}>
        <span style={{ fontSize: 13, color: 'var(--acf-dddddd,#dddddd)' }}>{title}</span>
        {children && <span style={textMuted}>{children}</span>}
      </span>
    </label>
  )
}

/** Alter und neuer Wert */
export function Change({ label, from, to }: { label: string; from: React.ReactNode; to: React.ReactNode }) {
  return <span style={{ display: 'block' }}>{label}: {from} → <strong style={{ color: 'var(--acf-dddddd,#dddddd)' }}>{to}</strong></span>
}
