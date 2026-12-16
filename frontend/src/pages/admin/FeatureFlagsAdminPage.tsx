import { useState, useEffect } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import AddonPackagesSection from './AddonPackagesSection'
import { ADDON_SLOTS, isAdminRoute, useAddonText, type AddonDisplay, type AddonSlot, type AddonText } from '../../hooks/useAddonDock'

interface FeatureFlag {
  key: string
  name: string
  description: string
  enabled: boolean
}

// GET /api/admin/addons (AddonDockController): installierte Plugin-Addons mit ihren Andockpunkten (Menü, Dashboard-Kachel).
interface AddonDockSetting {
  id: string
  type: 'menu' | 'tile'
  label: AddonText
  icon: string | null
  path: string
  /** Stellen nach Vorgabe des Addons. */
  defaultSlots: AddonSlot[]
  slots: AddonSlot[]
  defaultDisplay: AddonDisplay
  display: AddonDisplay
  /** false: das Ziel ist selbst eine Backend-Seite und steht ohnehin unter dem Menü. */
  embeddable: boolean
}

interface AddonInfo {
  key: string
  displayName: AddonText
  version: string | null
  description: AddonText | null
  icon: string | null
  appPath: string | null
  adminWidgetPath: string | null
  hasManifest: boolean
  items: AddonDockSetting[]
}

interface DockChoice { slots: AddonSlot[]; display: AddonDisplay }

// Stellen, nach Bereich gruppiert, wie man sie im Menü wiederfindet (Übersetzungsschlüssel ohne Punkte im Namen des Andockpunkts).
const SLOT_GROUPS: { title: string; slots: { slot: AddonSlot; text: string }[] }[] = [
  { title: 'admin.addons.groupAdmin', slots: [
    { slot: 'admin.nav', text: 'admin.addons.slotNav' },
    { slot: 'admin.settings', text: 'admin.addons.slotSettings' },
    { slot: 'admin.settings.locations', text: 'admin.addons.slotLocations' },
    { slot: 'admin.distribution.plan', text: 'admin.addons.slotDistributionPlan' },
    { slot: 'admin.dashboard', text: 'admin.addons.slotDashboard' },
  ] },
  { title: 'admin.addons.groupOrga', slots: [{ slot: 'orga.dashboard', text: 'admin.addons.slotOrgaDashboard' }] },
  { title: 'admin.addons.groupSite', slots: [{ slot: 'site.nav', text: 'admin.addons.slotSiteNav' }] },
]

const sameSlots = (a: AddonSlot[], b: AddonSlot[]) => a.length === b.length && a.every(s => b.includes(s))

const btnCls = "px-5 py-2 bg-red text-white border-0 rounded text-sm font-semibold cursor-pointer"
const smallBtn = "inline-flex items-center gap-1 px-3 py-1.5 rounded text-[0.8rem] font-semibold no-underline border border-border bg-bg text-content hover:border-ac-fill-dim"

// Einstellungen → Addons: oben die installierten Plugin-Addons (Beschreibung, Öffnen, eigene Einstellungen, wo sie im Admin-Bereich
// erscheinen), darunter die eingebauten Funktionen (Feature-Flags). Die Schalter der Addons wirken sofort (Menü und Dashboard
// aktualisieren sich), die Feature-Flags wie bisher erst mit "Speichern".
export default function FeatureFlagsAdminPage() {
  const { t } = useTranslation()

  return (
    <div className="w-full max-w-[900px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-fg-muted text-sm">← {t('adminNav.settings')}</Link>
      <h1 className="font-heading my-4 mb-2">{t('admin.featureFlags.title')}</h1>
      <p className="text-[0.85rem] text-muted mb-8">{t('admin.addons.intro')}</p>
      <AddonPackagesSection />
      <InstalledAddons />
      <FeatureFlags />
    </div>
  )
}

function InstalledAddons() {
  const { t, i18n } = useTranslation()
  const { data: addons, isLoading, isError } = useQuery({
    // Namen und Beschreibungen kommen übersetzt vom Server: bei Sprachwechsel neu holen
    queryKey: ['admin-addons', i18n.language],
    queryFn: () => apiClient.get<AddonInfo[]>('/admin/addons').then(r => r.data),
  })

  return (
    <section className="mb-8" aria-labelledby="addons-installed">
      <h2 id="addons-installed" className="text-[0.78rem] text-muted uppercase tracking-[0.08em] mb-1">{t('admin.addons.installedTitle')}</h2>
      <p className="text-[0.8rem] text-muted mb-4">{t('admin.addons.installedHint')}</p>
      {isLoading && <p className="text-sm text-muted">{t('admin.common.loading')}</p>}
      {isError && <p className="text-sm text-red">{t('admin.addons.loadFailed')}</p>}
      {addons && addons.length === 0 && (
        <p className="bg-surface rounded-lg p-6 border border-border text-sm text-muted italic">{t('admin.addons.none')}</p>
      )}
      <div className="flex flex-col gap-3">
        {addons?.map(a => <AddonCard key={a.key} addon={a} />)}
      </div>
    </section>
  )
}

function AddonCard({ addon }: { addon: AddonInfo }) {
  const { t } = useTranslation()
  const text = useAddonText()
  const qc = useQueryClient()
  const fromServer = () => Object.fromEntries(addon.items.map(i => [i.id, { slots: i.slots, display: i.display }])) as Record<string, DockChoice>
  const [choices, setChoices] = useState<Record<string, DockChoice>>(fromServer)
  const [status, setStatus] = useState<'idle' | 'saving' | 'saved' | 'error'>('idle')
  // Neuer Stand vom Server: Auswahl noch im selben Rendern übernehmen
  const [choicesOf, setChoicesOf] = useState(addon)
  if (choicesOf !== addon) {
    setChoicesOf(addon)
    setChoices(fromServer())
  }

  const save = useMutation({
    mutationFn: (change: Record<string, DockChoice | null>) => apiClient.put('/admin/addons/dock', change),
    onMutate: () => setStatus('saving'),
    onSuccess: () => setStatus('saved'),
    onError: () => { setStatus('error'); setChoices(fromServer()) },
    onSettled: () => {
      qc.invalidateQueries({ queryKey: ['addon-dock'] })     // Menüs und Dashboards sofort nachziehen
      qc.invalidateQueries({ queryKey: ['admin-addons'] })
    },
  })

  // Jede Änderung wirkt sofort: lokal anzeigen, dann speichern (bei Fehler zurück auf den Stand des Servers).
  const change = (item: AddonDockSetting, next: DockChoice) => {
    setChoices(c => ({ ...c, [item.id]: next }))
    save.mutate({ [`${addon.key}:${item.id}`]: next })
  }
  const reset = (item: AddonDockSetting) => {
    setChoices(c => ({ ...c, [item.id]: { slots: item.defaultSlots, display: item.defaultDisplay } }))
    save.mutate({ [`${addon.key}:${item.id}`]: null })
  }

  const name = text(addon.displayName)
  const widgetPage = addon.adminWidgetPath ? `/admin/addons/plugins/${addon.key}` : null
  // "Öffnen": die Oberfläche des Addons (app aus addon.json, sonst das Ziel der Kachel) — nicht, wenn das ohnehin die Einstellungsseite ist.
  const openPath = addon.appPath ?? addon.items.find(i => i.type === 'tile')?.path ?? addon.items[0]?.path ?? null
  const showOpen = openPath && openPath !== widgetPage
  // Mehrere Einträge oder abweichender Name: jeden Eintrag beschriften, damit klar ist, welcher wohin kommt.
  const showItemTitle = addon.items.length > 1 || addon.items.some(i => text(i.label) !== name)

  return (
    <article className="bg-surface rounded-lg border border-border p-5" aria-labelledby={`addon-${addon.key}`}>
      <div className="flex flex-wrap items-start gap-4">
        <span className="text-[1.9rem] leading-none mt-[2px]" aria-hidden="true">{addon.icon ?? '🧩'}</span>
        <div className="flex-1 min-w-[220px]">
          <div className="flex flex-wrap items-baseline gap-x-2">
            <h3 id={`addon-${addon.key}`} className="text-[1rem] font-semibold text-content m-0">{name}</h3>
            {addon.version && <span className="text-[0.75rem] text-muted">{t('admin.addons.version', { version: addon.version })}</span>}
          </div>
          {addon.description && <p className="addon-desc text-[0.82rem] text-muted mt-1 mb-0">{text(addon.description)}</p>}
        </div>
        <div className="flex flex-wrap gap-2">
          {showOpen && (isAdminRoute(openPath)
            ? <Link to={openPath} className={smallBtn}>{t('admin.addons.open')} →</Link>
            : <a href={openPath} className={smallBtn}>{t('admin.addons.open')} ↗</a>)}
          {widgetPage && <Link to={widgetPage} className={smallBtn}>⚙ {t('admin.addons.settings')}</Link>}
        </div>
      </div>

      <div className="mt-4 pt-3 border-t border-border">
        <div className="flex items-center gap-3 mb-2">
          <span className="text-[0.75rem] text-muted uppercase tracking-[0.06em]">{t('admin.addons.showIn')}</span>
          <span role="status" aria-live="polite" className="text-[0.75rem]"
            style={{ color: status === 'error' ? 'var(--ac-fg-danger-strong)' : 'var(--ac-fg-success)' }}>
            {status === 'saving' ? t('admin.common.saving') : status === 'saved' ? `✓ ${t('admin.common.saved')}` : status === 'error' ? t('admin.addons.saveFailed') : ''}
          </span>
        </div>
        {addon.items.length === 0 ? (
          <p className="text-[0.8rem] text-muted m-0">{t('admin.addons.noDock')}</p>
        ) : (
          <div className="flex flex-col gap-2">
            {addon.items.map(i => (
              <DockItemSettings key={i.id} addonKey={addon.key} item={i} title={showItemTitle ? text(i.label) : null}
                choice={choices[i.id] ?? { slots: i.slots, display: i.display }}
                onChange={next => change(i, next)} onReset={() => reset(i)} />
            ))}
          </div>
        )}
      </div>
    </article>
  )
}

// Ein Eintrag eines Addons: an welchen Stellen er erscheint und wie er aus Backend und Orga-Bereich öffnet.
function DockItemSettings({ addonKey, item, title, choice, onChange, onReset }: {
  addonKey: string
  item: AddonDockSetting
  title: string | null
  choice: DockChoice
  onChange: (next: DockChoice) => void
  onReset: () => void
}) {
  const { t } = useTranslation()
  const base = `addon-${addonKey}-${item.id}`
  const isDefault = sameSlots(choice.slots, item.defaultSlots) && choice.display === item.defaultDisplay
  const toggleSlot = (slot: AddonSlot, on: boolean) => {
    const slots = on ? [...choice.slots, slot] : choice.slots.filter(s => s !== slot)
    onChange({ ...choice, slots: ADDON_SLOTS.filter(s => slots.includes(s)) })
  }
  // Nur Webseite gewählt: dort gibt es kein Backend-Menü, die Darstellung spielt keine Rolle.
  const onlySite = choice.slots.length > 0 && choice.slots.every(s => s.startsWith('site.'))

  return (
    <fieldset className="dock-item m-0 min-w-0 px-3 py-3 rounded border border-border bg-bg" data-item={item.id}
      aria-labelledby={title ? `${base}-title` : `addon-${addonKey}`}>
      {(title || !isDefault) && (
        <div className="flex flex-wrap items-center gap-2 mb-2">
          {title && (
            <span id={`${base}-title`} className="text-sm font-semibold text-content">
              {item.icon && <span aria-hidden="true">{item.icon} </span>}{title}
              <span className="font-normal text-muted"> · {t(item.type === 'tile' ? 'admin.addons.typeTile' : 'admin.addons.typeMenu')}</span>
            </span>
          )}
          {!isDefault && (
            <button type="button" onClick={onReset} className="dock-reset ml-auto bg-transparent border-0 p-0 text-[0.75rem] text-muted underline cursor-pointer">
              {t('admin.addons.reset')}
            </button>
          )}
        </div>
      )}

      <div className="flex flex-col gap-2">
        {SLOT_GROUPS.map(g => (
          <div key={g.title} className="flex flex-wrap items-baseline gap-x-4 gap-y-1">
            <span className="text-[0.75rem] text-muted w-[110px] shrink-0">{t(g.title)}</span>
            <div className="flex flex-wrap gap-x-4 gap-y-1 flex-1 min-w-[200px]">
              {g.slots.map(({ slot, text: key }) => (
                <label key={slot} className="inline-flex items-center gap-2 text-[0.85rem] text-content cursor-pointer">
                  <input type="checkbox" className="w-4 h-4 shrink-0 accent-red cursor-pointer" data-slot={slot}
                    checked={choice.slots.includes(slot)} onChange={e => toggleSlot(slot, e.target.checked)} />
                  <span>
                    {t(key)}
                    {item.defaultSlots.includes(slot) && <span className="text-muted text-[0.75rem]"> ({t('admin.addons.defaultMark')})</span>}
                  </span>
                </label>
              ))}
            </div>
          </div>
        ))}
      </div>
      {choice.slots.length === 0 && <p className="text-[0.78rem] text-muted mt-2 mb-0">{t('admin.addons.nowhere')}</p>}

      <div className="mt-3 pt-2 border-t border-border flex flex-wrap items-baseline gap-x-4 gap-y-1">
        <span className="text-[0.75rem] text-muted w-[110px] shrink-0">{t('admin.addons.openFrom')}</span>
        {item.embeddable ? (
          <div className="flex flex-wrap gap-x-4 gap-y-1 flex-1 min-w-[200px]" role="radiogroup" aria-label={t('admin.addons.openFrom')}>
            {(['page', 'embedded'] as AddonDisplay[]).map(d => (
              <label key={d} className={`inline-flex items-center gap-2 text-[0.85rem] text-content ${onlySite ? 'opacity-60' : 'cursor-pointer'}`}>
                <input type="radio" name={`${base}-display`} value={d} className="w-4 h-4 shrink-0 accent-red cursor-pointer" disabled={onlySite}
                  checked={choice.display === d} onChange={() => onChange({ ...choice, display: d })} />
                <span>{t(d === 'page' ? 'admin.addons.displayPage' : 'admin.addons.displayEmbedded')}</span>
              </label>
            ))}
          </div>
        ) : (
          <span className="text-[0.8rem] text-muted flex-1">{t('admin.addons.displayBackendPage')}</span>
        )}
      </div>
      {item.embeddable && choice.slots.some(s => s.startsWith('site.')) && (
        <p className="text-[0.75rem] text-muted mt-1 mb-0">{t('admin.addons.displaySiteHint')}</p>
      )}
    </fieldset>
  )
}

function FeatureFlags() {
  const { t, i18n } = useTranslation()
  const qc = useQueryClient()
  const [states, setStates] = useState<Record<string, boolean>>({})

  const { data, isLoading } = useQuery({
    // Namen und Beschreibungen kommen übersetzt vom Server: bei Sprachwechsel neu holen
    queryKey: ['feature-flags', 'admin', i18n.language],
    queryFn: () => apiClient.get<FeatureFlag[]>('/settings/feature-flags').then(r => r.data),
  })

  useEffect(() => {
    if (data) setStates(Object.fromEntries(data.map(f => [f.key, f.enabled])))
  }, [data])

  const saveMutation = useMutation({
    mutationFn: () => apiClient.put('/settings/feature-flags', states),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['feature-flags'] })
      qc.invalidateQueries({ queryKey: ['my-permissions'] })   // z.B. Orga-Bereich: Link in der Navigation sofort ein-/ausblenden
    },
  })

  return (
    <section aria-labelledby="addons-builtin">
      <h2 id="addons-builtin" className="text-[0.78rem] text-muted uppercase tracking-[0.08em] mb-1">{t('admin.addons.featuresTitle')}</h2>
      <p className="text-[0.8rem] text-muted mb-4">{t('admin.featureFlags.description')}</p>
      <div className="bg-surface rounded-lg p-6 border border-border">
        {isLoading ? <p className="text-sm text-muted">{t('admin.common.loading')}</p> : (!data || data.length === 0) ? (
          <p className="text-sm text-muted italic">{t('admin.featureFlags.empty')}</p>
        ) : (
          <div className="flex flex-col gap-1">
            {data.map(flag => (
              <label key={flag.key}
                className="flex items-start gap-3 px-3 py-3 rounded border border-border bg-bg cursor-pointer">
                <input type="checkbox"
                  checked={states[flag.key] ?? flag.enabled}
                  onChange={e => setStates(s => ({ ...s, [flag.key]: e.target.checked }))}
                  className="w-4 h-4 mt-[2px] cursor-pointer accent-red shrink-0" />
                <span>
                  <span className="block text-sm font-semibold text-content">{flag.name}</span>
                  <span className="block text-[0.8rem] text-muted mt-[2px]">{flag.description}</span>
                </span>
              </label>
            ))}
          </div>
        )}

        <div className="flex gap-3 items-center mt-5">
          <button onClick={() => saveMutation.mutate()} className={btnCls}
            disabled={saveMutation.isPending || !data || data.length === 0}>
            {saveMutation.isPending ? t('admin.common.saving') : t('admin.common.save')}
          </button>
          {saveMutation.isSuccess && (
            <span className="bg-[#1a6b1a] text-white text-[length:0.78rem] py-[0.2rem] px-[0.6rem] rounded-[12px] font-semibold">
              ✓ {t('admin.common.saved')}
            </span>
          )}
        </div>
      </div>
    </section>
  )
}
