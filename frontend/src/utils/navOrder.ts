// Reihenfolge des Hauptmenüs (Design → Titelleiste, DesignSettings.navOrder). Jeder Eintrag hat einen Schlüssel:
//   page:<id>                Seite mit „Im Menü anzeigen“
//   addon:<addon>:<id>       Menüeintrag eines Addons (Andockpunkt site.nav)
//   admin                    Dashboard bzw. Verwaltung
//   orga                     Orga-Bereich
//   account                  „Mein Konto“, abgemeldet „Anmelden“
//   logout                   „Abmelden“
//   lang                     Sprachwahl
//   logo                     kein Eintrag, sondern die Stelle des Logos bei „Bühne“: Davor steht links vom Logo, danach rechts.
//                            Fehlt sie, verteilt die Leiste selbst (von hinten rechts auffüllen, Rest links).
// Seiten behalten untereinander die Reihenfolge der Seitenverwaltung (sortOrder): Die gespeicherte Liste legt nur fest, an welchen
// Stellen Seiten stehen und wo die übrigen Einträge. So wirkt das Sortieren unter Seiten weiter, und eine neue Seite erscheint
// hinter den anderen Seiten statt am Ende des Menüs.

export const NAV_KEY_ADMIN = 'admin'
export const NAV_KEY_ORGA = 'orga'
export const NAV_KEY_ACCOUNT = 'account'
export const NAV_KEY_LOGOUT = 'logout'
export const NAV_KEY_LANG = 'lang'
export const NAV_KEY_LOGO = 'logo'
export const navPageKey = (id: string) => `page:${id}`
export const navAddonKey = (addon: string, id: string) => `addon:${addon}:${id}`
export const isNavPageKey = (key: string) => key.startsWith('page:')

/**
 * Ordnet die Einträge (in Standardreihenfolge übergeben) nach der gespeicherten Liste.
 * @param exactPages Seiten nach ihrem Schlüssel einsortieren statt nach sortOrder (für die Sortierliste in der Verwaltung,
 *   die beim Speichern auch die Seitenreihenfolge schreibt).
 */
export function applyNavOrder<T extends { key: string }>(items: T[], order?: string[] | null, exactPages = false): T[] {
  return applyNavOrderWithLogo(items, order, exactPages).items
}

/**
 * Wie applyNavOrder, liefert zusätzlich logoAt: so viele Einträge (von vorn) stehen links vom Logo, null = nicht festgelegt.
 */
export function applyNavOrderWithLogo<T extends { key: string }>(items: T[], order?: string[] | null, exactPages = false):
  { items: T[]; logoAt: number | null } {
  if (!order?.length) return { items, logoAt: null }
  const byKey = new Map(items.map(i => [i.key, i]))
  const pages = items.filter(i => isNavPageKey(i.key))
  const result: T[] = []
  let logoAt: number | null = null
  let nextPage = 0
  for (const key of order) {
    if (key === NAV_KEY_LOGO) { if (logoAt === null) logoAt = result.length; continue }
    const item = isNavPageKey(key) && !exactPages ? pages[nextPage++] : byKey.get(key)
    if (item && !result.includes(item)) result.push(item)
  }
  // Nicht (mehr) gespeichert, z. B. eine neue Seite oder ein neues Addon: hinter seinen Vorgänger aus der Standardreihenfolge.
  // Steht der Vorgänger links vom Logo (oder fehlt er), kommt der neue Eintrag ebenfalls nach links.
  items.forEach((item, idx) => {
    if (result.includes(item)) return
    const prev = idx > 0 ? result.indexOf(items[idx - 1]) : -1
    const pos = prev + 1
    result.splice(pos, 0, item)
    if (logoAt !== null && (pos < logoAt || (pos === logoAt && prev >= 0))) logoAt++
  })
  return { items: result, logoAt }
}

/**
 * Neue Reihenfolge aller Seiten (Ids für PUT /pages/admin/reorder), in der die Menüseiten so stehen wie in navPageIds und alle
 * anderen Seiten ihren Platz behalten. Null, wenn sich nichts ändert.
 */
export function reorderedPageIds(allPagesSorted: string[], navPageIds: string[]): string[] | null {
  const inMenu = new Set(navPageIds)
  const current = allPagesSorted.filter(id => inMenu.has(id))
  if (current.length !== navPageIds.length || current.every((id, i) => id === navPageIds[i])) return null
  let next = 0
  return allPagesSorted.map(id => (inMenu.has(id) ? navPageIds[next++] : id))
}
