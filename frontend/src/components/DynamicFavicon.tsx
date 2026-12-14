import { useEffect } from 'react'
import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'

/**
 * Setzt das Favicon zur Laufzeit auf den in den Branding-Einstellungen hinterlegten Wert
 * (Admin → Einstellungen → Logo & Branding). Ist dort nichts gesetzt, bleibt das
 * per FAVICON_URL zur Build-/Startzeit eingebundene Favicon aus der index.html erhalten.
 * Reihenfolge: Branding-Einstellung > FAVICON_URL (.env) > keins.
 */
export default function DynamicFavicon() {
  const { data } = useQuery({
    queryKey: ['branding'],
    queryFn: () => apiClient.get<{ faviconUrl?: string }>('/settings/branding').then(r => r.data),
    staleTime: Infinity,
  })

  const faviconUrl = data?.faviconUrl

  useEffect(() => {
    if (!faviconUrl) return

    const links = document.head.querySelectorAll<HTMLLinkElement>('link[rel~="icon"]')
    if (links.length === 0) {
      const link = document.createElement('link')
      link.rel = 'icon'
      link.href = faviconUrl
      document.head.appendChild(link)
    } else {
      links.forEach(link => { link.href = faviconUrl })
    }
  }, [faviconUrl])

  return null
}
