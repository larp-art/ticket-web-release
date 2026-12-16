// Gezeichneter Plan eines Areals. Gegenstück auf dem Server: src/LarpArt.Api/Services/SitePlanDocument.cs (prüft alle Felder,
// unbekannte fallen weg). Koordinaten in Planeinheiten (bei einem Hintergrundbild dessen Pixel), unitsPerMeter ist der Maßstab.
// Flächen, Längen und Abstände werden immer berechnet und nie gespeichert.

export type Point = [number, number]
export type AreaKind = 'pitch' | 'hut' | 'room' | 'other'
export type ShapeKind = AreaKind | 'way'

export const AREA_KINDS: AreaKind[] = ['pitch', 'hut', 'room', 'other']
/** Zeichenreihenfolge von unten nach oben: Zimmer liegen in Hütten, Plätze auf Flächen */
export const KIND_ORDER: ShapeKind[] = ['other', 'way', 'pitch', 'hut', 'room']

export interface PlanShape {
  id: string
  kind: ShapeKind
  name: string
  /** Eckpunkte: bei Flächen geschlossen, bei Wegen die Mittellinie */
  points: Point[]
  /** Weiche Kurve durch die Punkte statt gerader Kanten */
  curved: boolean
  /** Drehung in Grad, Bezug für Länge und Breite (die Punkte sind schon gedreht) */
  angle: number
  /** Nur Wege: Breite in Metern */
  width?: number | null
  color?: string | null
  campGroupId?: string | null
  /** Nimmt Teilnehmende auf (Ziel in der Spielerverteilung) */
  assignable: boolean
  /** Platzzahl, leer = unbegrenzt */
  capacity?: number | null
  /** Abstände zu Nachbarn berechnen */
  distances: boolean
  /** Form beibehalten: Statt einzelner Ecken nur Griffe am Rahmen, die Kanten verschieben sich parallel (wie bei einem
   * Textfeld). Neue Rechtecke und Ellipsen haben es eingeschaltet. Fehlt = aus */
  keepShape?: boolean
}

export interface SitePlanDoc {
  format: 'larp-art.site-plan'
  version: 1
  width: number
  height: number
  unitsPerMeter: number | null
  imageOpacity: number
  /** Senkrechte Streckung gegenüber dem ursprünglichen Seitenverhältnis (utils/sitePlan/size.ts), fehlt = 1 */
  imageStretch?: number
  /** Breite neuer Wege in Metern */
  wayWidth: number
  /** Zum nächsten Platz wird der Abstand immer gezeigt, zu weiteren Nachbarn bis zu dieser Entfernung (Meter) */
  neighborLimit: number
  gridStep: number
  show: { areas: boolean; distances: boolean; totals: boolean; grid: boolean }
  shapes: PlanShape[]
}

export interface StoredSitePlan { positionId: string; revision: number; plan: SitePlanDoc }

export const MAX_POINTS = 500
export const MAX_SHAPES = 1000

export const emptyPlan = (width: number, height: number, unitsPerMeter: number | null): SitePlanDoc => ({
  format: 'larp-art.site-plan', version: 1, width, height, unitsPerMeter,
  imageOpacity: 1, wayWidth: 2, neighborLimit: 20, gridStep: 1,
  show: { areas: true, distances: true, totals: true, grid: false },
  shapes: [],
})

export const KIND_COLORS: Record<ShapeKind, string> = {
  pitch: '#3f9142', hut: '#a5673f', room: '#5b7fb8', other: '#8a8f98', way: '#d8c7a0',
}

export const takesPeople = (s: PlanShape) => s.assignable && s.kind !== 'way'
