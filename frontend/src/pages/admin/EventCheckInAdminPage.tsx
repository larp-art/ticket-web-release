import { useMemo, useState } from 'react'
import { createPortal } from 'react-dom'
import { useParams, Link } from 'react-router-dom'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useDialogs } from '../../components/ui/DialogProvider'
import { EventRight, useEventAccess, useGlobalRoles } from '../../hooks/useEventAccess'
import { CheckInDetailModal, depositHeld } from './CheckInDetailModal'
import { QuickRegistrationModal } from './QuickRegistrationModal'
import { DevicesPanel, ConflictsPanel, OperationLogPanel, useOpenConflictCount } from './CheckInManagement'
import { useIsMobile } from '../../hooks/useIsMobile'
import { formatDateTime } from '../../utils/format'
import { errorText } from '../../utils/errorText'
import CameraScanner from '../../components/admin/CameraScanner'
import WayfindingMap from '../../components/admin/WayfindingMap'

interface CheckInParticipant {
  id: string
  ticketNumber?: number | null
  firstName: string
  lastName: string
  email: string
  category: string
  status: string
  checkedIn: boolean
  checkedInAt?: string | null
  // Abreise (Auschecken in der Check-In-App)
  checkedOut?: boolean
  checkedOutAt?: string | null
  address: string
  birthDate: string
  importantInfo?: string | null
  assignedRoom?: string | null
  assignedGroup?: string | null
  paidAmount?: number | null
  characterName?: string | null
  onSitePaymentSurchargeAmount?: number | null
  categoryPrice?: number | null
  depositAmount?: number | null
  paidDeposit?: number | null
  depositReturned?: number | null
  checkInCode?: string | null
}

type Tab = 'participants' | 'conflicts' | 'devices' | 'log'
// Anwesenheit: vor Ort = eingecheckt und nicht abgereist
type Presence = 'all' | 'onSite' | 'left' | 'notYet'
const presenceOf = (p: { checkedIn: boolean; checkedOut?: boolean }): Exclude<Presence, 'all'> =>
  !p.checkedIn ? 'notYet' : p.checkedOut ? 'left' : 'onSite'

interface CheckInConfig {
  checkInCanCreateTickets: boolean
  checkInCanEditTickets: boolean
  // Wegweiser (Kachel "Check-In"): Platz der Person auf der Karte der Spielerverteilung
  checkInMapWeb?: boolean
}

const CAN_CHECKOUT_ROLES = ['Admin', 'Registrar']
// Einchecken und Auschecken in der Liste gleich groß
const rowButton = { width: 150, padding: '0.45rem 0.5rem', borderRadius: 6, fontSize: '0.85rem', fontWeight: 700 } as const
const ACTIONABLE_STATUSES = ['Confirmed', 'Paid', 'PartialPayment']

export default function EventCheckInAdminPage() {
  const { t } = useTranslation()
  const { alert } = useDialogs()
  const isMobile = useIsMobile()
  const { slug } = useParams<{ slug: string }>()
  const roles = useGlobalRoles()
  const access = useEventAccess()
  const queryClient = useQueryClient()
  const [search, setSearch] = useState('')
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [showAll, setShowAll] = useState(false)
  const [presence, setPresence] = useState<Presence>('all')
  const [showQuickForm, setShowQuickForm] = useState(false)
  const [scanning, setScanning] = useState(false)
  const [mapFor, setMapFor] = useState<{ id: string; name: string } | null>(null)
  const [tab, setTab] = useState<Tab>('participants')
  // Schutz vor versehentlichem Auschecken: erst oben freischalten, gilt bis zum Neuladen
  const [checkoutEnabled, setCheckoutEnabled] = useState(false)

  // Geräte, Konflikte und Protokoll der Check-In-App nur mit "Check-In-Konflikte lösen"
  const { data: perms } = useQuery({
    queryKey: ['permissions'],
    queryFn: () => apiClient.get<{ canResolveCheckInConflicts?: boolean }>('/permissions').then(r => r.data),
  })
  const canManageApp = !!perms?.canResolveCheckInConflicts || access.has(slug, EventRight.Admin)
  const { data: openConflicts = 0 } = useOpenConflictCount(slug, canManageApp)

  const canCheckout = roles.some(r => CAN_CHECKOUT_ROLES.includes(r)) || access.has(slug, EventRight.Tickets)
  // Was nur Check-In-Personal zusätzlich darf, bestimmt die Veranstaltung (Antwort des Servers)
  const isCheckInOnly = !canCheckout

  const { data: participants = [], isLoading } = useQuery({
    queryKey: ['checkin-participants', slug],
    queryFn: () => apiClient.get<CheckInParticipant[]>(`/checkin/${slug}/participants`).then(r => r.data),
    enabled: !!slug,
  })

  // Nur relevant für reine CheckIn-Accounts — Admin/Registrar sind unabhängig davon immer
  // uneingeschränkt (siehe CheckInController.GetConfig, das das serverseitig auflöst).
  const { data: config } = useQuery({
    queryKey: ['checkin-config', slug],
    queryFn: () => apiClient.get<CheckInConfig>(`/checkin/${slug}/config`).then(r => r.data),
    enabled: !!slug,
  })
  const canCreateTickets = !isCheckInOnly || (config?.checkInCanCreateTickets ?? false)
  const canEditTickets = !isCheckInOnly || (config?.checkInCanEditTickets ?? false)

  const filtered = useMemo(() => {
    const byStatus = (showAll ? participants : participants.filter(p => ACTIONABLE_STATUSES.includes(p.status)))
      .filter(p => presence === 'all' || presenceOf(p) === presence)
    const s = search.trim().toLowerCase()
    if (!s) return byStatus
    // Gescannter Ticketcode (40 Ziffern, z.B. per USB-Handscanner) — auch Anmeldungen außerhalb des Statusfilters
    const digits = s.replace(/\s/g, '')
    if (/^\d{40}$/.test(digits)) return participants.filter(p => p.checkInCode === digits)
    return byStatus.filter(p =>
      `${p.firstName} ${p.lastName}`.toLowerCase().includes(s) ||
      p.email.toLowerCase().includes(s) ||
      String(p.ticketNumber ?? '').includes(s))
  }, [participants, search, showAll, presence])
  const onSiteCount = participants.filter(p => presenceOf(p) === 'onSite').length
  const leftCount = participants.filter(p => presenceOf(p) === 'left').length

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['checkin-participants', slug] })

  const markPaidMutation = useMutation({
    mutationFn: ({ id, waiveSurcharge }: { id: string; waiveSurcharge: boolean }) =>
      apiClient.post(`/checkin/${slug}/participants/${id}/mark-paid`, { waiveSurcharge }),
    onSuccess: invalidate,
    onError: (err: unknown) => alert(errorText(err) ?? t('admin.eventCheckIn.actionFailed')),
  })

  const onActionError = (err: unknown) => alert(errorText(err) ?? t('admin.eventCheckIn.actionFailed'))

  // Einchecken, auch Abgereiste wieder (Wiederkehr)
  const checkinMutation = useMutation({
    mutationFn: (p: CheckInParticipant) => apiClient.post(`/checkin/${slug}/participants/${p.id}/checkin`),
    onSuccess: invalidate,
    onError: onActionError,
  })
  // "Check-in aufheben" korrigiert einen versehentlichen Check-in
  const undoCheckinMutation = useMutation({
    mutationFn: (p: CheckInParticipant) => apiClient.delete(`/checkin/${slug}/participants/${p.id}/checkin`),
    onSuccess: invalidate,
    onError: onActionError,
  })
  // Reguläre Abreise
  const checkoutMutation = useMutation({
    mutationFn: ({ id, depositReturned, depositNote }: { id: string; depositReturned?: number; depositNote?: string }) =>
      apiClient.post(`/checkin/${slug}/participants/${id}/checkout`, { depositReturned, depositNote }),
    onSuccess: invalidate,
    onError: onActionError,
  })
  const checkinBusy = checkinMutation.isPending || undoCheckinMutation.isPending || checkoutMutation.isPending
  // Mit Kaution braucht das Auschecken Betrag und ggf. Grund — dafür das Detailfenster
  const startCheckout = (p: CheckInParticipant) => depositHeld(p) > 0
    ? setSelectedId(p.id)
    : checkoutMutation.mutate({ id: p.id })

  const selected = participants.find(p => p.id === selectedId) ?? null

  // Handy: Name mit Charakter/Ticketart/Platz darunter, rechts der Knopf
  const cols = isMobile ? 'minmax(0,1fr) auto' : '1fr 180px 160px 160px 170px'
  const actionButton = isMobile ? { ...rowButton, width: 116, minHeight: 40 } : rowButton

  return (
    <div className="max-w-[1100px] my-0 mx-auto w-full" style={{ padding: isMobile ? '1rem' : '2rem' }}>
      <Link to="/admin/checkin" className="text-fg-muted text-[length:0.85rem] no-underline">← {t('admin.eventCheckIn.backToCheckIn')}</Link>
      <div className="flex items-center gap-4 flex-wrap mt-1 mx-0 mb-4">
        <h1 className="text-[length:1.4rem]! font-bold m-0">{t('admin.eventCheckIn.title')}</h1>
        <button onClick={() => setCheckoutEnabled(v => !v)} aria-pressed={checkoutEnabled}
          className="py-[0.4rem] px-[0.9rem] rounded-[6px] text-[length:0.85rem] font-semibold cursor-pointer" style={{ background: checkoutEnabled ? 'var(--ac-warning-bg-strong)' : 'var(--ac-raised)', border: `1px solid ${checkoutEnabled ? 'var(--ac-warning-strong)' : 'var(--ac-line-strong)'}`, color: checkoutEnabled ? 'var(--ac-fg-warning-bright)' : 'var(--ac-fg-soft)' }}>
          {checkoutEnabled ? '✓ ' : ''}{t('admin.eventCheckIn.enableCheckout')}
        </button>
      </div>

      {canManageApp && (
        <div className="flex gap-1 border-b border-b-ac-line-soft mb-5" style={{ flexWrap: isMobile ? 'nowrap' : 'wrap', overflowX: isMobile ? 'auto' : undefined }}>
          {(['participants', 'conflicts', 'devices', 'log'] as Tab[]).map(k => (
            <button key={k} onClick={() => setTab(k)}
              className="whitespace-nowrap bg-transparent border-0 cursor-pointer font-semibold -mb-[1px]" style={{ padding: isMobile ? '0.5rem 0.35rem' : '0.5rem 1rem', fontSize: isMobile ? '0.8rem' : '0.88rem', color: tab === k ? 'var(--ac-fg-strong)' : 'var(--ac-fg-muted)', borderBottom: `2px solid ${tab === k ? 'var(--ac-danger-strong)' : 'transparent'}` }}>
              {t(`admin.checkInApp.tabs.${k}`)}
              {k === 'conflicts' && openConflicts > 0 && (
                <span className="bg-[#b07800] text-white rounded-[10px] py-0 px-[0.45rem] text-[length:0.72rem]" style={{ marginLeft: isMobile ? 4 : 6 }}>{openConflicts}</span>
              )}
            </button>
          ))}
        </div>
      )}

      {tab === 'conflicts' && slug && <ConflictsPanel slug={slug} />}
      {tab === 'devices' && slug && <DevicesPanel slug={slug} />}
      {tab === 'log' && slug && <OperationLogPanel slug={slug} />}

      {/* Kamera-Scan: Der Code öffnet das Ticket direkt, auch außerhalb der gesetzten Filter */}
      {scanning && (
        <CameraScanner onClose={() => setScanning(false)} onCode={digits => {
          const hit = participants.find(p => p.checkInCode === digits)
          if (!hit) return false
          setScanning(false)
          setSearch(digits)
          setSelectedId(hit.id)
          return true
        }} />
      )}

      {tab === 'participants' && <>
      <div className="flex items-center gap-4 flex-wrap mb-5">
        <input
          type="text"
          placeholder={t('admin.eventCheckIn.searchPlaceholder')}
          value={search}
          onChange={e => setSearch(e.target.value)}
          onKeyDown={e => { if (e.key === 'Enter' && filtered.length === 1) setSelectedId(filtered[0].id) }}
          className="flex-[1_1_300px] py-2 px-3 rounded-[6px] bg-ac-surface! border! border-ac-line-soft! text-fg-strong! text-[length:0.9rem]!" style={{ maxWidth: isMobile ? '100%' : 400 }}
        />
        <button onClick={() => setScanning(true)} data-scan-camera
          className="py-2 px-4 rounded-[6px] text-[length:0.85rem] font-semibold cursor-pointer whitespace-nowrap bg-ac-line border border-ac-line-strong text-fg-strong">
          {t('admin.eventCheckIn.scan.button')}
        </button>
        <label className="flex items-center gap-[0.4rem] text-[length:0.82rem] text-fg-soft whitespace-nowrap">
          <input type="checkbox" checked={showAll} onChange={e => setShowAll(e.target.checked)} />
          {t('admin.eventCheckIn.showAll')}
        </label>
        <select value={presence} onChange={e => setPresence(e.target.value as Presence)}
          className="py-[0.4rem] px-2 rounded-[6px] bg-ac-surface! border! border-ac-line-soft! text-fg-strong! text-[length:0.82rem]!">
          {(['all', 'onSite', 'left', 'notYet'] as Presence[]).map(k => <option key={k} value={k}>{t(`admin.eventCheckIn.presence.${k}`)}</option>)}
        </select>
        <span className="text-[length:0.82rem] text-fg-soft whitespace-nowrap">
          {t('admin.eventCheckIn.presenceCounts', { onSite: onSiteCount, left: leftCount })}
        </span>
        {canCreateTickets && (
          <button onClick={() => setShowQuickForm(true)}
            className="ml-auto py-2 px-4 rounded-[6px] text-[length:0.85rem] font-semibold cursor-pointer bg-ac-line border border-ac-line-strong text-fg-strong">
            + {t('admin.eventCheckIn.newRegistration')}
          </button>
        )}
      </div>

      {isLoading && <p className="text-fg-subtle">{t('admin.common.loading')}</p>}

      {!isLoading && (
        <div className="border border-ac-line-soft rounded-[8px] overflow-hidden">
          {!isMobile && <div className="grid gap-2 py-[0.6rem] px-4 bg-ac-raised border-b border-b-ac-line-soft text-[length:0.78rem] font-semibold text-fg-muted uppercase" style={{ gridTemplateColumns: cols }}>
            <span>{t('admin.eventCheckIn.colName')}</span>
            <span>{t('admin.eventCheckIn.colCharacter')}</span>
            <span>{t('admin.eventCheckIn.colTicketType')}</span>
            <span>{t('admin.eventCheckIn.colSeat')}</span>
            <span>{t('admin.eventCheckIn.colCheckin')}</span>
          </div>}

          {filtered.map(p => {
            const isPaid = p.status === 'Paid'
            const onSite = p.checkedIn && !p.checkedOut
            return (
              <div key={p.id}
                onClick={() => setSelectedId(p.id)}
                data-testid="checkin-row"
                className="grid gap-2 border-b border-b-ac-overlay items-center cursor-pointer text-[length:0.88rem] hover:bg-ac-surface" style={{ gridTemplateColumns: cols, padding: isMobile ? '0.65rem 0.75rem' : '0.65rem 1rem' }}>
                <span className="text-fg-strong min-w-0 wrap-anywhere">
                  {p.ticketNumber != null && <span className="text-fg-subtle mr-[6px]">#{p.ticketNumber}</span>}
                  {p.firstName} {p.lastName}
                  {!ACTIONABLE_STATUSES.includes(p.status) && (
                    <span className="ml-[6px] text-[length:0.72rem] text-fg-attention border border-ac-attention/27 bg-ac-attention/13 rounded-[10px] py-[0.1rem] px-2">
                      {t(`public.myBooking.status.${p.status}`, { defaultValue: p.status })}
                    </span>
                  )}
                  {isMobile && (
                    <span className="block text-fg-soft text-[length:0.78rem] mt-[2px]">
                      {[p.characterName, p.category, p.assignedRoom].filter(Boolean).join(' · ')}
                    </span>
                  )}
                </span>
                {!isMobile && <>
                <span className="text-fg-soft">{p.characterName || '—'}</span>
                <span className="text-fg-soft">{p.category}</span>
                <span className="text-fg-soft">{p.assignedRoom || '—'}</span>
                </>}
                <span className="flex flex-col items-start gap-[2px]">
                  {onSite ? <>
                    <button
                      onClick={e => { e.stopPropagation(); startCheckout(p) }}
                      disabled={!checkoutEnabled || checkinBusy}
                      title={!checkoutEnabled ? t('admin.eventCheckIn.checkoutLocked') : undefined}
                      style={{
                        ...actionButton,
                        cursor: !checkoutEnabled || checkinBusy ? 'default' : 'pointer',
                        background: checkoutEnabled ? 'var(--ac-warning-bg-strong)' : 'var(--ac-raised)',
                        border: `1px solid ${checkoutEnabled ? 'var(--ac-warning-strong)' : 'var(--ac-line-soft)'}`,
                        color: checkoutEnabled ? 'var(--ac-fg-warning-bright)' : 'var(--ac-fg-faint)',
                      }}>
                      {t('admin.eventCheckIn.leave')}
                    </button>
                    {canCheckout && (
                      <button
                        onClick={e => { e.stopPropagation(); undoCheckinMutation.mutate(p) }}
                        disabled={checkinBusy}
                        className="py-[0.1rem] px-[0.4rem] bg-transparent border-0 text-[length:0.72rem] text-fg-muted underline" style={{ cursor: checkinBusy ? 'default' : 'pointer' }}>
                        {t('admin.eventCheckIn.checkOut')}
                      </button>
                    )}
                  </> : (
                    <button
                      onClick={e => { e.stopPropagation(); checkinMutation.mutate(p) }}
                      disabled={!isPaid || checkinBusy}
                      title={!isPaid ? t('admin.eventCheckIn.onlyAfterPayment') : undefined}
                      style={{
                        ...actionButton,
                        cursor: !isPaid || checkinBusy ? 'default' : 'pointer',
                        background: isPaid ? 'var(--ac-success-bg-strong)' : 'var(--ac-raised)',
                        border: `1px solid ${isPaid ? 'var(--ac-success-strong)' : 'var(--ac-line-soft)'}`,
                        color: isPaid ? 'var(--ac-fg-success-bright)' : 'var(--ac-fg-faint)',
                      }}>
                      {p.checkedOut ? t('admin.eventCheckIn.checkInAgain') : t('admin.eventCheckIn.checkIn')}
                    </button>
                  )}
                  {p.checkedOut && p.checkedOutAt && (
                    <span className="text-[length:0.72rem] text-fg-warning-dim">
                      {t('admin.eventCheckIn.leftAt', { time: formatDateTime(p.checkedOutAt, { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }) })}
                    </span>
                  )}
                </span>
              </div>
            )
          })}

          {filtered.length === 0 && (
            <p className="text-fg-subtle p-6 text-center">{t('admin.eventCheckIn.noneFound')}</p>
          )}
        </div>
      )}
      </>}

      {/* Die Karte öffnet sich aus dem Ticketfenster heraus und muss über ihm liegen (Fenster: z-1000 am <body>) */}
      {mapFor && slug && createPortal(
        <div className="relative z-1100">
          <WayfindingMap slug={slug} registrationId={mapFor.id} name={mapFor.name} onClose={() => setMapFor(null)} />
        </div>,
        document.body,
      )}

      {selected && (
        <CheckInDetailModal
          participant={selected}
          canCheckout={canCheckout}
          canEditTickets={canEditTickets}
          markPaidPending={markPaidMutation.isPending}
          checkinPending={checkinBusy}
          checkoutEnabled={checkoutEnabled}
          onShowMap={config?.checkInMapWeb ? () => setMapFor({ id: selected.id, name: `${selected.firstName} ${selected.lastName}` }) : undefined}
          onMarkPaid={waiveSurcharge => markPaidMutation.mutate({ id: selected.id, waiveSurcharge })}
          onCheckin={() => checkinMutation.mutate(selected)}
          onUndoCheckin={() => undoCheckinMutation.mutate(selected)}
          onCheckout={(depositReturned, depositNote) => checkoutMutation.mutate({ id: selected.id, depositReturned, depositNote })}
          onClose={() => setSelectedId(null)}
        />
      )}

      {showQuickForm && slug && (
        <QuickRegistrationModal
          eventSlug={slug}
          onClose={() => setShowQuickForm(false)}
          onCreated={() => { setShowQuickForm(false); invalidate() }}
        />
      )}
    </div>
  )
}
