// Größe des ganzen Plans in Metern
import { round2 } from './geometry'
import type { SitePlanDoc } from './types'

/** Senkrechte Streckung von Bild und Formen gegenüber dem ursprünglichen Seitenverhältnis (1 = unverzerrt) */
export const stretchOf = (doc: Pick<SitePlanDoc, 'imageStretch'>) => doc.imageStretch ?? 1

/** Ursprüngliches Seitenverhältnis (Breite durch Höhe), also ohne Streckung */
export const naturalRatio = (doc: SitePlanDoc) => doc.width * stretchOf(doc) / doc.height

/**
 * Grenzen wie auf dem Server. Weicht die Höhe vom Seitenverhältnis ab, darf es wie beim leeren Plan höchstens 1:30 sein, sonst
 * wäre eine Seite der Zeichenfläche zu schmal.
 */
export function validPlanSize(doc: SitePlanDoc, width: number, height: number): boolean {
  if (!(width > 0 && height > 0)) return false
  const upm = doc.width / width, units = height * upm
  if (upm < 0.001 || upm > 100_000 || units < 50 || units > 50_000) return false
  return Math.abs(width / height / naturalRatio(doc) - 1) < 1e-6 || Math.max(width, height) / Math.min(width, height) <= 30
}

/**
 * Maßstab aus Breite und Höhe des ganzen Plans (Meter). Passen sie nicht zum bisherigen Seitenverhältnis, wird der Plan in der
 * Höhe gestreckt oder gestaucht, Bild und Formen gemeinsam. Personen und Zimmer liegen in Prozent und bleiben damit an ihrer Stelle.
 */
export function resizePlan(doc: SitePlanDoc, width: number, height: number): SitePlanDoc {
  const unitsPerMeter = doc.width / width
  const f = height * unitsPerMeter / doc.height
  if (Math.abs(f - 1) < 1e-9) return unitsPerMeter === doc.unitsPerMeter ? doc : { ...doc, unitsPerMeter }
  const stretch = stretchOf(doc) * f
  return {
    ...doc, unitsPerMeter,
    height: doc.height * f,
    imageStretch: Math.abs(stretch - 1) < 1e-9 ? 1 : stretch,
    shapes: doc.shapes.map(s => ({ ...s, points: s.points.map(([x, y]) => round2([x, y * f])) })),
  }
}
