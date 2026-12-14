// PDFs aus /uploads liefert nginx absichtlich als Download aus (Content-Disposition: attachment). Zum Ansehen im neuen
// Tab die Datei laden und als Blob-URL öffnen (wie in der Orga-Ablage). Andere Adressen (fremde Server, z. B. R2) normal
// öffnen: false zurückgeben, dann greift der Link selbst.

/** Gehört die Adresse zu den eigenen Uploads (nur die bekommen den Download-Header)? */
export function isOwnUpload(url: string): boolean {
  try {
    const u = new URL(url, window.location.href)
    return u.origin === window.location.origin && u.pathname.startsWith('/uploads/')
  } catch {
    return false
  }
}

/** Öffnet eine eigene PDF im neuen Tab. Gibt false zurück, wenn der Link selbst öffnen soll. */
export function openOwnPdfInNewTab(url: string): boolean {
  if (!isOwnUpload(url)) return false
  // Fenster sofort öffnen (sonst blockt der Popup-Blocker nach dem await), danach die Datei hineinladen
  const win = window.open('', '_blank')
  void (async () => {
    try {
      const res = await fetch(url, { credentials: 'same-origin' })
      if (!res.ok) throw new Error(String(res.status))
      const blob = new Blob([await res.arrayBuffer()], { type: 'application/pdf' })
      const objectUrl = URL.createObjectURL(blob)
      if (win) win.location.href = objectUrl
      else window.location.href = objectUrl
      setTimeout(() => URL.revokeObjectURL(objectUrl), 60_000)
    } catch {
      // Notfalls die Datei direkt (dann eben als Download)
      if (win) win.location.href = url
    }
  })()
  return true
}
