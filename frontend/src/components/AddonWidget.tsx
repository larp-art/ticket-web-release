import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useAddonWidgetCatalog, useAddonWidgetCatalogs } from '../hooks/useAddonWidgets'
import { parseWidgetOptions, widgetHeight, widgetSrc } from '../utils/addonWidgets'
import type { WidgetParam } from '../utils/addonWidgets'
import type { AddonWidgetBlock } from '../types/blocks'

// ── Öffentliche Darstellung ─────────────────────────────────────────────────

/**
 * Zeigt ein Addon-Widget als iframe. Aufgelöst wird gegen den Katalog des Addons (widgets.json): Im Block stehen nur Addon-Key,
 * Widget-Id und Parameter, nie eine Adresse. Ein Widget, das es nicht (mehr) gibt oder dessen Addon nicht installiert ist, zeigt
 * nichts. Die Höhe meldet das Widget selbst per postMessage { type: 'larp-widget-height', height }; angenommen wird das nur vom
 * eigenen iframe und von derselben Origin.
 */
export function AddonWidgetBlockContent({ block, fullWidth = false }: { block: AddonWidgetBlock; fullWidth?: boolean }) {
  const catalog = useAddonWidgetCatalog(block.addon)
  const frame = useRef<HTMLIFrameElement>(null)
  const [height, setHeight] = useState(240)

  useEffect(() => {
    function onMessage(e: MessageEvent) {
      if (e.origin !== window.location.origin || e.source !== frame.current?.contentWindow) return
      const reported = widgetHeight(e.data)
      if (reported != null) setHeight(reported)
    }
    window.addEventListener('message', onMessage)
    return () => window.removeEventListener('message', onMessage)
  }, [])

  const widget = catalog?.widgets.find(w => w.id === block.widget)
  if (!catalog || !widget) return null

  return (
    <iframe
      ref={frame}
      src={widgetSrc(catalog, widget, block.params, fullWidth)}
      title={block.heading || widget.title}
      loading="lazy"
      scrolling="no"
      // Gleiche Origin (das Widget liest die Anmeldung aus dem localStorage), aber ohne Formulare und Dialoge, und das Fenster
      // wechselt nur per Klick: Links im Widget öffnen ihr Ziel im übergeordneten Fenster (target="_top").
      sandbox="allow-scripts allow-same-origin allow-popups allow-popups-to-escape-sandbox allow-top-navigation-by-user-activation"
      className="block w-full border-0"
      style={{ height }}
    />
  )
}

// ── Editor im Admin ─────────────────────────────────────────────────────────

const inputCls = 'w-full px-[0.6rem] py-[0.4rem] bg-bg border border-border rounded text-content text-sm'

function defaultsOf(params: WidgetParam[] | undefined): Record<string, string> {
  const out: Record<string, string> = {}
  for (const p of params ?? []) if (p.default !== undefined) out[p.key] = p.default
  return out
}

/** Auswahl eines Parameters: fest aus dem Katalog oder vom Server (optionsUrl, z.B. die Highlight-Gruppen des Shops). */
function ParamSelect({ param, value, onChange }: { param: WidgetParam; value: string; onChange: (v: string) => void }) {
  const { data = [], isLoading } = useQuery({
    queryKey: ['addon-widget-options', param.optionsUrl],
    queryFn: async () => {
      const res = await fetch(param.optionsUrl!, { headers: { Accept: 'application/json' } })
      return res.ok ? parseWidgetOptions(await res.json()) : []
    },
    enabled: !!param.optionsUrl,
    staleTime: 60_000,
  })
  const options = param.optionsUrl ? data : param.options ?? []
  return (
    <select value={value} onChange={e => onChange(e.target.value)} disabled={isLoading} className={inputCls}>
      <option value="">{param.emptyLabel ?? '—'}</option>
      {/* Gespeicherter Wert, den die Liste (noch) nicht nennt: sichtbar lassen statt stillschweigend umstellen */}
      {value && !options.some(o => o.value === value) && <option value={value}>{value}</option>}
      {options.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
    </select>
  )
}

export function AddonWidgetEditor({ block, onUpdate }: {
  block: AddonWidgetBlock
  onUpdate: (patch: Partial<Omit<AddonWidgetBlock, 'id' | 'type'>>) => void
}) {
  const { t } = useTranslation()
  const { catalogs, loading } = useAddonWidgetCatalogs()
  const catalog = catalogs.find(c => c.addon === block.addon)
  const widget = catalog?.widgets.find(w => w.id === block.widget)

  if (loading) return <p className="text-[0.85rem] text-muted">{t('public.loading')}</p>
  if (catalogs.length === 0) return <p className="text-[0.85rem] text-muted">{t('admin.blockEditor.addonWidget.none')}</p>

  const setParam = (key: string, value: string) => onUpdate({ params: { ...block.params, [key]: value } })

  return (
    <div className="flex flex-col gap-2" data-testid="addon-widget-fields">
      <p className="text-[0.85rem] text-muted">{t('admin.blockEditor.addonWidget.hint')}</p>
      <div className="grid gap-2 sm:grid-cols-2">
        <select value={block.addon} className={inputCls} aria-label={t('admin.blockEditor.addonWidget.chooseAddon')}
          onChange={e => {
            const first = catalogs.find(c => c.addon === e.target.value)?.widgets[0]
            onUpdate({ addon: e.target.value, widget: first?.id ?? '', params: defaultsOf(first?.params) })
          }}>
          {!catalog && <option value={block.addon}>{block.addon || t('admin.blockEditor.addonWidget.chooseAddon')}</option>}
          {catalogs.map(c => <option key={c.addon} value={c.addon}>{c.title}</option>)}
        </select>
        <select value={block.widget} className={inputCls} disabled={!catalog} aria-label={t('admin.blockEditor.addonWidget.chooseWidget')}
          onChange={e => onUpdate({ widget: e.target.value, params: defaultsOf(catalog?.widgets.find(w => w.id === e.target.value)?.params) })}>
          {!widget && <option value={block.widget}>{block.widget || t('admin.blockEditor.addonWidget.chooseWidget')}</option>}
          {catalog?.widgets.map(w => <option key={w.id} value={w.id}>{w.title}</option>)}
        </select>
      </div>

      {block.addon && !catalog && <p className="text-[0.85rem] text-fg-danger-strong">{t('admin.blockEditor.addonWidget.addonMissing')}</p>}
      {catalog && block.widget && !widget && <p className="text-[0.85rem] text-fg-danger-strong">{t('admin.blockEditor.addonWidget.missing')}</p>}
      {widget?.description && <p className="text-[0.8rem] text-muted">{widget.description}</p>}

      <label className="flex items-start gap-2 text-[0.8rem] text-content cursor-pointer">
        <input type="checkbox" className="mt-[2px]" checked={block.fullWidth ?? false} data-testid="addon-widget-full-width"
          onChange={e => onUpdate({ fullWidth: e.target.checked })} />
        <span>
          {t('admin.blockEditor.addonWidget.fullWidth')}
          <span className="block text-muted">{t('admin.blockEditor.addonWidget.fullWidthHint')}</span>
        </span>
      </label>

      {widget?.params?.map(p => {
        const stored = block.params?.[p.key]
        const value = typeof stored === 'string' ? stored : p.default ?? ''
        return (
          <label key={p.key} className="flex flex-col gap-1 text-[0.8rem] text-muted">
            <span>{p.label}{p.required && ' *'}</span>
            {p.type === 'select' ? <ParamSelect param={p} value={value} onChange={v => setParam(p.key, v)} />
              : p.type === 'boolean' ? (
                <span className="flex items-center gap-2 text-content">
                  <input type="checkbox" checked={value === 'true'} onChange={e => setParam(p.key, e.target.checked ? 'true' : 'false')} />
                </span>
              )
              : <input type={p.type === 'number' ? 'number' : 'text'} min={p.min} max={p.max} value={value} className={inputCls}
                  onChange={e => setParam(p.key, e.target.value)} />}
          </label>
        )
      })}
    </div>
  )
}
