import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import type { Order, TicketApplication } from '../../types'
import { logout, getAuthState } from '../../store/auth'

export default function MyTicketsPage() {
  const { t, i18n } = useTranslation()
  const auth = getAuthState()

  const { data: orders } = useQuery({
    queryKey: ['my-orders'],
    queryFn: () => apiClient.get<Order[]>('/tickets/mine').then(r => r.data),
  })

  const { data: applications } = useQuery({
    queryKey: ['my-applications'],
    queryFn: () => apiClient.get<TicketApplication[]>('/applications/mine').then(r => r.data),
  })

  const statusLabel: Record<string, string> = t('public.myTickets.status', { returnObjects: true }) as Record<string, string>

  return (
    <div style={{ maxWidth: 900, margin: '0 auto', padding: '2rem' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '2rem' }}>
        <div>
          <Link to="/" style={{ color: '#888', fontSize: '0.9rem' }}>← {t('public.myTickets.backToHome')}</Link>
          <h1 style={{ marginTop: '0.5rem' }}>{t('public.myTickets.title')}</h1>
          <p style={{ color: '#888' }}>{auth.user?.firstName} {auth.user?.lastName}</p>
        </div>
        <button onClick={logout}
          style={{ padding: '0.5rem 1rem', background: '#333', border: 'none', borderRadius: 4, color: '#ccc' }}>
          {t('common.logout')}
        </button>
      </div>

      <section style={{ marginBottom: '3rem' }}>
        <h2 style={{ marginBottom: '1rem' }}>{t('public.myTickets.ordersTitle')}</h2>
        {orders?.length === 0 && <p style={{ color: '#666' }}>{t('public.myTickets.noOrders')}</p>}
        {orders?.map(order => (
          <div key={order.id}
            style={{ background: '#1a1a1a', borderRadius: 8, padding: '1.25rem', marginBottom: '1rem', border: '1px solid #333' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '0.75rem' }}>
              <span style={{ fontFamily: 'monospace', color: '#aaa' }}>#{order.id.slice(0, 8).toUpperCase()}</span>
              <span>{statusLabel[order.status] ?? order.status}</span>
            </div>
            {order.tickets.map(ticket => (
              <div key={ticket.id}
                style={{ padding: '0.5rem 0', borderTop: '1px solid #2a2a2a', fontSize: '0.9rem' }}>
                <strong>{ticket.ticketType?.name}</strong>
                {' – '}{ticket.ticketType?.event?.title}
                {ticket.ticketCode && (
                  <span style={{ color: '#aaa', marginLeft: 8, fontFamily: 'monospace' }}>
                    {ticket.ticketCode}
                  </span>
                )}
              </div>
            ))}
          </div>
        ))}
      </section>

      <section>
        <h2 style={{ marginBottom: '1rem' }}>{t('public.myTickets.applicationsTitle')}</h2>
        {applications?.length === 0 && <p style={{ color: '#666' }}>{t('public.myTickets.noApplications')}</p>}
        {applications?.map(app => (
          <div key={app.id}
            style={{ background: '#1a1a1a', borderRadius: 8, padding: '1.25rem', marginBottom: '1rem', border: '1px solid #333' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '0.5rem' }}>
              <strong>{app.primaryTicketType.name}</strong>
              <span style={{
                color: app.status === 'Approved' ? '#8f8' : app.status === 'Rejected' ? '#f88' : '#fa8'
              }}>
                {statusLabel[app.status] ?? app.status}
              </span>
            </div>
            {app.secondaryTicketType && (
              <p style={{ fontSize: '0.85rem', color: '#888' }}>{t('public.myTickets.secondChoice')}: {app.secondaryTicketType.name}</p>
            )}
            {app.fallbackStandardTicketType && (
              <p style={{ fontSize: '0.85rem', color: '#888' }}>
                {t('public.myTickets.standardFallback')}: {app.fallbackStandardTicketType.name}
              </p>
            )}
            <p style={{ fontSize: '0.8rem', color: '#666', marginTop: '0.5rem' }}>
              {t('public.myTickets.submittedAt')}: {new Date(app.submittedAt).toLocaleDateString(i18n.language)}
            </p>
          </div>
        ))}
      </section>
    </div>
  )
}
