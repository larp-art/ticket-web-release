import { useMemo, useState } from 'react'
import { useParams, Link } from 'react-router-dom'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { EventRight, useEventAccess, useGlobalRoles } from '../../hooks/useEventAccess'
import { CheckInDetailModal, depositHeld } from './CheckInDetailModal'
import { QuickRegistrationModal } from './QuickRegistrationModal'
import { DevicesPanel, ConflictsPanel, OperationLogPanel, useOpenConflictCount } from './CheckInManagement'
import { useIsMobile } from '../../hooks/useIsMobile'
import { formatDateTime } from '../../utils/format'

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
}

const CAN_CHECKOUT_ROLES = ['Admin', 'Registrar']
// Einchecken und Auschecken in der Liste gleich groß
const rowButton = { width: 150, padding: '0.45rem 0.5rem', borderRadius: 6, fontSize: '0.85rem', fontWeight: 700 } as const
const ACTIONABLE_STATUSES = ['Confirmed', 'Paid', 'PartialPayment']

export default function EventCheckInAdminPage() {
  const { t } = useTranslation()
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
    enabled: !!slug && isCheckInOnly,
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
    onError: (err: any) => {
      const message = err?.response?.data?.error ?? t('admin.eventCheckIn.actionFailed')
      alert(message)
    },
  })

  const onActionError = (err: any) => alert(err?.response?.data?.error ?? t('admin.eventCheckIn.actionFailed'))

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
    <div style={{ padding: isMobile ? '1rem' : '2rem', maxWidth: 1100, margin: '0 auto', width: '100%' }}>
      <Link to="/admin/checkin" style={{ color: 'var(--acf-888888,#888888)', fontSize: '0.85rem', textDecoration: 'none' }}>← {t('admin.eventCheckIn.backToCheckIn')}</Link>
      <div style={{ display: 'flex', alignItems: 'center', gap: '1rem', flexWrap: 'wrap', margin: '0.25rem 0 1rem' }}>
        <h1 style={{ fontSize: '1.4rem', fontWeight: 700, margin: 0 }}>{t('admin.eventCheckIn.title')}</h1>
        <button onClick={() => setCheckoutEnabled(v => !v)} aria-pressed={checkoutEnabled}
          style={{
            padding: '0.4rem 0.9rem', borderRadius: 6, fontSize: '0.85rem', fontWeight: 600, cursor: 'pointer',
            background: checkoutEnabled ? 'var(--ac-3a2a10,#3a2a10)' : 'var(--ac-1a1a1a,#1a1a1a)', border: `1px solid ${checkoutEnabled ? 'var(--ac-8a6a2a,#8a6a2a)' : 'var(--ac-444444,#444444)'}`,
            color: checkoutEnabled ? 'var(--acf-f0c870,#f0c870)' : 'var(--acf-aaaaaa,#aaaaaa)',
          }}>
          {checkoutEnabled ? '✓ ' : ''}{t('admin.eventCheckIn.enableCheckout')}
        </button>
      </div>

      {canManageApp && (
        <div style={{ display: 'flex', gap: '0.25rem', borderBottom: '1px solid var(--ac-2a2a2a,#2a2a2a)', marginBottom: '1.25rem', flexWrap: isMobile ? 'nowrap' : 'wrap', overflowX: isMobile ? 'auto' : undefined }}>
          {(['participants', 'conflicts', 'devices', 'log'] as Tab[]).map(k => (
            <button key={k} onClick={() => setTab(k)}
              style={{
                padding: isMobile ? '0.5rem 0.35rem' : '0.5rem 1rem', whiteSpace: 'nowrap', background: 'transparent', border: 0, cursor: 'pointer', fontSize: isMobile ? '0.8rem' : '0.88rem', fontWeight: 600,
                color: tab === k ? 'var(--acf-e8e8e8,#e8e8e8)' : 'var(--acf-888888,#888888)', borderBottom: `2px solid ${tab === k ? 'var(--ac-8b0000,#8b0000)' : 'transparent'}`, marginBottom: -1,
              }}>
              {t(`admin.checkInApp.tabs.${k}`)}
              {k === 'conflicts' && openConflicts > 0 && (
                <span style={{ marginLeft: isMobile ? 4 : 6, background: '#b07800', color: '#fff', borderRadius: 10, padding: '0 0.45rem', fontSize: '0.72rem' }}>{openConflicts}</span>
              )}
            </button>
          ))}
        </div>
      )}

      {tab === 'conflicts' && slug && <ConflictsPanel slug={slug} />}
      {tab === 'devices' && slug && <DevicesPanel slug={slug} />}
      {tab === 'log' && slug && <OperationLogPanel slug={slug} />}

      {tab === 'participants' && <>
      <div style={{ display: 'flex', alignItems: 'center', gap: '1rem', flexWrap: 'wrap', marginBottom: '1.25rem' }}>
        <input
          type="text"
          placeholder={t('admin.eventCheckIn.searchPlaceholder')}
          value={search}
          onChange={e => setSearch(e.target.value)}
          onKeyDown={e => { if (e.key === 'Enter' && filtered.length === 1) setSelectedId(filtered[0].id) }}
          style={{ flex: '1 1 300px', maxWidth: isMobile ? '100%' : 400, padding: '0.5rem 0.75rem', borderRadius: 6, background: 'var(--ac-141414,#141414)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', color: 'var(--acf-e8e8e8,#e8e8e8)', fontSize: '0.9rem' }}
        />
        <label style={{ display: 'flex', alignItems: 'center', gap: '0.4rem', fontSize: '0.82rem', color: 'var(--acf-999999,#999999)', whiteSpace: 'nowrap' }}>
          <input type="checkbox" checked={showAll} onChange={e => setShowAll(e.target.checked)} />
          {t('admin.eventCheckIn.showAll')}
        </label>
        <select value={presence} onChange={e => setPresence(e.target.value as Presence)}
          style={{ padding: '0.4rem 0.5rem', borderRadius: 6, background: 'var(--ac-141414,#141414)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', color: 'var(--acf-e8e8e8,#e8e8e8)', fontSize: '0.82rem' }}>
          {(['all', 'onSite', 'left', 'notYet'] as Presence[]).map(k => <option key={k} value={k}>{t(`admin.eventCheckIn.presence.${k}`)}</option>)}
        </select>
        <span style={{ fontSize: '0.82rem', color: 'var(--acf-999999,#999999)', whiteSpace: 'nowrap' }}>
          {t('admin.eventCheckIn.presenceCounts', { onSite: onSiteCount, left: leftCount })}
        </span>
        {canCreateTickets && (
          <button onClick={() => setShowQuickForm(true)}
            style={{ marginLeft: 'auto', padding: '0.5rem 1rem', borderRadius: 6, fontSize: '0.85rem', fontWeight: 600, cursor: 'pointer', background: 'var(--ac-333333,#333333)', border: '1px solid var(--ac-444444,#444444)', color: 'var(--acf-e8e8e8,#e8e8e8)' }}>
            + {t('admin.eventCheckIn.newRegistration')}
          </button>
        )}
      </div>

      {isLoading && <p style={{ color: 'var(--acf-666666,#666666)' }}>{t('admin.common.loading')}</p>}

      {!isLoading && (
        <div style={{ border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 8, overflow: 'hidden' }}>
          {!isMobile && <div style={{ display: 'grid', gridTemplateColumns: cols, gap: '0.5rem', padding: '0.6rem 1rem', background: 'var(--ac-181818,#181818)', borderBottom: '1px solid var(--ac-2a2a2a,#2a2a2a)', fontSize: '0.78rem', fontWeight: 600, color: 'var(--acf-888888,#888888)', textTransform: 'uppercase' }}>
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
                style={{ display: 'grid', gridTemplateColumns: cols, gap: '0.5rem', padding: isMobile ? '0.65rem 0.75rem' : '0.65rem 1rem', borderBottom: '1px solid var(--ac-1e1e1e,#1e1e1e)', alignItems: 'center', cursor: 'pointer', fontSize: '0.88rem' }}
                onMouseEnter={e => (e.currentTarget.style.background = 'var(--ac-161616,#161616)')}
                onMouseLeave={e => (e.currentTarget.style.background = 'transparent')}>
                <span style={{ color: 'var(--acf-e8e8e8,#e8e8e8)', minWidth: 0, overflowWrap: 'anywhere' }}>
                  {p.ticketNumber != null && <span style={{ color: 'var(--acf-666666,#666666)', marginRight: 6 }}>#{p.ticketNumber}</span>}
                  {p.firstName} {p.lastName}
                  {!ACTIONABLE_STATUSES.includes(p.status) && (
                    <span style={{ marginLeft: 6, fontSize: '0.72rem', color: 'var(--acf-ffaa88,#ffaa88)', border: '1px solid var(--ac-ffaa8844,#ffaa8844)', background: 'var(--ac-ffaa8822,#ffaa8822)', borderRadius: 10, padding: '0.1rem 0.5rem' }}>
                      {t(`public.myBooking.status.${p.status}`, { defaultValue: p.status })}
                    </span>
                  )}
                  {isMobile && (
                    <span style={{ display: 'block', color: 'var(--acf-999999,#999999)', fontSize: '0.78rem', marginTop: 2 }}>
                      {[p.characterName, p.category, p.assignedRoom].filter(Boolean).join(' · ')}
                    </span>
                  )}
                </span>
                {!isMobile && <>
                <span style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}>{p.characterName || '—'}</span>
                <span style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}>{p.category}</span>
                <span style={{ color: 'var(--acf-aaaaaa,#aaaaaa)' }}>{p.assignedRoom || '—'}</span>
                </>}
                <span style={{ display: 'flex', flexDirection: 'column', alignItems: 'flex-start', gap: 2 }}>
                  {onSite ? <>
                    <button
                      onClick={e => { e.stopPropagation(); startCheckout(p) }}
                      disabled={!checkoutEnabled || checkinBusy}
                      title={!checkoutEnabled ? t('admin.eventCheckIn.checkoutLocked') : undefined}
                      style={{
                        ...actionButton,
                        cursor: !checkoutEnabled || checkinBusy ? 'default' : 'pointer',
                        background: checkoutEnabled ? 'var(--ac-3a2a10,#3a2a10)' : 'var(--ac-1a1a1a,#1a1a1a)',
                        border: `1px solid ${checkoutEnabled ? 'var(--ac-8a6a2a,#8a6a2a)' : 'var(--ac-2a2a2a,#2a2a2a)'}`,
                        color: checkoutEnabled ? 'var(--acf-f0c870,#f0c870)' : 'var(--acf-555555,#555555)',
                      }}>
                      {t('admin.eventCheckIn.leave')}
                    </button>
                    {canCheckout && (
                      <button
                        onClick={e => { e.stopPropagation(); undoCheckinMutation.mutate(p) }}
                        disabled={checkinBusy}
                        style={{ padding: '0.1rem 0.4rem', background: 'transparent', border: 0, fontSize: '0.72rem', color: 'var(--acf-888888,#888888)', textDecoration: 'underline', cursor: checkinBusy ? 'default' : 'pointer' }}>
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
                        background: isPaid ? 'var(--ac-1a3a1a,#1a3a1a)' : 'var(--ac-1a1a1a,#1a1a1a)',
                        border: `1px solid ${isPaid ? 'var(--ac-3a7a3a,#3a7a3a)' : 'var(--ac-2a2a2a,#2a2a2a)'}`,
                        color: isPaid ? 'var(--acf-88ff88,#88ff88)' : 'var(--acf-555555,#555555)',
                      }}>
                      {p.checkedOut ? t('admin.eventCheckIn.checkInAgain') : t('admin.eventCheckIn.checkIn')}
                    </button>
                  )}
                  {p.checkedOut && p.checkedOutAt && (
                    <span style={{ fontSize: '0.72rem', color: 'var(--acf-b0a070,#b0a070)' }}>
                      {t('admin.eventCheckIn.leftAt', { time: formatDateTime(p.checkedOutAt, { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }) })}
                    </span>
                  )}
                </span>
              </div>
            )
          })}

          {filtered.length === 0 && (
            <p style={{ color: 'var(--acf-666666,#666666)', padding: '1.5rem', textAlign: 'center' }}>{t('admin.eventCheckIn.noneFound')}</p>
          )}
        </div>
      )}
      </>}

      {selected && (
        <CheckInDetailModal
          participant={selected}
          canCheckout={canCheckout}
          canEditTickets={canEditTickets}
          markPaidPending={markPaidMutation.isPending}
          checkinPending={checkinBusy}
          checkoutEnabled={checkoutEnabled}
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
