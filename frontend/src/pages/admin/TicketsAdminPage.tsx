import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { TICKET_LIST_RIGHTS, useEventAccess } from '../../hooks/useEventAccess'
import { apiClient } from '../../api/client'
import { eventDate } from '../../utils/eventDate'
import { uiLocale } from '../../utils/format'

const STATUS_COLOR: Record<string, string> = {
  Pending: 'var(--acf-ffaa88,#ffaa88)', Confirmed: 'var(--acf-88aaff,#88aaff)', Waitlisted: 'var(--acf-ffff88,#ffff88)',
  Paid: 'var(--acf-88ff88,#88ff88)', PartialPayment: 'var(--acf-aaffaa,#aaffaa)', Cancelled: 'var(--acf-ff6666,#ff6666)', Transferred: 'var(--acf-aaaaaa,#aaaaaa)',
}

interface EventSummary {
  id: string
  title: string
  slug: string
  startDate: string
  endDate: string
  counts: { status: string; count: number }[]
}

export default function TicketsAdminPage() {
  const { t } = useTranslation()
  const access = useEventAccess()
  const { data: allEvents = [], isLoading } = useQuery({
    queryKey: ['ticket-admin-events'],
    queryFn: () => apiClient.get<EventSummary[]>('/admin/ticket-management/events').then(r => r.data),
  })
  const events = allEvents.filter(ev => access.shows(ev.id, TICKET_LIST_RIGHTS))

  return (
    <div className="p-4 sm:p-8" style={{ maxWidth: 1100, margin: '0 auto', width: '100%' }}>
      <h1 style={{ fontSize: '1.4rem', fontWeight: 700, marginBottom: '0.25rem' }}>{t('admin.tickets.title')}</h1>
      <p style={{ color: 'var(--acf-666666,#666666)', marginBottom: '2rem', fontSize: '0.85rem' }}>{t('admin.tickets.subtitle')}</p>

      {isLoading && <p style={{ color: 'var(--acf-666666,#666666)' }}>{t('admin.common.loading')}</p>}

      {events.map(ev => {
        const total = ev.counts.filter(c => c.status !== 'Cancelled' && c.status !== 'Transferred').reduce((s, c) => s + c.count, 0)
        return (
          <Link key={ev.id} to={`/admin/tickets/${ev.slug}`} style={{ textDecoration: 'none' }}>
            <div className="px-6 py-5 max-md:p-4" style={{
              background: 'var(--ac-141414,#141414)', border: '1px solid var(--ac-2a2a2a,#2a2a2a)', borderRadius: 8,
              marginBottom: '1rem',
              transition: 'border-color 0.15s',
            }}
              onMouseEnter={e => (e.currentTarget.style.borderColor = 'var(--ac-4466ff,#4466ff)')}
              onMouseLeave={e => (e.currentTarget.style.borderColor = 'var(--ac-2a2a2a,#2a2a2a)')}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', gap: '0.75rem' }}>
                <div className="min-w-0 break-words">
                  <h2 style={{ fontSize: '1.05rem', fontWeight: 600, color: 'var(--acf-e8e8e8,#e8e8e8)', marginBottom: '0.2rem' }}>
                    {ev.title}
                  </h2>
                  <p style={{ fontSize: '0.82rem', color: 'var(--acf-666666,#666666)' }}>
                    {eventDate(ev.startDate).toLocaleDateString(uiLocale())}
                    {' – '}
                    {eventDate(ev.endDate).toLocaleDateString(uiLocale())}
                  </p>
                </div>
                <span style={{ fontSize: '1.5rem', fontWeight: 700, color: 'var(--acf-e8e8e8,#e8e8e8)' }}>{total}</span>
              </div>

              {ev.counts.length > 0 && (
                <div style={{ display: 'flex', gap: '0.5rem', flexWrap: 'wrap', marginTop: '0.75rem' }}>
                  {ev.counts.map(c => (
                    <span key={c.status} style={{
                      padding: '0.2rem 0.6rem', borderRadius: 12, fontSize: '0.78rem', fontWeight: 600,
                      background: `color-mix(in srgb, ${STATUS_COLOR[c.status] ?? 'var(--ac-aaaaaa,#aaaaaa)'} 13%, transparent)`,
                      color: STATUS_COLOR[c.status] ?? 'var(--acf-aaaaaa,#aaaaaa)',
                      border: `1px solid color-mix(in srgb, ${STATUS_COLOR[c.status] ?? 'var(--ac-aaaaaa,#aaaaaa)'} 27%, transparent)`,
                    }}>
                      {t(`public.myBooking.status.${c.status}`, { defaultValue: c.status })}: {c.count}
                    </span>
                  ))}
                </div>
              )}
            </div>
          </Link>
        )
      })}

      {!isLoading && events.length === 0 && (
        <p style={{ color: 'var(--acf-666666,#666666)' }}>{t('admin.tickets.noRegistrations')}</p>
      )}
    </div>
  )
}
