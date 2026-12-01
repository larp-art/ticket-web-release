const ORIGIN = 'https://seite.invalid'

/** Genau ein "/" am Anfang, keine Backslashes, Leer- oder Steuerzeichen — auch nicht, nachdem der Browser "." und ".." aufgelöst hat. */
function isOwnPath(path: string): boolean {
  if (!/^\/(?!\/)/.test(path) || /[\\\s\p{Cc}]/u.test(path)) return false
  try {
    const url = new URL(path, ORIGIN)
    return url.origin === ORIGIN && !url.pathname.startsWith('//')
  } catch {
    return false
  }
}

/**
 * Rücksprungziel nach dem Login aus "?next=…", z. B. ins Anmeldeformular oder in ein Addon (/finanzen/, /api/<addon>/app/).
 * Nur Pfade dieser Seite: "//fremd.example" oder "/\fremd.example" wären eine offene Weiterleitung. Der Pfad darf auch
 * entschlüsselt (%2F, %5C, %00, mehrfach kodiert) nichts davon enthalten, weil manche Server ihn vor dem Weiterleiten
 * dekodieren; Parameter und Anker sind davon ausgenommen. null = kein (gültiges) Ziel.
 */
export function safeNext(next: string | null | undefined): string | null {
  if (!next || !isOwnPath(next)) return null
  let path = next.split(/[?#]/)[0]
  for (let i = 0; i < 5; i++) {
    let decoded: string
    try { decoded = decodeURIComponent(path) } catch { return null }
    if (decoded === path) return next
    // Kodierte Leerzeichen im Pfad sind harmlos
    if (!isOwnPath(decoded.replace(/ /g, '_'))) return null
    path = decoded
  }
  return null
}
