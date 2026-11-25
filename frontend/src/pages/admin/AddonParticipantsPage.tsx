import { useMemo } from 'react'
import { useParams, Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'

interface SelfServiceAddon {
  additionalBookingId: string
  status: string
}

interface Registration {
  id: string
  firstName: string
  lastName: string
  email: string
  status: string
  importantInfo?: string
  additionalBookingIdsJson?: string
  participantCategoryId: string
  isDeleted: boolean
  selfServiceAddons?: SelfServiceAddon[]
}

interface EventData {
  title: string
  slug: string
  additionalBookings: Record<string, string>
  categories: Record<string, string>
  registrations: Registration[]
}

const EXCLUDED = new Set(['Cancelled', 'Transferred'])

export default function AddonParticipantsPage() {
  const { t } = useTranslation()
  const { slug } = useParams<{ slug: string }>()

  const { data, isLoading } = useQuery<EventData>({
    queryKey: ['registrations', slug],
    queryFn: () => apiClient.get<EventData>(`/events/${slug}/registrations`).then(r => r.data),
    enabled: !!slug,
  })

  const addonGroups = useMemo(() => {
    if (!data) return []

    const active = data.registrations.filter(r => !r.isDeleted && !EXCLUDED.has(r.status))

    return Object.entries(data.additionalBookings).map(([addonId, addonName]) => {
      const participants = active.filter(r => {
        const adminBooked = (() => {
          try { return (JSON.parse(r.additionalBookingIdsJson ?? '[]') as string[]).includes(addonId) }
          catch { return false }
        })()
        const selfBooked = r.selfServiceAddons?.some(a => a.additionalBookingId === addonId && a.status === 'Booked') ?? false
        return adminBooked || selfBooked
      })

      return { addonId, addonName, participants }
    })
  }, [data])

  if (isLoading) return <div className="p-8 text-muted">{t('admin.common.loading')}</div>
  if (!data) return <div className="p-8 text-muted">{t('admin.addonParticipants.notFound')}</div>

  return (
    <div className="p-4 sm:p-8 w-full max-w-[900px] mx-auto">
      <div className="flex items-center gap-3 mb-6">
        <Link to={`/admin/tickets/${slug}`} className="text-[color:var(--acf-888888,#888888)] text-sm">← {t('admin.addonParticipants.backToTickets')}</Link>
      </div>
      <h1 className="text-[1.4rem] font-semibold mb-1">{data.title}</h1>
      <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)] mb-8">{t('admin.addonParticipants.subtitle')}</p>

      {addonGroups.length === 0 && (
        <p className="text-muted text-sm">{t('admin.addonParticipants.empty')}</p>
      )}

      {addonGroups.map(({ addonId, addonName, participants }) => (
        <div key={addonId} className="mb-8 border border-border rounded-lg overflow-hidden">
          <div className="px-5 py-3 max-md:px-4 bg-[color:var(--ac-1a1a1a,#1a1a1a)] border-b border-border flex items-center justify-between gap-3">
            <span className="font-semibold min-w-0 break-words">{addonName}</span>
            <span className="text-[0.8rem] text-muted shrink-0">{t('admin.addonParticipants.participantCount', { count: participants.length })}</span>
          </div>

          {participants.length === 0 ? (
            <p className="px-5 py-4 text-muted text-sm">{t('admin.addonParticipants.noneBooked')}</p>
          ) : (
            <table className="w-full text-sm border-collapse max-md:block">
              <thead className="max-md:hidden">
                <tr className="border-b border-border text-muted text-[0.78rem]">
                  <th className="px-4 py-2 text-left font-medium">{t('admin.addonParticipants.name')}</th>
                  <th className="px-4 py-2 text-left font-medium">{t('admin.addonParticipants.status')}</th>
                  <th className="px-4 py-2 text-left font-medium">{t('admin.addonParticipants.category')}</th>
                  <th className="px-4 py-2 text-left font-medium">{t('admin.addonParticipants.importantInfo')}</th>
                </tr>
              </thead>
              <tbody className="max-md:block">
                {participants.map((r, i) => (
                  <tr key={r.id} className={`${i % 2 === 0 ? '' : 'bg-[color:var(--ac-0f0f0f,#0f0f0f)]'} max-md:grid max-md:grid-cols-[minmax(0,1fr)_auto] max-md:gap-x-3 max-md:gap-y-0.5 max-md:px-4 max-md:py-2.5 [&>td]:max-md:p-0`}>
                    <td className="px-4 py-2 font-medium whitespace-nowrap max-md:whitespace-normal max-md:break-words">
                      <Link to={`/admin/tickets/${slug}`} className="hover:underline">
                        {r.firstName} {r.lastName}
                      </Link>
                    </td>
                    <td className="px-4 py-2 text-muted whitespace-nowrap max-md:text-right max-md:text-[0.8rem]">{t(`public.myBooking.status.${r.status}`, { defaultValue: r.status })}</td>
                    <td className="px-4 py-2 text-muted whitespace-nowrap max-md:col-span-full max-md:text-[0.8rem]">
                      {data.categories[r.participantCategoryId] ?? '—'}
                    </td>
                    <td className={`px-4 py-2 text-[0.85rem] max-md:col-span-full ${r.importantInfo ? '' : 'max-md:hidden'}`}>
                      {r.importantInfo
                        ? <span className="text-[color:var(--acf-ffcc66,#ffcc66)]">{r.importantInfo}</span>
                        : <span className="text-[color:var(--acf-444444,#444444)]">—</span>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      ))}
    </div>
  )
}
