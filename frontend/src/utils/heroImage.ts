// Bildausschnitt eines Titelbilds (Event.heroImageOffsetY, -300..300) als object-position in Prozent statt Pixeln:
// Prozent beziehen sich auf den überstehenden Bildteil, so bleibt nie ein leerer Streifen (z. B. auf dem Handy, wenn das
// Bild nicht höher als die Bühne ist) und der Ausschnitt wandert auf allen Bildschirmbreiten gleich.
// Richtung wie bei den CMS-Seiten: positiv schiebt das Bild nach unten (oberer Bildteil wird sichtbar).
export function heroObjectPosition(offsetY: number | null | undefined): string {
  const y = Math.min(100, Math.max(0, 50 - (offsetY ?? 0) / 6))
  return `50% ${y}%`
}
