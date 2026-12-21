import { useQuery } from '@tanstack/react-query'
import { useParams, Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import type { Event } from '../../types'
import type { SectionConfigItem } from '../../types/event'
import SocialLinksBar from '../../components/SocialLinksBar'
import type { SocialLink } from '../../types/blocks'
import EventPreviewBanner from '../../components/EventPreviewBanner'
import LocationMap from '../../components/LocationMap'
import { useMapSettings } from '../../hooks/useMapSettings'
import { sanitizeHtml } from '../../utils/sanitizeHtml'
import { useEmbedPrefix } from '../../utils/embed'
import { localize } from '../../utils/localize'
import { useDocumentTitle } from '../../hooks/useDocumentTitle'
import { useContentText } from '../../i18n/content'
import { eventDate, eventEnded } from '../../utils/eventDate'
import { heroObjectPosition } from '../../utils/heroImage'
import { contentIdOf, parseSections, withContents } from '../../utils/eventSections'
import { euro } from '../../utils/money'
import { uiLocale } from '../../utils/format'

const DEFAULT_PAGE_SECTIONS: SectionConfigItem[] = [
  { key: 'description', label: 'Beschreibung', visible: true, sortOrder: 0 },
  { key: 'map', label: 'Karte', visible: true, sortOrder: 1 },
  { key: 'dimensions', label: 'Dimensionen', visible: true, sortOrder: 2 },
  { key: 'accommodation', label: 'Unterkunft', visible: true, sortOrder: 3 },
  { key: 'prices', label: 'Preise', visible: true, sortOrder: 4 },
  { key: 'catering', label: 'Verpflegung', visible: true, sortOrder: 5 },
  { key: 'social', label: 'Folgt uns', visible: true, sortOrder: 6 },
  { key: 'note', label: 'Hinweis', visible: true, sortOrder: 7 },
  { key: 'registrationInfo', label: 'Anmeldeprozedere', visible: true, sortOrder: 8 },
]

// Tabellen der Seite (Ticketarten, Zusatzbuchungen). Am Handy schmalere Ränder; Zahlen und Preise brechen nie um, lange Namen
// dürfen umbrechen (notfalls im Wort), damit die Tabelle nie breiter wird als der Bildschirm.
const CELL = 'px-3 py-2 border-b border-border max-md:px-2 first:pl-0 last:pr-0'
const TH_NAME = `${CELL} text-left text-muted text-[0.85rem]`
const TH_NUM = `${CELL} text-right text-muted text-[0.85rem] whitespace-nowrap`
const TD_NAME = `${CELL} text-content hyphens-auto [overflow-wrap:anywhere]`
const TD_NUM = `${CELL} text-right whitespace-nowrap`

function useFormatEventDate() {
  useTranslation() // neu zeichnen, wenn die Sprache wechselt
  const formatEventDate = (dateStr: string, hasTime: boolean) => {
    const d = eventDate(dateStr)
    if (hasTime) return d.toLocaleString(uiLocale(), { dateStyle: 'medium', timeStyle: 'short' })
    return d.toLocaleDateString(uiLocale())
  }
  const formatDateRange = (start: string, end: string, hasTime: boolean) => {
    const s = eventDate(start)
    const e = eventDate(end)
    const sameDay = s.toDateString() === e.toDateString()
    if (sameDay && !hasTime) return formatEventDate(start, false)
    if (sameDay && hasTime)
      return `${s.toLocaleDateString(uiLocale(), { dateStyle: 'medium' })}, ${s.toLocaleTimeString(uiLocale(), { timeStyle: 'short' })} – ${e.toLocaleTimeString(uiLocale(), { timeStyle: 'short' })}`
    return `${formatEventDate(start, hasTime)} – ${formatEventDate(end, hasTime)}`
  }
  return formatDateRange
}

export default function EventPage() {
  const { t, i18n } = useTranslation()
  const tc = useContentText()   // selbst gepflegte Inhalte ohne eigenes Sprachfeld; zeichnet neu, sobald Übersetzungen eintreffen
  const formatDateRange = useFormatEventDate()
  const embedPrefix = useEmbedPrefix()
  const maps = useMapSettings()   // welche Kartendienste die Instanz benutzt (Einstellungen → Location)
  const { slug } = useParams<{ slug: string }>()
  const { data: event, isLoading } = useQuery({
    queryKey: ['event', slug],
    queryFn: () => apiClient.get<Event>(`/events/${slug}`).then(r => r.data),
  })
  useDocumentTitle(event ? localize(i18n.language, event.title, event.titleEn) : null)

  if (isLoading) return <div className="p-8 text-muted">{t('public.loading')}</div>
  if (!event) return <div className="p-8 text-muted">{t('public.event.notFound')}</div>

  const L = (de?: string | null, en?: string | null) => localize(i18n.language, de, en)
  const title = L(event.title, event.titleEn)
  const subtitle = L(event.subtitle, event.subtitleEn)
  const description = L(event.description, event.descriptionEn)
  const locationNotes = L(event.locationNotes, event.locationNotesEn)
  const targetAudience = L(event.targetAudience, event.targetAudienceEn)
  const accommodation = L(event.accommodation, event.accommodationEn)
  const catering = L(event.catering, event.cateringEn)
  const tavern = L(event.tavern, event.tavernEn)
  const note = L(event.note, event.noteEn)
  const registrationInfo = L(event.registrationInfo, event.registrationInfoEn)

  // Feste Abschnitte und Inhaltsbereiche in der Reihenfolge aus dem Editor; Inhaltsbereiche kommen nur veröffentlicht an
  const sorted = withContents(parseSections(event.pageSectionsJson, DEFAULT_PAGE_SECTIONS), event.contents ?? [])

  const hasCategories = (event.participantCategories?.length ?? 0) > 0
  const hasBookings = (event.additionalBookings?.length ?? 0) > 0

  const renderSection = (key: string) => {
    switch (key) {
      case 'description':
        return description ? (
          <p key="description" className="text-content mb-8 leading-[1.75] opacity-85">{description}</p>
        ) : null

      case 'map':
        return event.location ? <LocationMap key="map" location={event.location} /> : null

      case 'dimensions':
        return hasCategories ? (
          <InfoBlock key="dimensions" title={t('public.event.dimensions')}>
            {event.isApplicationEvent && (
              <p className="mb-3 text-content" data-testid="application-event-notice">{t('public.registration.applicationEventNotice')}</p>
            )}
            {event.totalCapacity != null && !event.hideCapacity && (
              <p className="mb-3 text-content">{t('public.event.totalCapacity')}: <strong>{event.totalCapacity}</strong></p>
            )}
            <div className="overflow-x-auto"><table className="w-full border-collapse max-md:text-[0.92rem]">
              <thead><tr>
                <th className={TH_NAME}>{t('public.event.category')}</th>
                {!event.hideCapacity && (
                  <th className={TH_NUM}>{t('public.event.slots')}</th>
                )}
                {event.showFreeSlots && (
                  <th className={TH_NUM}>{t('public.event.free')}</th>
                )}
                <th className={TH_NUM}>{t('public.event.price')}</th>
              </tr></thead>
              <tbody>
                {event.participantCategories?.map(c => {
                  // Bewerbungsveranstaltung: Bewerben geht weiter, auch wenn schon alle Plätze vergeben sind
                  const isFull = !event.isApplicationEvent && event.showFreeSlots && c.freeSlots != null && c.freeSlots <= 0
                  return (
                    <tr key={c.id}>
                      <td className={TD_NAME}>{tc(c.name)}</td>
                      {!event.hideCapacity && (
                        <td className={`${TD_NUM} text-content`}>{c.count ?? '—'}</td>
                      )}
                      {event.showFreeSlots && (
                        <td className={`${TD_NUM} font-semibold`}>
                          {c.count == null
                            ? '—'
                            : isFull
                              ? event.waitlistWhenFull
                                ? <span className="text-[#ffaa44]">{t('public.event.waitlist')}</span>
                                : <span className="text-[#c05050]">{t('public.event.soldOut')}</span>
                              : <span className="text-[#66cc66]">{c.freeSlots}</span>}
                        </td>
                      )}
                      <td className={`${TD_NUM} text-content`}>
                        {c.price != null ? euro(c.price) : '—'}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table></div>
            {event.minAge != null && event.minAge > 0 && (
              <p className="mt-3 text-muted text-sm">{t('public.event.minAge')}: {event.minAge}+</p>
            )}
            {targetAudience && (
              <p className="text-muted text-sm">{t('public.event.targetAudience')}: {targetAudience}</p>
            )}
          </InfoBlock>
        ) : null

      case 'accommodation':
        return accommodation ? (
          <InfoBlock key="accommodation" title={t('public.event.accommodation')}>
            <p className="text-content whitespace-pre-wrap">{accommodation}</p>
          </InfoBlock>
        ) : null

      case 'prices':
        return hasBookings ? (
          <InfoBlock key="prices" title={t('public.event.pricesHeading')}>
            <div className="overflow-x-auto"><table className="w-full border-collapse max-md:text-[0.92rem]">
              <thead><tr>
                <th className={TH_NAME}>{t('public.event.additionalBooking')}</th>
                <th className={TH_NUM}>{t('public.event.price')}</th>
              </tr></thead>
              <tbody>
                {event.additionalBookings?.map(b => (
                  <tr key={b.id}>
                    <td className={TD_NAME}>
                      {tc(b.name)}
                      {b.description && <span className="text-muted text-[0.85rem] block">{tc(b.description)}</span>}
                    </td>
                    <td className={`${TD_NUM} text-content`}>
                      {b.price != null ? euro(b.price) : '—'}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table></div>
          </InfoBlock>
        ) : null

      case 'catering':
        return (catering || tavern) ? (
          <InfoBlock key="catering" title={t('public.event.catering')}>
            {catering && (
              <>
                <p className="font-semibold text-content mb-1">{t('public.event.catering')}</p>
                <p className="text-muted whitespace-pre-wrap mb-4">{catering}</p>
              </>
            )}
            {tavern && (
              <>
                <p className="font-semibold text-content mb-1">{t('public.event.tavern')}</p>
                <p className="text-muted whitespace-pre-wrap">{tavern}</p>
              </>
            )}
          </InfoBlock>
        ) : null

      case 'social':
        return <SocialSection key="social" />

      case 'note':
        return note ? (
          <InfoBlock key="note" title={t('public.event.note')}>
            <p className="text-content whitespace-pre-wrap">{note}</p>
          </InfoBlock>
        ) : null

      case 'registrationInfo':
        return registrationInfo ? (
          <InfoBlock key="registrationInfo" title={t('public.event.registrationInfo')}>
            <p className="text-content whitespace-pre-wrap">{registrationInfo}</p>
          </InfoBlock>
        ) : null

      default:
        return null
    }
  }

  // Mit Titelbild: Bühne über die ganze Breite, Titel und Untertitel auf dem Bild (wie CMS-Seiten im Bühnen-Layout)
  const heroImage = event.heroImageUrl
  const heroShadow = '0 2px 16px rgba(0,0,0,0.7)'

  return (
    <div className="bg-bg min-h-[80vh]">
      {heroImage && (
        <div className="relative w-full overflow-hidden bg-nav-bg h-[clamp(240px,38vw,440px)]" data-event-hero>
          <img src={heroImage} alt="" className="w-full h-full object-cover block"
            style={{ objectPosition: heroObjectPosition(event.heroImageOffsetY) }} />
          <div className="absolute inset-0 flex items-end [background:linear-gradient(to_bottom,rgba(13,13,13,0.1)_0%,rgba(13,13,13,0.25)_45%,rgba(13,13,13,0.85)_100%)]">
            <div className="w-full max-w-[900px] mx-auto px-8 pb-8 max-md:px-4 max-md:pb-5">
              <h1 className="font-heading text-white tracking-[0.03em] m-0 break-words text-[length:min(7.8vw,max(1.9rem,5vw),3.2rem)]! leading-[1.1]!"
                style={{ textShadow: heroShadow }}>
                {title}
              </h1>
              {subtitle && (
                <p className="text-white/90 mt-2 mb-0 text-[length:min(4.6vw,clamp(1.05rem,2.2vw,1.35rem))]" style={{ textShadow: heroShadow }}>
                  {subtitle}
                </p>
              )}
            </div>
          </div>
        </div>
      )}
      <div className="max-w-[900px] mx-auto px-8 py-10 max-md:px-4">
        {!event.isPublished && <EventPreviewBanner />}
        <Link to={`${embedPrefix}/events`} className="text-muted text-sm">← {t('public.event.backToEvents')}</Link>

        {heroImage ? <div className="mt-4" /> : (
          <>
            <h1 className="font-heading text-[length:min(7.8vw,2.2rem)]! mt-4 mb-1 text-content break-words">
              {title}
            </h1>
            {subtitle && <p className="text-[length:min(4.6vw,1.35rem)] text-muted mb-2">{subtitle}</p>}
          </>
        )}

        <p className="text-muted mb-2">
          {formatDateRange(event.startDate, event.endDate, event.hasTime)}
        </p>

        {event.location && (
          <p className={`text-muted ${locationNotes ? 'mb-1' : 'mb-8'}`}>
            {event.location.name}
            {event.location.address && ` · ${event.location.address}`}
            {maps.what3Words && event.location.what3Words && (
              <> · <a href={`https://what3words.com/${event.location.what3Words}`} target="_blank" rel="noopener noreferrer"
                title={t('public.event.what3wordsTitle')} className="text-red no-underline hover:underline">///{event.location.what3Words}</a></>
            )}
          </p>
        )}
        {locationNotes && (
          <p className="text-muted text-sm mb-8 whitespace-pre-wrap">{locationNotes}</p>
        )}

        {sorted.map(s => {
          const contentId = contentIdOf(s.key)
          if (contentId === null) return s.visible ? renderSection(s.key) : null
          const content = event.contents?.find(c => c.id === contentId)
          return content && (
            <section key={content.id} className="mb-8">
              <h2 className="font-heading mb-3 text-[1.3rem]">{L(content.title, content.titleEn)}</h2>
              <div className="page-content text-content" dangerouslySetInnerHTML={{ __html: sanitizeHtml(L(content.body, content.bodyEn) ?? '') }} />
            </section>
          )
        })}

        {eventEnded(event) && (
          <p className="mt-12 text-center text-muted" data-event-ended>{t('public.event.ended')}</p>
        )}
        {hasCategories && !eventEnded(event) && (
          <div className="mt-12 text-center">
            <Link to={`${embedPrefix}/events/${event.slug}/register`}
              className="inline-block px-12 py-4 bg-red text-white rounded no-underline text-[1.1rem] font-bold font-heading tracking-[0.03em]">
              {t('public.event.registerCta')} →
            </Link>
          </div>
        )}
      </div>
    </div>
  )
}

function InfoBlock({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section className="bg-surface rounded-lg p-6 mb-5 border border-border max-md:p-4">
      <h2 className="font-heading text-xs font-bold text-muted uppercase tracking-[0.1em] mb-4">
        {title}
      </h2>
      {children}
    </section>
  )
}

function SocialSection() {
  const { t } = useTranslation()
  const { data: links } = useQuery({
    queryKey: ['social-links'],
    queryFn: () => apiClient.get<SocialLink[]>('/settings/social').then(r => r.data),
    staleTime: 300_000,
  })
  if (!links?.length) return null
  return (
    <InfoBlock title={t('public.event.followUs')}>
      <SocialLinksBar links={links} />
    </InfoBlock>
  )
}
