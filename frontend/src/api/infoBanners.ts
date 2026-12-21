import { useQuery } from '@tanstack/react-query'
import { apiClient } from './client'

export type InfoBannerPosition = 'belowHeader' | 'aboveFooter' | 'footer' | 'belowFooter'
export type InfoBannerStyle = 'info' | 'notice' | 'warning'

export const INFO_BANNER_POSITIONS: InfoBannerPosition[] = ['belowHeader', 'aboveFooter', 'footer', 'belowFooter']
export const INFO_BANNER_STYLES: InfoBannerStyle[] = ['info', 'notice', 'warning']

/** Was Besucher von einem gerade sichtbaren Banner bekommen. */
export interface PublicInfoBanner {
  id: string
  title?: string | null
  text?: string | null
  linkUrl?: string | null
  linkLabel?: string | null
  position: InfoBannerPosition
  style: InfoBannerStyle
  /** Als Streifen über die ganze Breite, der direkt am Titelbanner bzw. Footer andockt, statt als Kasten in Inhaltsbreite. */
  fullWidth?: boolean
}

/** Banner in der Verwaltung, mit Schalter und Zeitraum (ISO-Zeitpunkte). */
export interface InfoBanner extends PublicInfoBanner {
  isActive: boolean
  permanent: boolean
  startsAt?: string | null
  endsAt?: string | null
}

export const infoBannersApi = {
  visible: () => apiClient.get<PublicInfoBanner[]>('/settings/info-banners').then(r => r.data),
  all: () => apiClient.get<InfoBanner[]>('/settings/info-banners/admin').then(r => r.data),
  save: (banners: InfoBanner[]) => apiClient.put<InfoBanner[]>('/settings/info-banners/admin', banners).then(r => r.data),
}

/** Gerade sichtbare Banner. Alle fünf Minuten neu, damit zeitgesteuerte Banner ohne Neuladen kommen und gehen. */
export function useInfoBanners() {
  return useQuery({
    queryKey: ['info-banners'],
    queryFn: infoBannersApi.visible,
    staleTime: 60_000,
    refetchInterval: 5 * 60_000,
  })
}
