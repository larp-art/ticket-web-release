// Addon-Widgets (siehe docs/addon-plugins.md, „Addon-Widgets in Contentseiten“): Ein Addon legt unter <Addon-Pfad>/widgets.json
// einen Katalog kleiner, einbettbarer Seiten ab; der Block „addon-widget“ zeigt sie per iframe in der Seite. Der Kern kennt dadurch
// weder ein einzelnes Addon noch dessen Widgets, er liest nur diesen Katalog. Format und Regeln wie in larp-art-base, damit ein
// Addon in beiden Hosts gleich funktioniert. Hier steht nur das Lesen und Prüfen (ohne Abhängigkeiten, siehe
// scripts/addonWidgets.test.mjs); geladen wird in hooks/useAddonWidgets.ts.

export interface WidgetOption { value: string; label: string }

export interface WidgetParam {
  key: string
  label: string
  type: 'text' | 'number' | 'select' | 'boolean'
  required?: boolean
  /** Vorgabewert als Text (auch bei number/boolean: "6", "true"). */
  default?: string
  min?: number
  max?: number
  /** Feste Auswahl (type "select"). */
  options?: WidgetOption[]
  /** Auswahl vom Server (type "select"): absoluter Pfad auf dieser Domain, Antwort [{ value, label }]. */
  optionsUrl?: string
  /** Beschriftung der leeren Auswahl, z.B. "Alle Gruppen". */
  emptyLabel?: string
}

export interface WidgetDef {
  id: string
  title: string
  description?: string
  /** Pfad relativ zum Addon-Pfad, z.B. "app/widgets/highlights". */
  path: string
  params?: WidgetParam[]
}

export interface AddonWidgetCatalog {
  /** Plugin-Key, wie ihn GET /api/plugins liefert (z.B. "Shop"). */
  addon: string
  /** Pfad, unter dem der Katalog lag (z.B. "/api/shop"); die Widget-Pfade hängen daran. */
  basePath: string
  title: string
  widgets: WidgetDef[]
}

const PARAM_TYPES = ['text', 'number', 'select', 'boolean']

/** "PnpDisplay" → "/pnp-display", "Shop" → "/shop": Der Pfad eines Addons ist der kebab-case seines Plugin-Keys. */
export function addonBasePath(key: string): string {
  return '/' + key.replace(/([a-z0-9])([A-Z])/g, '$1-$2').toLowerCase()
}

const isRelativePath = (p: unknown): p is string =>
  typeof p === 'string' && p.length > 0 && !p.startsWith('/') && !p.includes('..') && !p.includes('://') && !p.includes('\\')

// Browser lesen "\" in Adressen wie "/": "/\fremd.example" wäre eine fremde Domain
const isSameOriginPath = (p: unknown): p is string =>
  typeof p === 'string' && p.startsWith('/') && !p.startsWith('//') && !p.includes('\\')

const text = (v: unknown) => typeof v === 'string' ? v : undefined
const number = (v: unknown) => typeof v === 'number' && Number.isFinite(v) ? v : undefined

/** Auswahlliste eines Parameters, fest aus dem Katalog oder als Antwort von optionsUrl; Unlesbares entfällt. */
export function parseWidgetOptions(list: unknown): WidgetOption[] {
  return (Array.isArray(list) ? list : [])
    .filter((o): o is WidgetOption => typeof o?.value === 'string' && typeof o.label === 'string')
    .map(o => ({ value: o.value, label: o.label }))
}

function parseParam(value: unknown): WidgetParam | null {
  const p = value as Partial<Record<keyof WidgetParam, unknown>> | null
  if (!p || typeof p.key !== 'string' || !/^[\w-]+$/.test(p.key) || typeof p.label !== 'string') return null
  if (typeof p.type !== 'string' || !PARAM_TYPES.includes(p.type)) return null
  if (p.optionsUrl !== undefined && !isSameOriginPath(p.optionsUrl)) return null
  return {
    key: p.key, label: p.label, type: p.type as WidgetParam['type'],
    required: p.required === true,
    // Vorgaben gelten als Text, auch wenn der Katalog eine Zahl oder true/false schreibt
    default: typeof p.default === 'string' ? p.default
      : typeof p.default === 'number' || typeof p.default === 'boolean' ? String(p.default) : undefined,
    min: number(p.min), max: number(p.max),
    options: Array.isArray(p.options) ? parseWidgetOptions(p.options) : undefined,
    optionsUrl: p.optionsUrl as string | undefined,
    emptyLabel: text(p.emptyLabel),
  }
}

/**
 * Nimmt nur an, was wie ein Katalog aussieht. Alles andere (z.B. die index.html einer Oberfläche, die für unbekannte Pfade
 * zurückfällt) ergibt null, ebenso ein Katalog ohne gültiges Widget. Einträge mit Pfaden, die den Addon-Pfad verlassen könnten,
 * und Parameter mit unpassendem Namen oder fremder optionsUrl entfallen einzeln.
 */
export function parseCatalog(addon: string, basePath: string, data: unknown): AddonWidgetCatalog | null {
  const d = data as { title?: unknown; widgets?: unknown } | null
  if (!d || !Array.isArray(d.widgets)) return null
  const widgets: WidgetDef[] = []
  for (const w of d.widgets as (Partial<Record<keyof WidgetDef, unknown>> | null)[]) {
    if (typeof w?.id !== 'string' || typeof w.title !== 'string' || !isRelativePath(w.path)) continue
    const params = (Array.isArray(w.params) ? w.params : []).map(parseParam).filter((p): p is WidgetParam => p !== null)
    widgets.push({ id: w.id, title: w.title, description: text(w.description), path: w.path, params })
  }
  if (widgets.length === 0) return null
  return { addon, basePath, title: text(d.title) ?? addon, widgets }
}

/**
 * Adresse eines Widgets: Addon-Pfad + Pfad aus dem Katalog + die im Katalog genannten Parameter (gespeicherter Wert, sonst
 * Vorgabe). Im Block steht nie eine Adresse, und Parameter, die der Katalog nicht kennt, gehen nicht mit.
 * fullWidth: Der Block steht wirklich über die ganze Breite, das Widget richtet seinen Inhalt dann selbst aus.
 */
export function widgetSrc(catalog: AddonWidgetCatalog, widget: WidgetDef, params: unknown, fullWidth = false): string {
  const stored = params && typeof params === 'object' ? params as Record<string, unknown> : {}
  const query = new URLSearchParams()
  for (const p of widget.params ?? []) {
    const value = typeof stored[p.key] === 'string' ? stored[p.key] as string : p.default
    if (value) query.set(p.key, value)
  }
  if (fullWidth) query.set('fullWidth', '1')
  const search = query.toString()
  return `${catalog.basePath}/${widget.path}${search ? `?${search}` : ''}`
}

export const WIDGET_MIN_HEIGHT = 40
// Nur Schutz gegen ein Widget, das sich endlos hochmeldet: lange Listen am Handy brauchen weit über 4000 px
export const WIDGET_MAX_HEIGHT = 100_000

/** Höhe in Pixeln aus der Meldung eines Widgets ({ type: 'larp-widget-height', height }); null bei jeder anderen Nachricht. */
export function widgetHeight(message: unknown): number | null {
  const d = message as { type?: unknown; height?: unknown } | null
  if (d?.type !== 'larp-widget-height' || typeof d.height !== 'number' || !Number.isFinite(d.height)) return null
  return Math.min(Math.max(Math.ceil(d.height), WIDGET_MIN_HEIGHT), WIDGET_MAX_HEIGHT)
}
