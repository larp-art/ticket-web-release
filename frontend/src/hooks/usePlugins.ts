import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'

// Öffentlicher, unauthentifizierter Endpunkt (siehe PluginsController.GetAllPublic) — liefert
// nur die Keys geladener Addons, für den nicht eingeloggten öffentlichen Seitenrenderer (z.B.
// den Shop-Block, siehe BlockEditor/BlockRenderer). Der ausführlichere admin-plugins-Endpunkt
// (Admin-only, mit DisplayName/AdminWidgetPath) bleibt für die Addon-Verwaltung reserviert.
export function usePlugins() {
  return useQuery({
    queryKey: ['plugins'],
    queryFn: () => apiClient.get<string[]>('/plugins').then(r => r.data),
    staleTime: 5 * 60_000,
  })
}

// whileLoading: Zustand, bis die Liste geladen ist — verhindert, dass UI-Elemente kurz
// aufblitzen und wieder verschwinden (gleiches Muster wie useFeatureFlag). Default false, da
// die typischen Aufrufstellen (Block-Editor-Angebot, öffentliches Rendern einer Addon-Kachel)
// im Zweifel lieber kurz nichts als kurz eine potenziell falsche Kachel zeigen.
export function usePluginInstalled(key: string, whileLoading = false): boolean {
  const { data } = usePlugins()
  return data?.includes(key) ?? whileLoading
}
