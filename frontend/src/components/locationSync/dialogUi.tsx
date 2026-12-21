import Modal from '../ui/Modal'

// Bausteine der beiden Fenster zum Abgleich mit der Location

export const textMuted: React.CSSProperties = { margin: 0, fontSize: 12, lineHeight: 1.45, color: 'var(--ac-fg-muted)' }
export const textWarn: React.CSSProperties = {
  margin: 0, fontSize: 13, lineHeight: 1.45, padding: '8px 12px', borderRadius: 6,
  color: 'var(--ac-fg-warning-bright)', background: 'var(--ac-warning-bg)', border: '1px solid var(--ac-warning-bg-strong)',
}
export const textError: React.CSSProperties = {
  ...textWarn, color: 'var(--ac-fg-danger)', background: 'var(--ac-danger-bg)', border: '1px solid var(--ac-danger-bg-strong)',
}
export const primary: React.CSSProperties = {
  padding: '8px 16px', background: '#4466ff', border: 0, borderRadius: 8, color: '#ffffff', cursor: 'pointer', fontSize: 13,
}
export const secondary: React.CSSProperties = {
  padding: '8px 16px', background: 'var(--ac-line-soft)', border: '1px solid var(--ac-line-strong)', borderRadius: 8,
  color: 'var(--ac-fg-soft)', cursor: 'pointer', fontSize: 13,
}

export type { ApiError } from '../../types'

/** Gemeinsames Fenster; während des Speicherns ohne Schließen (kein ×, kein Esc). Klick daneben schließt nie, damit die
 *  Auswahl nicht versehentlich verloren geht. */
export function SyncDialog({ title, onClose, busy, children, footer }: {
  title: string
  onClose: () => void
  /** Während des Speicherns nicht schließen */
  busy: boolean
  children: React.ReactNode
  footer: React.ReactNode
}) {
  return (
    <Modal title={title} onClose={busy ? undefined : onClose} closeOnBackdrop={false} footer={footer}>
      <div className="flex flex-col gap-[14px]">{children}</div>
    </Modal>
  )
}

export function Group({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section className="flex flex-col gap-[6px]">
      <h3 className="m-0 text-[12px] font-semibold uppercase tracking-[0.06em] text-fg-muted">{title}</h3>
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
    <label data-sync-key={dataKey} className="flex items-start gap-[10px] py-[8px] px-[10px] rounded-[8px] bg-ac-sunken border border-ac-line-soft" style={{ cursor: disabled ? 'default' : 'pointer' }}>
      <input type="checkbox" checked={checked} disabled={disabled} onChange={e => onChange(e.target.checked)} className="mt-[2px] shrink-0" />
      <span className="min-w-0 flex flex-col gap-[2px] wrap-anywhere">
        <span className="text-[13px] text-fg-strong">{title}</span>
        {children && <span style={textMuted}>{children}</span>}
      </span>
    </label>
  )
}

/** Alter und neuer Wert */
export function Change({ label, from, to }: { label: string; from: React.ReactNode; to: React.ReactNode }) {
  return <span className="block">{label}: {from} → <strong className="text-fg-strong">{to}</strong></span>
}
