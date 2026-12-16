import { useTranslation } from 'react-i18next'
import type { EventRegistration } from '../../../types/registration'
import { uiLocale } from '../../../utils/format'
import { useTickets } from './ticketsContext'
import { ticketApplications } from './helpers'

/** "B" je nach Stand der Bewerbungen: zugelassen, Zulassung offen, in Prüfung, angefordert/abgelehnt */
export function ApplicationIcon({ reg }: { reg: EventRegistration }) {
  const { t } = useTranslation()
  const appStatus = reg.application?.status
  const appStates = ticketApplications(reg)
  if (appStates.admitted) {
    return (
      <span title={t('admin.eventTickets.applicationAdmittedTooltip')} className="w-[20px] h-[20px] rounded-[3px] border border-ac-success-line bg-ac-success-bg text-fg-success text-[11px] font-bold flex items-center justify-center leading-none">B</span>
    )
  }
  if (!appStates.pending && appStates.admissionOpen) {
    return (
      <span title={t('admin.eventTickets.applicationAdmissionOpenTooltip')} className="w-[20px] h-[20px] rounded-[3px] border border-ac-info-line bg-ac-info-bg text-fg-info text-[11px] font-bold flex items-center justify-center leading-none">B</span>
    )
  }
  if (appStates.pending) {
    return (
      <span title={t('admin.eventTickets.applicationPendingTooltip')} className="w-[20px] h-[20px] rounded-[3px] border border-ac-warning-line bg-ac-warning-bg text-fg-warning-dim text-[11px] font-bold flex items-center justify-center leading-none">B</span>
    )
  }
  if (reg.applicationRequestedAt || appStatus === 'Rejected') {
    return (
      <span title={t('admin.eventTickets.applicationRequestedTooltip')} className="w-[20px] h-[20px] rounded-[3px] border border-ac-danger-deep bg-ac-danger-bg text-fg-danger-strong text-[11px] font-bold flex items-center justify-center leading-none">B</span>
    )
  }
  return null
}

/** "A" ausgecheckt, "E" eingecheckt bzw. bereit zum Einchecken (bezahlt) */
export function CheckinIcon({ reg }: { reg: EventRegistration }) {
  const { t } = useTranslation()
  const { rights, mutations: { checkin } } = useTickets()
  if (reg.checkedOut) {
    return (
      <span
        title={t('admin.eventTickets.checkedOutTooltip', { when: reg.checkedOutAt ? ` (${new Date(reg.checkedOutAt).toLocaleString(uiLocale())})` : '' })}
        className="w-[20px] h-[20px] rounded-[3px] border border-ac-fill bg-black text-white text-[11px] font-bold flex items-center justify-center leading-none">A</span>
    )
  }
  if (reg.checkedIn) {
    return (
      <span
        title={t('admin.eventTickets.checkedInTooltip', { when: reg.checkedInAt ? ` (${new Date(reg.checkedInAt).toLocaleString(uiLocale())})` : '' })}
        className="w-[20px] h-[20px] rounded-[3px] border border-ac-success-line bg-ac-success-bg text-fg-success text-[11px] font-bold flex items-center justify-center leading-none">E</span>
    )
  }
  if (reg.status === 'Paid') {
    const blueStyle = {
      width: 20, height: 20, borderRadius: 3,
      border: '1px solid var(--ac-info-line)', background: 'var(--ac-info-bg)',
      color: 'var(--ac-fg-info)', fontSize: 11, fontWeight: 700,
      display: 'flex' as const, alignItems: 'center' as const, justifyContent: 'center' as const, lineHeight: 1,
    }
    // Klickbar nur für Admin/Registrar — dieselben Rollen, die
    // POST /api/checkin/.../checkin serverseitig akzeptiert (siehe
    // CheckInController). Für andere Admin-Rollen (Editor, Kassenwart,
    // EventManager, Observer) bleibt es ein reiner Statushinweis, damit
    // kein Klick ins Leere (403) läuft.
    if (!rights.canWrite) {
      return <span title={t('admin.eventTickets.readyForCheckin')} style={blueStyle}>E</span>
    }
    return (
      <button
        title={t('admin.eventTickets.readyForCheckinClickable')}
        onClick={e => { e.stopPropagation(); checkin.mutate(reg.id) }}
        disabled={checkin.isPending && checkin.variables === reg.id}
        style={{ ...blueStyle, cursor: checkin.isPending ? 'default' : 'pointer' }}>E</button>
    )
  }
  return (
    <span title={t('admin.eventTickets.notReadyForCheckin')} className="w-[20px] h-[20px] rounded-[3px] border border-ac-line-strong bg-ac-raised text-fg-muted text-[11px] font-bold flex items-center justify-center leading-none">E</span>
  )
}
