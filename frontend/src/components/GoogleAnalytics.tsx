import { useEffect } from 'react'
import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'
import { useConsent } from '../context/ConsentContext'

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
      const w = window as any
      w.dataLayer = w.dataLayer ?? []
      w.gtag = function () { w.dataLayer.push(arguments) }
      w.gtag('js', new Date())
      w.gtag('config', gaId)
    }
  }, [consent, gaId])

  return null
}
