import { useEffect } from 'react'
import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'
import { useConsent } from '../context/ConsentContext'

// Globale Variablen von gtag.js; erst nach Zustimmung und Laden des Skripts vorhanden
declare global {
  interface Window {
    dataLayer?: unknown[]
    gtag?: (...args: unknown[]) => void
  }
}

export default function GoogleAnalytics() {
  const { consent } = useConsent()

  const { data } = useQuery({
    queryKey: ['analytics-settings'],
    queryFn: () => apiClient.get<{ googleAnalyticsId: string | null }>('/settings/analytics').then(r => r.data),
    staleTime: Infinity,
  })

  const gaId = data?.googleAnalyticsId

  useEffect(() => {
    if (consent !== 'accepted' || !gaId) return
    if (document.getElementById('ga-script')) return

    const script = document.createElement('script')
    script.id = 'ga-script'
    script.src = `https://www.googletagmanager.com/gtag/js?id=${gaId}`
    script.async = true
    document.head.appendChild(script)

    script.onload = () => {
      window.dataLayer = window.dataLayer ?? []
      // gtag.js erwartet im dataLayer das arguments-Objekt selbst, kein Array — daher keine Rest-Parameter
      const gtag: (...args: unknown[]) => void = function () { (window.dataLayer ??= []).push(arguments) }
      window.gtag = gtag
      gtag('js', new Date())
      gtag('config', gaId)
    }
  }, [consent, gaId])

  return null
}
