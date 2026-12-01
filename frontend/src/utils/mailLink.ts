/** mailto:-Link, egal ob nur die Adresse oder schon mit mailto: eingetragen (auch mit ?subject=…) */
export function mailtoHref(value: string): string {
  return `mailto:${value.trim().replace(/^(mailto:\s*)+/i, '')}`
}

/** Für Felder, die auch Web-Adressen und Pfade annehmen: mailto:… oder eine bloße E-Mail-Adresse */
export function isMailLink(value: string): boolean {
  return /^\s*mailto:/i.test(value) || /^[^\s@/:?#]+@[^\s@/:?#]+\.[^\s@/:?#]+(\?.*)?$/.test(value.trim())
}
