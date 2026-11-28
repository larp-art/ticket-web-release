import { useSyncExternalStore } from 'react'

// Handy-Ansicht im Admin: unter 768 px (Tailwind-Breakpoint md). Für Stellen, an denen sich das Layout nicht über
// Klassen (max-md:/md:) umschalten lässt, z. B. Raster mit fester Spaltenaufteilung im style-Attribut.
const QUERY = '(max-width: 767px)'

const subscribe = (onChange: () => void) => {
  const mq = window.matchMedia(QUERY)
  mq.addEventListener('change', onChange)
  return () => mq.removeEventListener('change', onChange)
}

export function useIsMobile(): boolean {
  return useSyncExternalStore(subscribe, () => window.matchMedia(QUERY).matches, () => false)
}
