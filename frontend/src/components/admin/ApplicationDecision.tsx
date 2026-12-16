import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { applicationState } from '../../utils/applicationState'
import { useDialogs } from '../ui/DialogProvider'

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
const acceptCls = `${btnCls} bg-ac-success-bg-strong border-ac-success-strong text-fg-success-bright`
const rejectCls = `${btnCls} bg-ac-danger-bg-strong border-ac-danger-line text-fg-danger`
const linkCls = 'text-[0.8rem] text-admin-muted bg-transparent border-0 p-0 cursor-pointer underline disabled:opacity-60'

/** Knöpfe zu einer Bewerbung: annehmen (mit offener Zulassung oder gleich zugelassen), ablehnen, Zulassung setzen und zurücknehmen */
export default function ApplicationDecision({ app, otherAdmitted, hasBooking = true, busy, onDecide, onAdmission }: Props) {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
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
              onClick={async () => { if (await confirm({ message: t('admin.characterApplication.revokeConfirm'), danger: true })) onAdmission(false) }}>
              {t('admin.characterApplication.revokeAdmission')}
            </button>
          )}
          <button type="button" disabled={busy} className={linkCls}
            onClick={async () => { if (state !== 'Admitted' || await confirm({ message: t('admin.characterApplication.resetAdmittedConfirm'), danger: true })) onDecide('Pending') }}>
            {t('admin.characterApplication.resetToOpen')}
          </button>
        </div>
      )}
    </div>
  )
}
