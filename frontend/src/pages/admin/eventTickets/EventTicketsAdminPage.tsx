import { useCallback, useState } from 'react'
import { useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import type { EventRegistration } from '../../../types/registration'
import { useIsMobile } from '../../../hooks/useIsMobile'
import { useTheme } from '../../../context/ThemeContext'
import { groupKey } from '../../../utils/groupColors'
import { uiLocale } from '../../../utils/format'
import { CharacterHistoryModal } from '../CharacterHistory'
import { TicketsContext, type TicketsContextValue } from './ticketsContext'
import { useCategoryCounts, useEventTickets, useTicketRights } from './useEventTickets'
import { useTicketMutations } from './useTicketMutations'
import { filterRegistrations, INITIAL_FILTERS, sortRegistrations, todayIsoDay } from './helpers'
import { STATUS_COLORS_DARK, STATUS_COLORS_LIGHT, STATUS_VALUES } from './constants'
import { TicketsHeader } from './TicketsHeader'
import { TicketsOverview } from './OverviewPanels'
import { ListHeader, StatusBadges, TicketFilterBar } from './TicketToolbar'
import { RegistrationRow } from './RegistrationRow'
import { EditRegistrationModal } from './EditRegistrationModal'
import { DeleteRegistrationModal, ImageLightbox, TestPaymentModal } from './TicketModals'

/** Ticketverwaltung einer Veranstaltung: Übersicht, Filter, Liste der Anmeldungen mit Details und Fenstern */
export default function EventTicketsAdminPage() {
  const { t } = useTranslation()
  const { slug = '' } = useParams<{ slug: string }>()
  const isMobile = useIsMobile()
  const { isLight } = useTheme()
  const { data, isLoading, perms, invoiceFlags, groupList, infomailTemplates } = useEventTickets(slug)
  const rights = useTicketRights(slug, perms)
  const counts = useCategoryCounts(data)
  const mutations = useTicketMutations(slug, data, counts, rights.canOverbook)

  const [filters, setFilters] = useState(INITIAL_FILTERS)
  const [expandedId, setExpandedId] = useState<string | null>(null)
  const todayIso = todayIsoDay()
  const [paidOn, setPaidOn] = useState(todayIso)
  const [previewTemplateId, setPreviewTemplateId] = useState('')
  // Fenster: Bearbeiten (Stand beim Öffnen), Löschen, Test-Zahlungsaufforderung, Charakterverlauf, Bild
  const [editing, setEditing] = useState<EventRegistration | null>(null)
  const [deletingId, setDeletingId] = useState<string | null>(null)
  const [testPayId, setTestPayId] = useState<string | null>(null)
  const [historyId, setHistoryId] = useState<string | null>(null)
  const closeHistory = useCallback(() => setHistoryId(null), [])
  const [lightboxUrl, setLightboxUrl] = useState<string | null>(null)

  if (isLoading) return <div className="p-8 text-admin-muted">{t('admin.common.loading')}</div>
  if (!data) return <div className="p-8 text-admin-muted">{t('admin.eventTickets.notFound')}</div>

  const statusColors = isLight ? STATUS_COLORS_LIGHT : STATUS_COLORS_DARK
  const statuses = STATUS_VALUES.map(value => ({ value, label: t(`public.myBooking.status.${value}`), color: statusColors[value] ?? 'var(--ac-fg-soft)' }))
  const statusMap = Object.fromEntries(statuses.map(s => [s.value, s]))
  const campGroups = data.campGroups ?? []
  const campOf = (id: string) => campGroups.find(c => c.id === data.campByRegistration?.[id])

  const assignedGroups = [...new Set([
    ...data.registrations.map(r => r.assignedGroup).filter((g): g is string => !!g),
    ...data.registrations.map(r => r.characterGroup).filter((g): g is string => !!g),
  ])].sort()
  const assignedRooms = [...new Set(
    data.registrations.map(r => r.assignedRoom).filter((r): r is string => !!r)
  )].sort()
  const filtered = filterRegistrations(data, filters, campOf)
  const sorted = sortRegistrations(filtered, filters, data.categories)
  const deletedCount = data.registrations.filter(r => r.isDeleted).length

  const ctx: TicketsContextValue = {
    slug, data, isMobile, rights, statuses, statusMap, infomailTemplates, invoiceFlags, paidOn, todayIso, campOf, mutations,
    openEdit: id => setEditing(data.registrations.find(r => r.id === id) ?? null),
    askDelete: setDeletingId,
    openTestPayment: setTestPayId,
    openHistory: setHistoryId,
    showImage: setLightboxUrl,
    previewTemplateId, setPreviewTemplateId,
  }
  const historyReg = historyId ? data.registrations.find(r => r.id === historyId) : undefined

  return (
    <TicketsContext.Provider value={ctx}>
      <div className="p-4 sm:p-8 w-full max-w-[1100px] mx-auto">
        <TicketsHeader assignedGroups={assignedGroups} paidOn={paidOn} onPaidOnChange={setPaidOn} />
        <TicketsOverview counts={counts} />
        <TicketFilterBar filters={filters} setFilters={setFilters} assignedGroups={assignedGroups} assignedRooms={assignedRooms} />
        <StatusBadges filters={filters} setFilters={setFilters} />

        <datalist id="assigned-groups">
          {/* Gruppen dieser Veranstaltung und die Gruppenliste der Instanz, jeder Name nur einmal */}
          {[...new Map([...assignedGroups, ...groupList].map(g => [groupKey(g), g] as const)).values()]
            .sort((a, b) => a.localeCompare(b, uiLocale()))
            .map(g => <option key={g} value={g} />)}
        </datalist>

        <ListHeader filters={filters} setFilters={setFilters} />

        {filtered.length === 0 && !filters.showDeleted && deletedCount > 0 && (
          <p className="text-admin-muted text-[0.82rem]">
            {t('admin.eventTickets.noVisibleResultsHidden', { count: deletedCount })}
          </p>
        )}
        {sorted.length === 0 && <p className="text-admin-muted">{t('admin.eventTickets.noResults')}</p>}

        <div className="flex flex-col gap-2">
          {sorted.map(reg => (
            <RegistrationRow key={reg.id} reg={reg} filterAddon={filters.addon}
              expanded={expandedId === reg.id} onToggle={() => setExpandedId(expandedId === reg.id ? null : reg.id)} />
          ))}
        </div>

        {historyReg && (
          <CharacterHistoryModal slug={slug} registrationId={historyReg.id} name={`${historyReg.firstName} ${historyReg.lastName}`}
            changedAt={historyReg.characterChangedAt} canWrite={rights.canWrite} onClose={closeHistory} />
        )}

        {/* Gelöschte anzeigen Checkbox */}
        {deletedCount > 0 && (
          <div className="mt-5 pt-4 border-t border-ac-overlay">
            <label className="flex items-center gap-[8px] cursor-pointer text-[length:0.85rem] text-fg-muted">
              <input type="checkbox" checked={filters.showDeleted} onChange={e => setFilters(f => ({ ...f, showDeleted: e.target.checked }))} />
              {t('admin.eventTickets.showDeletedTickets', { count: deletedCount })}
            </label>
          </div>
        )}

        {deletingId && (
          <DeleteRegistrationModal registrationId={deletingId} onClose={() => setDeletingId(null)}
            onDeleted={() => { setDeletingId(null); setExpandedId(null) }} />
        )}
        {editing && <EditRegistrationModal key={editing.id} registration={editing} onClose={() => setEditing(null)} />}
        {lightboxUrl && <ImageLightbox url={lightboxUrl} onClose={() => setLightboxUrl(null)} />}
        {testPayId && <TestPaymentModal key={testPayId} registrationId={testPayId} onClose={() => setTestPayId(null)} />}
      </div>
    </TicketsContext.Provider>
  )
}
