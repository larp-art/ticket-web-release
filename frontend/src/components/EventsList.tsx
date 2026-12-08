import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../api/client'
import type { Event } from '../types'
import MaterialIcon from './MaterialIcon'
import { useEmbedPrefix } from '../utils/embed'
import { localize } from '../utils/localize'
import { useContentText } from '../i18n/content'
import { eventDate, eventEnded } from '../utils/eventDate'
import { euro } from '../utils/money'
import { uiLocale } from '../utils/format'

/** Veröffentlichte Veranstaltungen wie in der öffentlichen Liste (ohne geheime, vergangene je nach Konfiguration → Events) */
export function usePublishedEvents() {
  return useQuery({
    queryKey: ['events'],
    queryFn: () => apiClient.get<Event[]>('/events').then(r => r.data),
    staleTime: 60_000,
  })
}

/**
 * Veranstaltungen als Karten (Inhaltsblock "Veranstaltungsliste").
 * Ohne eventIds automatisch alle kommenden und laufenden, auf der Events-Seite dazu die vergangenen eingeklappt.
 * Mit eventIds genau diese, soweit veröffentlicht: erst kommende nach Datum, dann vergangene, neueste zuerst.
 */
export default function EventsList({ eventIds, eventsPage = false }: {
  eventIds?: string[]
  /** Darstellung der Events-Seite: Karten mit Anmelde-Knopf */
  eventsPage?: boolean
}) {
  const { t } = useTranslation()
  const { data: events, isLoading } = usePublishedEvents()

  if (eventIds?.length === 0) return null
  if (isLoading) return <p className="text-muted">{t('public.loading')}</p>

  const shown = (events ?? []).filter(e => !eventIds || eventIds.includes(e.id))
  const upcoming = shown.filter(e => !eventEnded(e))
  const past = shown.filter(e => eventEnded(e)).reverse()
  // Ausgewählte vergangene stehen offen in der Liste, automatische nur eingeklappt auf der Events-Seite
  const openPast = eventIds ? past : []
  const foldedPast = !eventIds && eventsPage ? past : []

  return (
    <>
      {upcoming.length === 0 && openPast.length === 0 && (
        <p className="text-muted">{t('public.eventsList.noEvents')}</p>
      )}

      <div className="grid gap-5">
        {upcoming.map(event => <EventCard key={event.id} event={event} past={false} eventsPage={eventsPage} />)}
        {openPast.map(event => <EventCard key={event.id} event={event} past eventsPage={eventsPage} />)}
      </div>

      {foldedPast.length > 0 && (
        <details className="mt-10" data-past-events>
          <summary className="cursor-pointer text-muted text-[0.95rem] font-semibold select-none">
            {t('public.eventsList.pastEvents', { count: foldedPast.length })}
          </summary>
          <div className="grid gap-5 mt-4">
            {foldedPast.map(event => <EventCard key={event.id} event={event} past eventsPage={eventsPage} />)}
          </div>
        </details>
      )}
    </>
  )
}

function useFormatDateRange() {
  useTranslation() // neu zeichnen, wenn die Sprache wechselt
  return (start: string, end: string, hasTime: boolean) => {
    const s = eventDate(start)
    const e = eventDate(end)
    const opts: Intl.DateTimeFormatOptions = hasTime
      ? { dateStyle: 'medium', timeStyle: 'short' }
      : { dateStyle: 'medium' }
    if (s.toDateString() === e.toDateString()) return s.toLocaleString(uiLocale(), opts)
    return `${s.toLocaleString(uiLocale(), opts)} – ${e.toLocaleString(uiLocale(), opts)}`
  }
}

function EventCard({ event, past, eventsPage }: { event: Event; past: boolean; eventsPage: boolean }) {
  const { t, i18n } = useTranslation()
  const tc = useContentText()
  const formatDateRange = useFormatDateRange()
  const embedPrefix = useEmbedPrefix()
  const title = localize(i18n.language, event.title, event.titleEn)
  const subtitle = localize(i18n.language, event.subtitle, event.subtitleEn)
  const description = localize(i18n.language, event.description, event.descriptionEn)
  const prices = event.participantCategories?.filter(c => c.price != null) ?? []

  return (
    <Link to={`${embedPrefix}/events/${event.slug}`} data-event={event.slug} data-past-event={past || undefined}
      className={`block bg-surface rounded-lg border border-border no-underline overflow-hidden ${
        eventsPage ? 'transition-all duration-150 hover:-translate-y-0.5 hover:shadow-lg' : ''}`}
      style={{ boxShadow: '0 1px 4px rgba(0,0,0,0.06)', opacity: past ? 0.75 : 1 }}>
      <div className="p-6">
        <div className="flex items-start justify-between gap-3 mb-[0.2rem]">
          <h2 className="text-[1.25rem] text-content font-heading min-w-0 break-words">{title}</h2>
          {past && (
            <span data-past-label className="shrink-0 mt-1 px-2 py-[0.1rem] rounded border border-border bg-surface2 text-content text-[0.75rem] font-semibold">
              {t('public.eventsList.past')}
            </span>
          )}
        </div>
        {subtitle && (
          <p className={`text-muted mb-2 ${eventsPage ? 'text-[0.95rem]' : 'text-[1.15rem]'}`}>{subtitle}</p>
        )}
        <p className="text-muted text-[0.85rem] mb-3">
          {formatDateRange(event.startDate, event.endDate, event.hasTime)}
          {event.location && (
            <span> · {eventsPage && <MaterialIcon name="location_on" size="1.1em" className="inline align-[-0.2em]" />}{eventsPage && ' '}{event.location.name}</span>
          )}
        </p>
        {description && (
          <p className="text-content text-sm leading-[1.65] opacity-80">{description}</p>
        )}
        {prices.length > 0 && (
          <div className="mt-3 pt-3 border-t border-border flex gap-6 flex-wrap">
            {prices.map(c => (
              <span key={c.id} className="text-[0.85rem] text-muted">
                {tc(c.name)}: <strong className="text-content font-semibold">{c.price != null && euro(c.price)}</strong>
              </span>
            ))}
          </div>
        )}
      </div>

      {/* Anmelde-Knopf nur bei kommenden Veranstaltungen */}
      {eventsPage && !past && (
        <div className="flex items-center justify-between px-6 py-3 font-semibold"
          style={{ background: 'var(--color-red)', color: '#fff' }}>
          <span className="text-[0.95rem]">{t('public.eventsList.registerCta')}</span>
          <span className="text-lg">→</span>
        </div>
      )}
    </Link>
  )
}
