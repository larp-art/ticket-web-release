import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { MAP_PROVIDER_NAMES, type MapEmbed, type MapSettings } from '../../utils/maps'

type ServiceKey = 'google' | 'openStreetMap' | 'here' | 'what3Words'

// Reihenfolge wie auf der Veranstaltungsseite; what3words ist kein Kartendienst im engeren Sinn, steht aber an derselben Stelle
const SERVICES: { key: ServiceKey; name: string; hintKey: string }[] = [
  { key: 'google', name: MAP_PROVIDER_NAMES.google, hintKey: 'admin.settings.maps.googleHint' },
  { key: 'openStreetMap', name: MAP_PROVIDER_NAMES.osm, hintKey: 'admin.settings.maps.osmHint' },
  { key: 'here', name: MAP_PROVIDER_NAMES.here, hintKey: 'admin.settings.maps.hereHint' },
  { key: 'what3Words', name: 'what3words', hintKey: 'admin.settings.maps.what3wordsHint' },
]

/** Abgeschalteter Dienst kann nicht eingebettet sein (wie MapSettings.Normalize am Server) */
function normalize(s: MapSettings): MapSettings {
  const ok = (s.embed === 'google' && s.google) || (s.embed === 'osm' && s.openStreetMap)
  return ok ? s : { ...s, embed: 'none' }
}

// Einstellungen → Location: welche Kartendienste die Seite benutzt. Jede Änderung wird sofort gespeichert.
export default function MapSettingsSection() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { data } = useQuery({
    queryKey: ['map-settings'],
    queryFn: () => apiClient.get<MapSettings>('/settings/maps').then(r => r.data),
  })
  const [local, setLocal] = useState<MapSettings | null>(null)
  const [saved, setSaved] = useState(false)
  const settings = local ?? data
  const save = useMutation({
    mutationFn: (next: MapSettings) => apiClient.put('/settings/maps', next),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['map-settings'] })
      setSaved(true); setTimeout(() => setSaved(false), 2500)
    },
  })
  const change = (patch: Partial<MapSettings>) => {
    if (!settings) return
    const next = normalize({ ...settings, ...patch })
    setLocal(next)
    save.mutate(next)
  }

  const allOff = settings != null && !settings.google && !settings.openStreetMap && !settings.here && !settings.what3Words
  const embedOptions: { value: MapEmbed; label: string; enabled: boolean }[] = [
    { value: 'none', label: t('admin.settings.maps.embedNone'), enabled: true },
    { value: 'google', label: MAP_PROVIDER_NAMES.google, enabled: !!settings?.google },
    { value: 'osm', label: MAP_PROVIDER_NAMES.osm, enabled: !!settings?.openStreetMap },
  ]

  return (
    <section className="bg-surface rounded-lg p-6 border border-border mb-6" data-map-settings>
      <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.maps.title')}</h2>
      <p className="text-[0.85rem] text-muted mt-0 mb-4">{t('admin.settings.maps.intro')}</p>

      {SERVICES.map(svc => (
        <label key={svc.key} className="flex items-start gap-2 text-sm text-content cursor-pointer mt-3">
          <input type="checkbox" className="mt-[3px]" data-map-service={svc.key} checked={settings?.[svc.key] ?? false} disabled={!settings}
            onChange={e => change({ [svc.key]: e.target.checked })} />
          <span>
            {svc.name}
            <span className="block text-[0.78rem] text-muted">{t(svc.hintKey)}</span>
          </span>
        </label>
      ))}
      {allOff && <p className="text-[0.8rem] text-muted mt-3 mb-0" data-maps-all-off>{t('admin.settings.maps.allOff')}</p>}

      <h3 className="text-[0.95rem] mt-6 mb-1 text-content font-semibold">{t('admin.settings.maps.embedTitle')}</h3>
      <p className="text-[0.78rem] text-muted mt-0 mb-2">{t('admin.settings.maps.embedHint')}</p>
      <div className="flex flex-wrap gap-x-6 gap-y-2">
        {embedOptions.map(o => (
          <label key={o.value} className={`flex items-center gap-2 text-sm ${o.enabled ? 'text-content cursor-pointer' : 'text-muted opacity-60'}`}>
            <input type="radio" name="map-embed" data-map-embed={o.value} checked={(settings?.embed ?? 'none') === o.value}
              disabled={!settings || !o.enabled} onChange={() => change({ embed: o.value })} />
            {o.label}
          </label>
        ))}
      </div>
      <label className={`flex items-start gap-2 text-sm mt-4 ${settings?.embed !== 'none' ? 'text-content cursor-pointer' : 'text-muted opacity-60'}`}>
        <input type="checkbox" className="mt-[3px]" data-map-embed-on-click checked={settings?.embedOnClick ?? false}
          disabled={!settings || settings.embed === 'none'} onChange={e => change({ embedOnClick: e.target.checked })} />
        <span>
          {t('admin.settings.maps.embedOnClick')}
          <span className="block text-[0.78rem] text-muted">{t('admin.settings.maps.embedOnClickHint')}</span>
        </span>
      </label>

      {saved && <p className="text-[0.8rem] text-fg-success-dim mt-3 mb-0">✓ {t('admin.paymentRequestTemplate.saved')}</p>}
      {save.isError && <p className="text-[0.8rem] text-fg-danger-strong mt-3 mb-0">{t('admin.cancellationPolicy.saveFailed')}</p>}
    </section>
  )
}
