import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import type { Event } from '../../types'
import BlockRenderer from '../../components/BlockRenderer'
import CalendarSubscribe from '../../components/CalendarSubscribe'
import { useEmbedPrefix } from '../../utils/embed'
import { localize } from '../../utils/localize'
import { eventDate, eventEnded } from '../../utils/eventDate'

function useFormatDateRange() {
  const { i18n } = useTranslation()
  return (start: string, end: string, hasTime: boolean) => {
    const s = eventDate(start)
    const e = eventDate(end)
    const opts: Intl.DateTimeFormatOptions = hasTime
      ? { dateStyle: 'medium', timeStyle: 'short' }
      : { dateStyle: 'medium' }
    if (s.toDateString() === e.toDateString()) return s.toLocaleString(i18n.language, opts)
    return `${s.toLocaleString(i18n.language, opts)} – ${e.toLocaleString(i18n.language, opts)}`
  }
}

interface CmsPage {
  title: string
  titleEn?: string | null
  layout: 0 | 1 | 2
  heroImageUrl?: string
  content?: string
  contentEn?: string | null
}

export default function EventsListPage() {
  const { t, i18n } = useTranslation()
  const formatDateRange = useFormatDateRange()
  const embedPrefix = useEmbedPrefix()
  const { data: events, isLoading } = useQuery({
    queryKey: ['events'],
    queryFn: () => apiClient.get<Event[]>('/events').then(r => r.data),
  })

  const { data: page } = useQuery<CmsPage | null>({
    queryKey: ['page', 'events'],
    queryFn: async () => {
      try {
        return await apiClient.get<CmsPage>('/pages/events').then(r => r.data)
      } catch {
        return null
      }
    },
    retry: false,
  })

  if (isLoading) return <div className="p-8 text-muted">{t('public.loading')}</div>

  // Kommende und laufende oben (wie RSS/Kalender), vergangene darunter eingeklappt, neueste zuerst
  const upcoming = (events ?? []).filter(e => !eventEnded(e))
  const past = (events ?? []).filter(e => eventEnded(e)).reverse()

  const renderCard = (event: Event, past: boolean) => {
            const eventTitle = localize(i18n.language, event.title, event.titleEn)
            const eventSubtitle = localize(i18n.language, event.subtitle, event.subtitleEn)
            const eventDescription = localize(i18n.language, event.description, event.descriptionEn)
            return (
            <Link key={event.id} to={`${embedPrefix}/events/${event.slug}`}
              className="block bg-surface rounded-lg border border-border no-underline overflow-hidden transition-all duration-150 hover:-translate-y-0.5 hover:shadow-lg"
              style={{ boxShadow: '0 1px 4px rgba(0,0,0,0.06)', opacity: past ? 0.75 : 1 }} data-past-event={past || undefined}>

              {/* Card content */}
              <div className="p-6">
                <h2 className="text-[1.25rem] mb-[0.2rem] text-content font-heading">
                  {eventTitle}
                </h2>
                {eventSubtitle && (
                  <p className="text-muted text-[0.95rem] mb-2">{eventSubtitle}</p>
                )}
                <p className="text-muted text-[0.85rem] mb-3">
                  {formatDateRange(event.startDate, event.endDate, event.hasTime)}
                  {event.location && <span> · 📍 {event.location.name}</span>}
                </p>
                {eventDescription && (
                  <p className="text-content text-sm leading-[1.65] opacity-80">{eventDescription}</p>
                )}

                {event.participantCategories?.some(c => c.price != null) && (
                  <div className="mt-3 pt-3 border-t border-border flex gap-6 flex-wrap">
                    {event.participantCategories?.filter(c => c.price != null).map(c => (
                      <span key={c.id} className="text-[0.85rem] text-muted">
                        {c.name}: <strong className="text-content font-semibold">{c.price?.toFixed(2)} €</strong>
                      </span>
                    ))}
                  </div>
                )}
              </div>

              {/* CTA: Anmeldung nur bei kommenden Veranstaltungen */}
              {!past && (
                <div className="flex items-center justify-between px-6 py-3 font-semibold"
                  style={{ background: 'var(--color-red)', color: '#fff' }}>
                  <span className="text-[0.95rem]">{t('public.eventsList.registerCta')}</span>
                  <span className="text-lg">→</span>
                </div>
              )}
            </Link>
            )
  }

  const hasStage = page?.layout === 0
  const pageTitle = page ? localize(i18n.language, page.title, page.titleEn) : undefined
  const pageContent = page ? localize(i18n.language, page.content, page.contentEn) : undefined

  return (
    <div className="bg-bg min-h-[80vh]">
      {hasStage && (
        <div className="relative w-full h-[360px] overflow-hidden bg-nav-bg">
          {page!.heroImageUrl && (
            <img src={page!.heroImageUrl} alt="" className="w-full h-full object-cover block" />
          )}
          <div className="absolute inset-0 flex items-end px-12 py-10"
            style={{ background: 'linear-gradient(to bottom, rgba(13,13,13,0.15) 0%, rgba(13,13,13,0.82) 100%)' }}>
            <h1 className="font-heading text-white tracking-[0.03em]"
              style={{ fontSize: 'clamp(2rem, 5vw, 3.5rem)', textShadow: '0 2px 16px rgba(0,0,0,0.7)' }}>
              {pageTitle}
            </h1>
          </div>
        </div>
      )}

      <div className="max-w-[900px] mx-auto px-8 py-12">
        {page?.layout === 1 && (
          <h1 className="font-heading text-[2rem] pb-3 border-b-2 border-red mb-8 text-content">
            {pageTitle}
          </h1>
        )}

        {!page && (
          <>
            <h1 className="font-heading text-[2rem] mb-[0.4rem] text-content">{t('public.eventsList.title')}</h1>
            <p className="text-muted mb-10 text-[0.95rem]">{t('public.eventsList.subtitle')}</p>
          </>
        )}

        {pageContent && (
          <div className="mb-10">
            <BlockRenderer content={pageContent} />
          </div>
        )}

        {/* Kalender-Abo nicht im eingebetteten Modus (iframe auf fremder Seite) */}
        {!embedPrefix && <CalendarSubscribe />}

        {upcoming.length === 0 && (
          <p className="text-muted">{t('public.eventsList.noEvents')}</p>
        )}

        <div className="grid gap-5">
          {upcoming.map(event => renderCard(event, false))}
        </div>

        {/* Vergangene Veranstaltungen: eingeklappt, neueste zuerst, ohne Anmeldung */}
        {past.length > 0 && (
          <details className="mt-10" data-past-events>
            <summary className="cursor-pointer text-muted text-[0.95rem] font-semibold select-none">
              {t('public.eventsList.pastEvents', { count: past.length })}
            </summary>
            <div className="grid gap-5 mt-4">
              {past.map(event => renderCard(event, true))}
            </div>
          </details>
        )}
      </div>
    </div>
  )
}
