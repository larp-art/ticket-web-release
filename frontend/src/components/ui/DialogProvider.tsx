import { createContext, useCallback, useContext, useMemo, useRef, useState, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import Modal, { inAdminArea, modalButtonClass } from './Modal'

// Ersatz für window.alert/window.confirm: gleiche Optik wie die übrigen Fenster, im Admin-Theme, übersetzbare Knöpfe.
//   const { confirm, alert, notify } = useDialogs()
//   if (!(await confirm({ message: t('…'), danger: true }))) return
//   await alert(t('…'))        Hinweis, den man bestätigen muss (Fehler)
//   notify(t('…'))             kurze Meldung unten rechts, verschwindet von selbst (Erfolg)

export type ConfirmOptions = { title?: string; message: ReactNode; confirmLabel?: string; cancelLabel?: string; danger?: boolean }
export type AlertOptions = { title?: string; message: ReactNode }
type NotifyKind = 'success' | 'error' | 'info'

type Dialogs = {
  confirm: (options: string | ConfirmOptions) => Promise<boolean>
  alert: (options: string | AlertOptions) => Promise<void>
  notify: (message: string, kind?: NotifyKind) => void
}

type Pending =
  | { id: number; kind: 'confirm'; options: ConfirmOptions; resolve: (ok: boolean) => void }
  | { id: number; kind: 'alert'; options: AlertOptions; resolve: () => void }

const DialogContext = createContext<Dialogs | null>(null)
const NOTIFY_MS = 3500

export function DialogProvider({ children }: { children: ReactNode }) {
  const [queue, setQueue] = useState<Pending[]>([])
  const [toasts, setToasts] = useState<{ id: number; message: string; kind: NotifyKind }[]>([])
  const nextId = useRef(0)

  const confirm = useCallback((options: string | ConfirmOptions) => new Promise<boolean>(resolve => {
    const opts = typeof options === 'string' ? { message: options } : options
    setQueue(q => [...q, { id: ++nextId.current, kind: 'confirm', options: opts, resolve }])
  }), [])
  const alert = useCallback((options: string | AlertOptions) => new Promise<void>(resolve => {
    const opts = typeof options === 'string' ? { message: options } : options
    setQueue(q => [...q, { id: ++nextId.current, kind: 'alert', options: opts, resolve }])
  }), [])
  const notify = useCallback((message: string, kind: NotifyKind = 'success') => {
    const id = ++nextId.current
    setToasts(list => [...list, { id, message, kind }])
    setTimeout(() => setToasts(list => list.filter(x => x.id !== id)), NOTIFY_MS)
  }, [])

  const value = useMemo(() => ({ confirm, alert, notify }), [confirm, alert, notify])
  const current = queue[0]
  const finish = (ok: boolean) => {
    if (!current) return
    if (current.kind === 'confirm') current.resolve(ok); else current.resolve()
    setQueue(q => q.slice(1))
  }

  return (
    <DialogContext.Provider value={value}>
      {children}
      {current && <DialogView key={current.id} pending={current} onDone={finish} />}
      {toasts.length > 0 && (
        <div className="fixed bottom-4 right-4 z-1200 flex flex-col gap-2 max-w-[min(420px,calc(100vw-2rem))]" role="status" aria-live="polite">
          {toasts.map(x => (
            <div key={x.id} className={`px-4 py-3 rounded-[8px] border text-[0.9rem] shadow-[0_4px_16px_rgba(0,0,0,0.4)] ${
              x.kind === 'error' ? 'bg-ac-danger-bg-strong border-ac-danger-line text-fg-danger'
              : x.kind === 'info' ? 'bg-ac-info-bg-strong border-ac-info-line text-fg-info'
              : 'bg-ac-success-bg-strong border-ac-success-line text-fg-success-soft'}`}>
              {x.message}
            </div>
          ))}
        </div>
      )}
    </DialogContext.Provider>
  )
}

function DialogView({ pending, onDone }: { pending: Pending; onDone: (ok: boolean) => void }) {
  const { t } = useTranslation()
  const admin = inAdminArea()
  const { options } = pending
  const isConfirm = pending.kind === 'confirm'
  const confirmOpts = isConfirm ? pending.options : null
  return (
    <Modal size="sm" onClose={() => onDone(false)} title={options.title} closeOnBackdrop={!isConfirm}
      footer={<>
        {isConfirm && <button type="button" className={modalButtonClass('secondary', admin)} onClick={() => onDone(false)}>
          {confirmOpts?.cancelLabel ?? t('common.cancel')}</button>}
        <button type="button" autoFocus className={modalButtonClass(confirmOpts?.danger ? 'danger' : 'primary', admin)} onClick={() => onDone(true)}>
          {confirmOpts?.confirmLabel ?? t('common.ok')}</button>
      </>}>
      <div className="whitespace-pre-line text-[0.95rem] leading-[1.5]">{options.message}</div>
    </Modal>
  )
}

export function useDialogs(): Dialogs {
  const ctx = useContext(DialogContext)
  if (!ctx) throw new Error('useDialogs braucht <DialogProvider> (App.tsx)')
  return ctx
}
