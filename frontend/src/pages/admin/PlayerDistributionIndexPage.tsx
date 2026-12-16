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
    <div className="p-4 sm:p-8 max-w-[1100px] my-0 mx-auto w-full box-border">
      <h1 className="text-[length:1.4rem]! font-bold mb-[0.2rem]">{t('admin.playerDistributionIndex.title')}</h1>
      <p className="text-fg-subtle text-[length:0.85rem] mb-10">
        {t('admin.playerDistributionIndex.subtitle')}
      </p>

      {isLoading && <p className="text-fg-subtle">{t('admin.common.loading')}</p>}
      {!isLoading && events.length === 0 && (
        <p className="text-fg-faint text-[length:0.9rem]">{t('admin.common.noRegisteredEvents')}</p>
      )}

      <div className="flex flex-col gap-[12px]">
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
