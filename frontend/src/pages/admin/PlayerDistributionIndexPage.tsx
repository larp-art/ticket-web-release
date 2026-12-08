import { useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { EventRight, useEventAccess } from '../../hooks/useEventAccess'
import { useTicketManagementEvents } from '../../hooks/useTicketManagementEvents'
import AdminEventCard from '../../components/admin/AdminEventCard'

export default function PlayerDistributionIndexPage() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const access = useEventAccess()
  const { data: allEvents = [], isLoading } = useTicketManagementEvents()
  const events = allEvents.filter(ev => access.shows(ev.id, EventRight.Distribution))

  return (
    <div className="p-4 sm:p-8" style={{ maxWidth: 1100, margin: '0 auto', width: '100%', boxSizing: 'border-box' }}>
      <h1 style={{ fontSize: '1.4rem', fontWeight: 700, marginBottom: '0.2rem' }}>{t('admin.playerDistributionIndex.title')}</h1>
      <p style={{ color: 'var(--acf-666666,#666666)', fontSize: '0.85rem', marginBottom: '2.5rem' }}>
        {t('admin.playerDistributionIndex.subtitle')}
      </p>

      {isLoading && <p style={{ color: 'var(--acf-666666,#666666)' }}>{t('admin.common.loading')}</p>}
      {!isLoading && events.length === 0 && (
        <p style={{ color: 'var(--acf-555555,#555555)', fontSize: '0.9rem' }}>{t('admin.common.noRegisteredEvents')}</p>
      )}

      <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
        {events.map(ev => (
          <AdminEventCard
            key={ev.id}
            event={ev}
            onClick={() => navigate(`/admin/distribution/${ev.slug}`)}
          />
        ))}
      </div>
    </div>
  )
}
