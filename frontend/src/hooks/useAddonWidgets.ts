import { useQueries, useQuery } from '@tanstack/react-query'
import { usePluginInstalled, usePlugins } from './usePlugins'
import { addonBasePath, parseCatalog } from '../utils/addonWidgets'
import type { AddonWidgetCatalog } from '../utils/addonWidgets'

// Kataloge der Addon-Widgets laden (Format und Prüfung: utils/addonWidgets.ts). Gefragt wird nur nach Addons, die
// GET /api/plugins als installiert nennt; der Pfad entsteht aus dem Plugin-Key, nie aus dem gespeicherten Block.

async function fetchCatalogAt(addon: string, basePath: string): Promise<AddonWidgetCatalog | null> {
  try {
    const res = await fetch(`${basePath}/widgets.json`, { headers: { Accept: 'application/json' } })
    if (!res.ok || !(res.headers.get('content-type') ?? '').includes('json')) return null
    return parseCatalog(addon, basePath, await res.json())
  } catch {
    return null
  }
}

/** Erst die eigene Oberfläche des Addons (`/shop/widgets.json`), sonst dessen API (`/api/shop/widgets.json`). */
async function fetchCatalog(addon: string): Promise<AddonWidgetCatalog | null> {
  const base = addonBasePath(addon)
  return (await fetchCatalogAt(addon, base)) ?? (await fetchCatalogAt(addon, `/api${base}`))
}

const catalogQuery = (addon: string) => ({
  queryKey: ['addon-widgets', addon],
  queryFn: () => fetchCatalog(addon),
  staleTime: 5 * 60_000,
})

/** Kataloge aller installierten Addons, die Widgets anbieten (Editor); Addons ohne Katalog fehlen. */
export function useAddonWidgetCatalogs(): { catalogs: AddonWidgetCatalog[]; loading: boolean } {
  const { data: plugins, isLoading } = usePlugins()
  const results = useQueries({ queries: (plugins ?? []).map(catalogQuery) })
  return {
    catalogs: results.map(r => r.data).filter((c): c is AddonWidgetCatalog => !!c),
    loading: isLoading || results.some(r => r.isLoading),
  }
}

/** Katalog eines Addons (Anzeige eines Blocks): null, solange er lädt, ohne Katalog oder wenn das Addon nicht installiert ist. */
export function useAddonWidgetCatalog(addon: string): AddonWidgetCatalog | null {
  const installed = usePluginInstalled(addon)
  const { data } = useQuery({ ...catalogQuery(addon), enabled: installed })
  return installed ? data ?? null : null
}
