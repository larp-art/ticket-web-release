import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../../api/client'
import { GroupsModal } from '../../../components/GroupsModal'
import BankSyncLink from '../../../components/BankSyncLink'
import type { GroupScheme } from '../../../utils/groupColors'
import { useTickets } from './ticketsContext'
import { downloadBlob } from './helpers'

const navLink = 'py-[6px] px-[16px] bg-ac-overlay border border-ac-line-strong rounded-[7px] text-fg-strong no-underline text-[13px] font-medium'
const navButton = 'py-[6px] px-[16px] bg-ac-overlay border border-ac-line-strong rounded-[7px] text-fg-strong cursor-pointer text-[13px] font-medium [font-family:inherit]'

/** Kopf der Ticketverwaltung: Navigation, Gruppenfarben, Export, Titel und Eingangstag für Zahlungen */
export function TicketsHeader({ assignedGroups, paidOn, onPaidOnChange }: {
  assignedGroups: string[]
  paidOn: string
  onPaidOnChange: (day: string) => void
}) {
  const { t } = useTranslation()
  const { slug, data, todayIso } = useTickets()
  const [showGroupsModal, setShowGroupsModal] = useState(false)
  const [groupColorOverrides, setGroupColorOverrides] = useState<Record<string, GroupScheme>>(() => {
    try {
      const raw = localStorage.getItem(`larp_dist_group_colors_${slug}`)
      return raw ? JSON.parse(raw) : {}
    } catch { return {} }
  })

  const handleGroupColorChange = (g: string, scheme: GroupScheme | null) => {
    setGroupColorOverrides(prev => {
      const next = { ...prev }
      if (scheme === null) delete next[g]
      else next[g] = scheme
      try { localStorage.setItem(`larp_dist_group_colors_${slug}`, JSON.stringify(next)) } catch { /* */ }
      return next
    })
  }

  const handleExport = async () => {
    const res = await apiClient.get(`/events/${slug}/registrations/export`, { responseType: 'blob' })
    downloadBlob(res.data as Blob, t('admin.eventTickets.fileRegistrations', { slug, date: new Date().toISOString().slice(0, 10) }))
  }

  return (
    <>
      <div className="flex flex-wrap items-center gap-2 md:gap-3">
        <Link to="/admin/tickets" className={navLink}>
          ← {t('admin.eventTickets.backToAllEvents')}
        </Link>
        <div className="hidden md:block w-[2px] h-[24px] bg-ac-fill-dim rounded-[1px] shrink-0" />
        <Link to={`/admin/tickets/${slug}/addons`} className={navLink}>
          {t('admin.eventTickets.addonBookings')}
        </Link>
        <Link to={`/admin/distribution/${slug}`} className={navLink}>
          {t('admin.eventTickets.playerDistribution')}
        </Link>
        <button onClick={() => setShowGroupsModal(true)} className={navButton}>
          {t('admin.playerDistribution.groups')}
        </button>
        <Link to={`/admin/druckvorlagen/${slug}`} target="_blank" className={navLink}>
          {t('admin.eventTickets.printTemplates')}
        </Link>
        <button onClick={handleExport} className={navButton}>
          {t('admin.eventTickets.excelExport')}
        </button>
        <BankSyncLink style={{ padding: '6px 16px', background: 'var(--ac-success-bg)', border: '1px solid var(--ac-success-strong)', borderRadius: 7, color: 'var(--ac-fg-success-bright)', textDecoration: 'none', fontSize: 13, fontWeight: 500, whiteSpace: 'nowrap' }} />
      </div>
      <h1 className="text-[1.4rem] font-bold mt-4 mb-3">{data.title}</h1>
      {data.paymentPolicy === 'Stages' && (
        <label className="flex flex-wrap items-center gap-2 mb-4 text-[0.85rem] text-fg-normal" data-paid-on>
          {t('admin.eventTickets.paidOnLabel')}
          <input type="date" value={paidOn} max={todayIso} onChange={e => onPaidOnChange(e.target.value > todayIso ? todayIso : e.target.value)}
            className="px-2 py-1 bg-ac-bg border border-ac-line-strong rounded text-fg-strong text-sm" />
          <span className="text-[0.78rem] text-fg-muted basis-full">{t('admin.eventTickets.paidOnHint')}</span>
        </label>
      )}
      {showGroupsModal && (
        <GroupsModal
          slug={slug}
          groups={assignedGroups}
          overrides={groupColorOverrides}
          onChange={handleGroupColorChange}
          onClose={() => setShowGroupsModal(false)}
        />
      )}
    </>
  )
}
