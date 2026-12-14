import { useEffect, useEffectEvent, useId, useRef, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { useTranslation } from 'react-i18next'
import { closeInfoModal } from '../admin/InfoModal'

const SIZES = { sm: 'max-w-[420px]', md: 'max-w-[560px]', lg: 'max-w-[760px]', xl: 'max-w-[1000px]', full: 'max-w-[min(1400px,100%)]' }

// Offene Fenster von außen nach innen: Esc schließt nur das oberste.
const stack: symbol[] = []

/** Im Admin-Bereich steht data-admin-theme am <body> (AdminLayout): Fenster nehmen dann die Farben des Admin-Themes,
 *  sonst die der Website. */
export function inAdminArea() {
  return typeof document !== 'undefined' && !!document.body.dataset.adminTheme
}

/** Gemeinsame Bausteine für Fenster-Inhalte, damit Knöpfe in allen Dialogen gleich aussehen. */
export function modalButtonClass(kind: 'primary' | 'danger' | 'secondary', admin = inAdminArea()) {
  const base = 'px-4 py-2 rounded-[6px] text-[0.9rem] font-semibold cursor-pointer disabled:opacity-50 disabled:cursor-default'
  if (kind === 'secondary') return `${base} bg-transparent border ${admin ? 'border-ac-line-strong text-fg-normal' : 'border-border text-content'}`
  if (kind === 'danger') return `${base} border-0 bg-ac-danger-solid text-white`
  return `${base} border-0 ${admin ? 'bg-ac-accent' : 'bg-red'} text-white`
}

type Props = {
  /** ohne onClose lässt sich das Fenster nicht wegklicken (kein ×, kein Esc, kein Klick daneben), z. B. Abmelde-Warnung */
  onClose?: () => void
  title?: ReactNode
  children: ReactNode
  /** Knopfleiste unten rechts */
  footer?: ReactNode
  size?: keyof typeof SIZES
  /** Klick auf den abgedunkelten Hintergrund schließt (Standard); aus bei Formularen, die nicht versehentlich verloren gehen sollen */
  closeOnBackdrop?: boolean
  /** Esc schließt (Standard); aus bei Formularen, die vorher kein Esc hatten und nicht versehentlich verloren gehen sollen */
  closeOnEscape?: boolean
  /** zusätzliche Klassen für die Fensterfläche (z. B. eigene Höhe) */
  className?: string
  /** Inhalt ohne Innenabstand (eigene Aufteilung, z. B. Liste mit Seitenleiste) */
  bare?: boolean
}

/** Fenster über der Seite: per Portal am <body>, mit Titelzeile, Esc und Klick daneben zum Schließen. */
export default function Modal({ onClose, title, children, footer, size = 'md', closeOnBackdrop = true, closeOnEscape = true, className = '', bare = false }: Props) {
  const { t } = useTranslation()
  const titleId = useId()
  const panel = useRef<HTMLDivElement>(null)
  const close = useEffectEvent(() => { if (closeOnEscape) onClose?.() })
  const admin = inAdminArea()

  useEffect(() => {
    const me = Symbol('modal')
    stack.push(me)
    closeInfoModal()
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null
    if (!panel.current?.contains(document.activeElement)) panel.current?.focus()
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && stack[stack.length - 1] === me) { e.stopPropagation(); close() } }
    window.addEventListener('keydown', onKey)
    return () => {
      window.removeEventListener('keydown', onKey)
      stack.splice(stack.indexOf(me), 1)
      previous?.focus()
    }
  }, [])

  // Das Portal hängt außerhalb von .admin-layout. Im Admin bekommt das Fenster deshalb eine eigene .admin-layout-Hülle
  // (display: contents, ohne eigene Fläche): Farbschema der Eingabefelder, Knopf-Hover und 16 px Schrift in Feldern am Handy
  // gelten dann wie auf der Seite.
  const themeHull = (node: ReactNode) => admin
    ? <div className="admin-layout contents" data-admin-theme={document.body.dataset.adminTheme}>{node}</div>
    : node

  return createPortal(
    <div className="fixed inset-0 z-1000 flex items-center justify-center p-4 bg-black/65"
      onMouseDown={e => { if (onClose && closeOnBackdrop && e.target === e.currentTarget) onClose() }}>
      {themeHull(<div ref={panel} role="dialog" aria-modal="true" aria-labelledby={title ? titleId : undefined} tabIndex={-1}
        className={`w-full ${SIZES[size]} max-h-[90dvh] flex flex-col rounded-[12px] border shadow-[0_8px_40px_rgba(0,0,0,0.5)] outline-none ${admin ? 'bg-ac-raised border-ac-line-strong text-fg-strong' : 'bg-surface border-border text-content'} ${className}`}>
        {title != null && (
          <div className={`flex items-center justify-between gap-3 px-5 py-3 border-b ${admin ? 'border-ac-line' : 'border-border'}`}>
            <h2 id={titleId} className="m-0 text-[1.05rem] font-semibold">{title}</h2>
            {onClose && <button type="button" onClick={onClose} aria-label={t('common.close')} title={t('common.close')}
              className={`[background:none] border-0 text-[22px] leading-none cursor-pointer px-1 ${admin ? 'text-fg-muted' : 'text-muted'}`}>×</button>}
          </div>
        )}
        <div className={bare ? "min-h-0 flex-1 flex flex-col" : "px-5 py-4 overflow-y-auto"}>{children}</div>
        {footer != null && <div className={`flex flex-wrap justify-end gap-2 px-5 py-3 border-t ${admin ? 'border-ac-line' : 'border-border'}`}>{footer}</div>}
      </div>)}
    </div>,
    document.body,
  )
}
