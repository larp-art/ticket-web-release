import type { KeyboardEvent } from 'react'

// Preis- und Mengenfelder der Veranstaltung: keine negativen Werte. Das Minuszeichen wird gar nicht erst angenommen,
// eingefügte negative Zahlen werden auf 0 gesetzt (der Server lehnt negative Werte ebenfalls ab).
export const nonNegative = (raw: string): number | undefined => raw === '' ? undefined : Math.max(0, +raw)

export const blockMinus = (e: KeyboardEvent<HTMLInputElement>) => {
  if (e.key === '-' || e.key === 'Subtract') e.preventDefault()
}
