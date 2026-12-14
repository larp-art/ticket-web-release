import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useMapSettings } from '../hooks/useMapSettings'
import { MAP_PROVIDER_NAMES, mapEmbed, mapLinks, pointOf } from '../utils/maps'

interface Props {
  location: { name?: string; googleMapsUrl?: string | null; latitude?: number | null; longitude?: number | null }
}

// Merkt sich für diesen Tab, dass die Karte eines Dienstes schon einmal geladen wurde (sonst fragt jede Veranstaltung neu)
const key = (provider: string) => `map-embed-ok:${provider}`
function remembered(provider: string) {
  try { return sessionStorage.getItem(key(provider)) === '1' } catch { return false }
}

/**
 * Karte zum Ort einer Veranstaltung: eingebettete Karte und Links zu den Kartendiensten, wie unter Einstellungen → Location
 * gewählt. Ist „erst nach Klick laden“ an, steht statt der Karte ein Hinweis mit Knopf; bis dahin geht nichts an den Dienst.
 */
export default function LocationMap({ location }: Props) {
  const { t } = useTranslation()
  const settings = useMapSettings()
  const [clicked, setClicked] = useState<string | null>(null)

  const embed = mapEmbed(settings, location)
  const links = mapLinks(settings, pointOf(location))
  if (!embed && links.length === 0) return null

  const provider = embed ? MAP_PROVIDER_NAMES[embed.provider] : ''
  const show = embed != null && (!settings.embedOnClick || clicked === embed.provider || remembered(embed.provider))

  return (
    <div className="mb-8" data-location-map={embed?.provider ?? 'links'}>
      {embed && (
        <div className="rounded-lg overflow-hidden border border-border">
          {show ? (
            <iframe src={embed.url} width="100%" height="400" title={t('public.event.mapTitle', { provider })}
              className="block border-0" allowFullScreen loading="lazy"
              referrerPolicy="no-referrer-when-downgrade" />
          ) : (
            <div className="flex flex-col items-center justify-center gap-4 h-[400px] max-md:h-[260px] px-6 text-center bg-surface">
              <p className="m-0 max-w-[34rem] text-muted text-[0.95rem] leading-[1.6]">{t('public.event.mapNotice', { provider })}</p>
              <button type="button" data-map-load
                onClick={() => {
                  try { sessionStorage.setItem(key(embed.provider), '1') } catch { /* privater Modus: gilt dann nur für diese Seite */ }
                  setClicked(embed.provider)
                }}
                className="px-6 py-2 bg-red text-white border-0 rounded font-semibold cursor-pointer">
                {t('public.event.mapLoad')}
              </button>
            </div>
          )}
        </div>
      )}
      {links.length > 0 && (
        <p className={`m-0 text-muted text-[0.9rem] ${embed ? 'mt-2' : ''}`} data-map-links>
          {t('public.event.mapOpenIn')}{' '}
          {links.map((l, i) => (
            <span key={l.provider}>
              {i > 0 && ' · '}
              <a href={l.url} target="_blank" rel="noopener noreferrer" className="text-red no-underline hover:underline">{l.name}</a>
            </span>
          ))}
        </p>
      )}
    </div>
  )
}
