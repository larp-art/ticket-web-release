import { useCallback, useEffect, useLayoutEffect, useRef, useState, type MouseEvent, type PointerEvent, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { useTranslation } from 'react-i18next'

const WIDTH = 360
const MARGIN = 16
const GAP = 12

// Es ist immer nur ein Infofenster offen. Andere Modale schließen es beim Öffnen über closeInfoModal.
let closeOpen: (() => void) | null = null
export const closeInfoModal = () => closeOpen?.()

const clamp = (value: number, min: number, max: number) => Math.max(min, Math.min(value, Math.max(min, max)))

// (i)-Knopf mit verschiebbarem Infofenster. Das Fenster öffnet sich rechts neben dem umgebenden Element mit
// data-info-anchor (ohne Platz links davon) und schließt sich über das x, mit Esc oder beim Öffnen eines weiteren Modals.
export function InfoButton({ title, children }: { title: string; children: ReactNode }) {
  const { t } = useTranslation()
  const [pos, setPos] = useState<{ x: number; y: number } | null>(null)
  const dialog = useRef<HTMLDivElement>(null)
  const dragOffset = useRef<{ x: number; y: number } | null>(null)
  const isOpen = pos != null

  const close = useCallback(function closeSelf() {
    setPos(null)
    if (closeOpen === closeSelf) closeOpen = null
  }, [])

  useEffect(() => () => { if (closeOpen === close) closeOpen = null }, [close])

  useEffect(() => {
    if (!isOpen) return
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') close() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [isOpen, close])

  // Erst nach dem Öffnen ist die Höhe bekannt: Das Fenster darf nicht unten aus dem Bild ragen.
  useLayoutEffect(() => {
    if (!isOpen || !dialog.current) return
    const height = dialog.current.getBoundingClientRect().height
    setPos(p => p && { x: p.x, y: clamp(p.y, MARGIN, window.innerHeight - height - MARGIN) })
  }, [isOpen])

  const toggle = (e: MouseEvent<HTMLButtonElement>) => {
    closeInfoModal()
    if (isOpen) return
    const anchor = (e.currentTarget.closest('[data-info-anchor]') ?? e.currentTarget).getBoundingClientRect()
    const width = Math.min(WIDTH, window.innerWidth - 2 * MARGIN)
    const right = anchor.right + GAP
    const x = right + width <= window.innerWidth - MARGIN ? right : anchor.left - GAP - width
    setPos({ x: clamp(x, MARGIN, window.innerWidth - width - MARGIN), y: anchor.top })
    closeOpen = close
  }

  const startDrag = (e: PointerEvent<HTMLDivElement>) => {
    if (!pos) return
    e.currentTarget.setPointerCapture(e.pointerId)
    dragOffset.current = { x: e.clientX - pos.x, y: e.clientY - pos.y }
  }
  const drag = (e: PointerEvent<HTMLDivElement>) => {
    if (!dragOffset.current || !dialog.current) return
    const width = dialog.current.getBoundingClientRect().width
    setPos({
      x: clamp(e.clientX - dragOffset.current.x, 0, window.innerWidth - width),
      y: clamp(e.clientY - dragOffset.current.y, 0, window.innerHeight - 48),
    })
  }
  const endDrag = () => { dragOffset.current = null }

  return (
    <>
      <button type="button" onClick={toggle} aria-label={title} aria-expanded={isOpen} title={title}
        className="inline-flex items-center justify-center w-5 h-5 p-0 rounded-full border border-ac-fill bg-transparent text-fg-normal text-[12px] font-semibold leading-none cursor-pointer hover:text-fg-bright hover:border-ac-fill-light">
        i
      </button>
      {pos && createPortal(
        <div ref={dialog} role="dialog" aria-modal="false" aria-label={title} onClick={e => e.stopPropagation()}
          className="fixed z-1100 flex flex-col bg-ac-raised border border-ac-line-strong rounded-[12px] shadow-[0_8px_30px_rgba(0,0,0,0.6)]" style={{ left: pos.x, top: pos.y, width: WIDTH, maxWidth: `calc(100vw - ${2 * MARGIN}px)`, maxHeight: `calc(100vh - ${2 * MARGIN}px)` }}>
          <div onPointerDown={startDrag} onPointerMove={drag} onPointerUp={endDrag} onPointerCancel={endDrag}
            className="flex items-center justify-between gap-2 px-4 py-3 border-b border-ac-line select-none cursor-move touch-none">
            <h2 className="m-0 text-[15px] text-fg-strong">{title}</h2>
            <button type="button" onClick={close} onPointerDown={e => e.stopPropagation()} aria-label={t('common.close')} title={t('common.close')}
              className="[background:none] border-0 text-fg-muted text-[22px] leading-none cursor-pointer py-0 px-[2px]">×</button>
          </div>
          <div className="px-4 py-3 overflow-y-auto text-[0.82rem] text-fg-normal flex flex-col gap-3">{children}</div>
        </div>,
        document.body,
      )}
    </>
  )
}
