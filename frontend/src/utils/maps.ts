// Kartendienste der Instanz (Einstellungen → Location, Server: MapSettings). Reine Funktionen ohne Importe, damit die Tests
// (scripts/maps.test.mjs) sie direkt laden können.

export type MapProvider = 'google' | 'osm' | 'here'
export type MapEmbed = 'none' | 'google' | 'osm'

export interface MapSettings {
  google: boolean
  openStreetMap: boolean
  /** HERE WeGo: nur als Link, die Seite verbietet das Einbetten */
  here: boolean
  what3Words: boolean
  /** Eingebettete Karte der Veranstaltungsseite */
  embed: MapEmbed
  /** Eingebettete Karte erst nach Klick laden */
  embedOnClick: boolean
}

/** Solange die Einstellung lädt oder nicht erreichbar ist: nichts Fremdes laden, nichts verlinken */
export const MAPS_OFF: MapSettings = { google: false, openStreetMap: false, here: false, what3Words: false, embed: 'none', embedOnClick: true }

/** Eigennamen der Dienste, in jeder Sprache gleich */
export const MAP_PROVIDER_NAMES: Record<MapProvider, string> = { google: 'Google Maps', osm: 'OpenStreetMap', here: 'HERE WeGo' }

export interface GeoPoint { lat: number; lng: number }

interface MapLocation { googleMapsUrl?: string | null; latitude?: number | null; longitude?: number | null }

const n = (v: number) => String(+v.toFixed(6))

export function pointOf(location: MapLocation | null | undefined): GeoPoint | null {
  const lat = location?.latitude, lng = location?.longitude
  return typeof lat === 'number' && typeof lng === 'number' && Number.isFinite(lat) && Number.isFinite(lng) ? { lat, lng } : null
}

/** Link, der den Punkt beim Dienst öffnet (neuer Tab, nichts wird vorab geladen) */
export function mapLink(provider: MapProvider, p: GeoPoint): string {
  const lat = n(p.lat), lng = n(p.lng)
  switch (provider) {
    case 'google': return `https://www.google.com/maps/search/?api=1&query=${lat},${lng}`
    case 'osm': return `https://www.openstreetmap.org/?mlat=${lat}&mlon=${lng}#map=15/${lat}/${lng}`
    case 'here': return `https://share.here.com/l/${lat},${lng}?z=15`
  }
}

/** Links zu allen eingeschalteten Diensten, in fester Reihenfolge */
export function mapLinks(settings: MapSettings, p: GeoPoint | null): { provider: MapProvider; name: string; url: string }[] {
  if (!p) return []
  const on: Record<MapProvider, boolean> = { google: settings.google, osm: settings.openStreetMap, here: settings.here }
  return (['google', 'osm', 'here'] as const).filter(k => on[k]).map(k => ({ provider: k, name: MAP_PROVIDER_NAMES[k], url: mapLink(k, p) }))
}

/** Google: eingetragene Einbettung (auch als kompletter iframe-Code), sonst Karte aus den Koordinaten */
export function googleEmbedUrl(googleMapsUrl: string | null | undefined, p: GeoPoint | null): string | null {
  const raw = (googleMapsUrl ?? '').trim()
  const src = raw.match(/src="([^"]+)"/)?.[1]
  if (src) return src
  if (/^https?:\/\//i.test(raw)) return raw
  return p ? `https://www.google.com/maps?q=${n(p.lat)},${n(p.lng)}&z=14&output=embed` : null
}

/** OpenStreetMap: Ausschnitt von gut einem Kilometer um den Punkt, mit Markierung */
export function osmEmbedUrl(p: GeoPoint): string {
  const dLat = 0.006, dLng = 0.011
  const bbox = [p.lng - dLng, p.lat - dLat, p.lng + dLng, p.lat + dLat].map(n).join(',')
  return `https://www.openstreetmap.org/export/embed.html?bbox=${encodeURIComponent(bbox)}&layer=mapnik&marker=${n(p.lat)},${n(p.lng)}`
}

/** Welche Karte die Veranstaltungsseite einbettet; null = keine (abgeschaltet oder keine Angaben zum Ort) */
export function mapEmbed(settings: MapSettings, location: MapLocation | null | undefined): { provider: 'google' | 'osm'; url: string } | null {
  if (!location) return null
  const p = pointOf(location)
  if (settings.embed === 'google' && settings.google) {
    const url = googleEmbedUrl(location.googleMapsUrl, p)
    return url ? { provider: 'google', url } : null
  }
  if (settings.embed === 'osm' && settings.openStreetMap) return p ? { provider: 'osm', url: osmEmbedUrl(p) } : null
  return null
}
