import { useState } from 'react'
import { useTranslation } from 'react-i18next'

// Kalender-Abo für die öffentliche Veranstaltungsliste (Feed: GET /api/events/calendar.ics).
// "Abonnieren" öffnet per webcal:// die Kalender-App des Geräts (Apple, Outlook, Thunderbird);
// für Google Kalender o.ä. Web-Kalender den https-Link kopieren und dort "Per URL" hinzufügen.
// Daneben der RSS-Feed der kommenden Veranstaltungen (GET /api/events/feed.rss) für Feedreader und LARP-Kalender.
export default function CalendarSubscribe() {
  const { t } = useTranslation()
  const [copied, setCopied] = useState(false)
  const httpsUrl = `${window.location.origin}/api/events/calendar.ics`
  const webcalUrl = httpsUrl.replace(/^https?:/, 'webcal:')

  function copy() {
    navigator.clipboard.writeText(httpsUrl).then(() => {
      setCopied(true)
      setTimeout(() => setCopied(false), 2500)
    }).catch(() => {})
  }

  return (
    <div className="flex flex-wrap items-center gap-x-3 gap-y-1 mb-6 text-[0.85rem] text-muted">
      <span aria-hidden="true">📅</span>
      <a href={webcalUrl} className="text-content underline">{t('public.eventsList.calendarSubscribe')}</a>
      <span aria-hidden="true">·</span>
      <button type="button" onClick={copy}
        className="bg-transparent border-0 p-0 cursor-pointer text-muted underline text-[0.85rem]"
        title={t('public.eventsList.calendarCopyHint')}>
        {copied ? `✓ ${t('public.eventsList.calendarCopied')}` : t('public.eventsList.calendarCopy')}
      </button>
      <span aria-hidden="true">·</span>
      <a href="/api/events/feed.rss" type="application/rss+xml" className="text-muted underline"
        title={t('public.eventsList.rssHint')}>
        {t('public.eventsList.rssFeed')}
      </a>
    </div>
  )
}
