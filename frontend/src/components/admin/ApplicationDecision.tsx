import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { applicationState } from '../../utils/applicationState'

interface Props {
  app: { status: string; isAdmitted?: boolean }
  /** Eine andere Bewerbung derselben Anmeldung ist zugelassen: annehmen geht weiterhin, zulassen nicht */
  otherAdmitted: boolean
  /** Ohne Anmeldung (sehr alte Bewerbungen) gibt es keine Zulassung */
  hasBooking?: boolean
  busy: boolean
  onDecide: (decision: 'Accepted' | 'Rejected' | 'Pending', options?: { note?: string; admit?: boolean }) => void
  onAdmission: (admitted: boolean) => void
}

const btnCls = 'flex-1 min-w-[150px] px-3 py-2 rounded border text-[0.85rem] font-semibold cursor-pointer disabled:opacity-60'
const acceptCls = `${btnCls} bg-[color:var(--ac-1a3a1a,#1a3a1a)] border-[color:var(--ac-2a6a2a,#2a6a2a)] text-[color:var(--acf-88ff88,#88ff88)]`
const rejectCls = `${btnCls} bg-[color:var(--ac-3a1a1a,#3a1a1a)] border-[color:var(--ac-6a2a2a,#6a2a2a)] text-[color:var(--acf-ff8888,#ff8888)]`
const linkCls = 'text-[0.8rem] text-admin-muted bg-transparent border-0 p-0 cursor-pointer underline disabled:opacity-60'

/** Knöpfe zu einer Bewerbung: annehmen (mit offener Zulassung oder gleich zugelassen), ablehnen, Zulassung setzen und zurücknehmen */
export default function ApplicationDecision({ app, otherAdmitted, hasBooking = true, busy, onDecide, onAdmission }: Props) {
  const { t } = useTranslation()
  const [note, setNote] = useState('')
  const state = applicationState(app, hasBooking)
  const canAdmit = hasBooking && !otherAdmitted

  return (
    <div className="flex flex-col gap-2" data-testid="application-decision">
      {otherAdmitted && <p className="text-[0.78rem] text-admin-muted m-0">{t('admin.characterApplication.otherAdmitted')}</p>}

      {state === 'Pending' && (
        <>
          <div className="flex flex-wrap gap-2">
            <button type="button" disabled={busy} className={acceptCls} onClick={() => onDecide('Accepted')}>
              ✓ {t('admin.characterApplication.accept')}
            </button>
            {canAdmit && (
              <button type="button" disabled={busy} className={acceptCls} onClick={() => onDecide('Accepted', { admit: true })}>
                ✓ {t('admin.characterApplication.acceptAndAdmit')}
              </button>
            )}
            <button type="button" disabled={busy} className={rejectCls} onClick={() => onDecide('Rejected', { note: note || undefined })}>
              ✗ {t('admin.characterApplication.reject')}
            </button>
          </div>
          {hasBooking && <p className="text-[0.78rem] text-admin-muted m-0">{t('admin.characterApplication.acceptHint')}</p>}
          <input value={note} onChange={e => setNote(e.target.value)} placeholder={t('admin.characterApplication.rejectNotePlaceholder')}
            className="w-full px-2 py-1.5 bg-admin-surface border border-admin-border rounded text-admin-text text-[0.85rem]" />
        </>
      )}

      {state === 'AdmissionOpen' && canAdmit && (
        <div className="flex">
          <button type="button" disabled={busy} className={acceptCls} onClick={() => onAdmission(true)}>
            ✓ {t('admin.characterApplication.admit')}
          </button>
        </div>
      )}

      {state !== 'Pending' && (
        <div className="flex flex-wrap gap-x-4 gap-y-2">
          {state === 'Admitted' && (
            <button type="button" disabled={busy} className={linkCls}
              onClick={() => { if (window.confirm(t('admin.characterApplication.revokeConfirm'))) onAdmission(false) }}>
              {t('admin.characterApplication.revokeAdmission')}
            </button>
          )}
          <button type="button" disabled={busy} className={linkCls}
            onClick={() => { if (state !== 'Admitted' || window.confirm(t('admin.characterApplication.resetAdmittedConfirm'))) onDecide('Pending') }}>
            {t('admin.characterApplication.resetToOpen')}
          </button>
        </div>
      )}
    </div>
  )
}
