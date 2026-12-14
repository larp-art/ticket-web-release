import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { TICKET_LIST_RIGHTS, useEventAccess } from '../../hooks/useEventAccess'
import { apiClient } from '../../api/client'
import { eventDate } from '../../utils/eventDate'
import { uiLocale } from '../../utils/format'

const STATUS_COLOR: Record<string, string> = {
  Pending: 'var(--ac-fg-attention)', Confirmed: 'var(--ac-fg-info)', Waitlisted: 'var(--ac-fg-highlight)',
  Paid: 'var(--ac-fg-success-bright)', PartialPayment: 'var(--ac-fg-success-bright)', Cancelled: 'var(--ac-fg-danger-strong)', Transferred: 'var(--ac-fg-soft)',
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
    <div className="p-4 sm:p-8 max-w-[1100px] my-0 mx-auto w-full">
      <h1 className="text-[length:1.4rem]! font-bold mb-1">{t('admin.tickets.title')}</h1>
      <p className="text-fg-subtle mb-8 text-[length:0.85rem]">{t('admin.tickets.subtitle')}</p>

      {isLoading && <p className="text-fg-subtle">{t('admin.common.loading')}</p>}

      {events.map(ev => {
        const total = ev.counts.filter(c => c.status !== 'Cancelled' && c.status !== 'Transferred').reduce((s, c) => s + c.count, 0)
        return (
          <Link key={ev.id} to={`/admin/tickets/${ev.slug}`} className="no-underline">
            <div className="px-6 py-5 max-md:p-4 bg-ac-surface border border-ac-line-soft rounded-[8px] mb-4 [transition:border-color_0.15s] hover:border-ac-accent">
              <div className="flex justify-between items-start gap-3">
                <div className="min-w-0 break-words">
                  <h2 className="text-[length:1.05rem] font-semibold text-fg-strong mb-[0.2rem]">
                    {ev.title}
                  </h2>
                  <p className="text-[length:0.82rem] text-fg-subtle">
                    {eventDate(ev.startDate).toLocaleDateString(uiLocale())}
                    {' – '}
                    {eventDate(ev.endDate).toLocaleDateString(uiLocale())}
                  </p>
                </div>
                <span className="text-[length:1.5rem] font-bold text-fg-strong">{total}</span>
              </div>

              {ev.counts.length > 0 && (
                <div className="flex gap-2 flex-wrap mt-3">
                  {ev.counts.map(c => (
                    <span key={c.status} className="py-[0.2rem] px-[0.6rem] rounded-[12px] text-[length:0.78rem] font-semibold" style={{ background: `color-mix(in srgb, ${STATUS_COLOR[c.status] ?? 'var(--ac-fill-light)'} 13%, transparent)`, color: STATUS_COLOR[c.status] ?? 'var(--ac-fg-soft)', border: `1px solid color-mix(in srgb, ${STATUS_COLOR[c.status] ?? 'var(--ac-fill-light)'} 27%, transparent)` }}>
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
        <p className="text-fg-subtle">{t('admin.tickets.noRegistrations')}</p>
      )}
    </div>
  )
}
